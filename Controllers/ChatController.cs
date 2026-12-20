using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using SanctuaryServer.AI;
using SanctuaryServer.Chat;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record SendMessageRequest(
    string ConversationId,
    string CardId,
    string Message,
    string? MessageUuid = null,
    string? DirectorNote = null,
    string? WritingStyle = null);

public record RegenerateRequest(
    string ConversationId,
    string CardId,
    string? DirectorNote = null,
    string? WritingStyle = null);

public record ContinueRequest(
    string ConversationId,
    string CardId,
    string? DirectorNote = null,
    string? WritingStyle = null);

public record SelectSwipeRequest(int MessageId, int Index);
public record CreateThreadRequest(string CardId, string? Title = null);
public record ForkThreadRequest(string ConversationId, string CardId, int MessageId, string? Title = null);
public record EditMessageRequest(string Content);
public record RawHistoryTurn(string Role, string Content);
public record RawChatRequest(
    string SystemPrompt,
    string UserPrompt,
    double Temperature = 0.8,
    double TopP = 0.95,
    double MinP = 0.05,
    double RepetitionPenalty = 1.08,
    double DryMultiplier = 0.8,
    int MaxTokens = 768,
    List<RawHistoryTurn>? History = null);

[ApiController]
[Route("api/chat")]
public class ChatController : ControllerBase
{
    private static readonly Regex InlineOocRegex = new(
        @"\(\(\s*(?:OOC\s*:\s*)?([^)]+)\)\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;
    private readonly SdImageGenerator _sd;
    private readonly AsyncSceneRenderer _sceneRenderer;
    private readonly InflightGenerationTracker _inflight;
    private readonly IHostApplicationLifetime _lifetime;

    public ChatController(
        Database db,
        LocalInferenceEngine ai,
        SdImageGenerator sd,
        AsyncSceneRenderer sceneRenderer,
        InflightGenerationTracker inflight,
        IHostApplicationLifetime lifetime)
    {
        _db = db;
        _ai = ai;
        _sd = sd;
        _sceneRenderer = sceneRenderer;
        _inflight = inflight;
        _lifetime = lifetime;
    }

    private CancellationTokenSource CreateGenerationCts()
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.ApplicationStopping);
        cts.CancelAfter(TimeSpan.FromMinutes(6));
        return cts;
    }

    [HttpGet("inflight/{conversationId}")]
    public IActionResult GetInflight(string conversationId)
    {
        var snap = _inflight.GetSnapshot(conversationId);
        if (snap == null)
            return Ok(new { ok = true, active = false, conversationId });

        return Ok(new
        {
            ok = true,
            active = snap.Active,
            conversationId = snap.ConversationId,
            cardId = snap.CardId,
            cardName = snap.CardName,
            messageUuid = snap.MessageUuid,
            partialReply = snap.PartialReply,
            messageId = snap.MessageId,
            renderJobId = snap.RenderJobId,
            startedAtUtc = snap.StartedAtUtc,
            finishedAtUtc = snap.FinishedAtUtc,
            error = snap.Error
        });
    }

    [HttpGet("render/{jobId}")]
    public IActionResult GetRenderStatus(string jobId)
    {
        var job = _sceneRenderer.GetJob(jobId);
        if (job == null)
            return NotFound(new { ok = false, error = "Render job not found." });

        return Ok(new
        {
            ok = true,
            jobId = job.JobId,
            status = job.Status,
            messageId = job.MessageId,
            conversationId = job.ConversationId,
            cardId = job.CardId,
            imageUrl = job.ImageUrl,
            lockedLora = job.LockedLora,
            error = job.Error
        });
    }

    [HttpGet("history/{conversationId}")]
    public async Task<IActionResult> GetHistory(string conversationId)
    {
        await _db.ReconcileGalleryForConversation(conversationId);
        var msgs = await _db.GetMessages(conversationId, 100);
        if (msgs.Count == 0 && conversationId.StartsWith("session_"))
        {
            var cardId = conversationId["session_".Length..];
            var card = await _db.GetCard(cardId);
            if (card != null)
            {
                await _db.SeedOpeningGreetingIfEmpty(conversationId, card);
                msgs = await _db.GetMessages(conversationId, 100);
            }
        }
        return Ok(msgs);
    }

    // ── Multiple Story Threads & Timeline Branching / Forking ──────────────
    [HttpGet("threads/{cardId}")]
    public async Task<IActionResult> ListThreads(string cardId)
    {
        var threads = await _db.GetConversationsForCard(cardId);
        return Ok(new { ok = true, cardId, count = threads.Count, threads });
    }

    [HttpPost("threads")]
    public async Task<IActionResult> CreateThread([FromBody] CreateThreadRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.CardId))
            return BadRequest(new { ok = false, error = "CardId is required." });

        var card = await _db.GetCard(req.CardId);
        var convId = await _db.CreateConversationThread(req.CardId.Trim(), req.Title, card);
        var threads = await _db.GetConversationsForCard(req.CardId.Trim());
        return Ok(new { ok = true, conversationId = convId, threads });
    }

    [HttpPost("fork")]
    public async Task<IActionResult> ForkThread([FromBody] ForkThreadRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.CardId) || req.MessageId <= 0)
            return BadRequest(new { ok = false, error = "CardId and MessageId are required." });

        var srcConv = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{req.CardId}" : req.ConversationId.Trim();
        var (newConvId, copied) = await _db.ForkConversationAtMessage(srcConv, req.CardId.Trim(), req.MessageId, req.Title);
        if (string.IsNullOrWhiteSpace(newConvId))
            return NotFound(new { ok = false, error = "No messages found up to the requested message ID." });

        var threads = await _db.GetConversationsForCard(req.CardId.Trim());
        return Ok(new
        {
            ok = true,
            conversationId = newConvId,
            copiedMessages = copied,
            threads,
            message = $"Branched new timeline ({copied} messages preserved)!"
        });
    }

    [HttpDelete("threads/{conversationId}")]
    public async Task<IActionResult> DeleteThread(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || conversationId.StartsWith("session_", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { ok = false, error = "Main story thread cannot be deleted; use Reset instead." });

        var ok = await _db.DeleteConversationThread(conversationId);
        return ok ? Ok(new { ok = true }) : NotFound(new { ok = false, error = "Story branch not found." });
    }

    // ── Non-Destructive Swipe Switching ────────────────────────────────────
    [HttpPost("swipe")]
    public async Task<IActionResult> SelectSwipe([FromBody] SelectSwipeRequest req)
    {
        if (req.MessageId <= 0)
            return BadRequest(new { ok = false, error = "MessageId is required." });

        var (ok, content, swipes, activeIndex) = await _db.SelectSwipe(req.MessageId, req.Index);
        if (!ok)
            return BadRequest(new { ok = false, error = "Message or swipe index not found." });

        return Ok(new
        {
            ok = true,
            messageId = req.MessageId,
            content,
            swipes,
            activeSwipeIndex = activeIndex
        });
    }

    [HttpPost("reset-all")]
    public async Task<IActionResult> ResetAll()
    {
        await _db.ResetAllChats();
        return Ok(new { ok = true, message = "All conversations have been reset to their initial prompts." });
    }

    [HttpPost("reset/{cardId}")]
    public async Task<IActionResult> ResetCard(string cardId)
    {
        await _db.ResetChat(cardId);
        return Ok(new { ok = true, message = $"Conversation for {cardId} has been reset to its initial prompt." });
    }

    [HttpDelete("message/{id:int}")]
    public async Task<IActionResult> DeleteMessage(int id)
    {
        var ok = await _db.DeleteMessage(id);
        return ok ? Ok(new { ok = true }) : NotFound(new { ok = false, error = "Message not found." });
    }

    [HttpPut("message/{id:int}")]
    public async Task<IActionResult> EditMessage(int id, [FromBody] EditMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Content))
            return BadRequest(new { ok = false, error = "Content is required." });
        var ok = await _db.UpdateMessage(id, req.Content.Trim());
        return ok ? Ok(new { ok = true, content = req.Content.Trim() }) : NotFound(new { ok = false, error = "Message not found." });
    }

    [HttpPost("raw")]
    public async Task<IActionResult> RawChat([FromBody] RawChatRequest req, CancellationToken ct)
    {
        var history = req.History?
            .Where(h => !string.IsNullOrWhiteSpace(h.Content))
            .Select(h => new ChatMessageRecord { Role = h.Role, Content = h.Content })
            .ToList();
        var sampling = new SamplingOptions(
            Temperature: req.Temperature,
            TopP: req.TopP,
            MinP: req.MinP,
            RepetitionPenalty: req.RepetitionPenalty,
            DryMultiplier: req.DryMultiplier,
            MaxTokens: req.MaxTokens);
        var reply = await _ai.GenerateResponseAsync(req.SystemPrompt ?? "", req.UserPrompt ?? "", history, sampling, ct);
        return Ok(new { reply, engine = _ai.ActiveEngineName });
    }

    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] SendMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Message)) return BadRequest("Message is required.");

        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;
        var (cleanUserMsg, effectiveDirector) = ExtractInlineOoc(req.Message, req.DirectorNote);

        var ctx = await PrepareTurnContextAsync(convId, cardId, cleanUserMsg, saveUserMessage: true, req.MessageUuid, effectiveDirector, req.WritingStyle);
        _inflight.StartTurn(convId, cardId, ctx.Card.Name, req.MessageUuid);

        using var genCts = CreateGenerationCts();
        try
        {
            var reply = await _ai.GenerateResponseAsync(
                ctx.SystemPrompt,
                cleanUserMsg,
                ctx.ActiveHistory,
                ctx.Sampling,
                genCts.Token,
                ctx.DepthInjection);

            if (string.IsNullOrWhiteSpace(reply))
                reply = "I'm right here with you. (Offline standby)";

            var (cleanReply, renderJobId, msgId, updatedAffect, updatedOutfit) = await FinalizeAssistantTurnAsync(convId, cardId, ctx.Card, cleanUserMsg, reply, req.MessageUuid);
            _inflight.CompleteTurn(convId, msgId, renderJobId, cleanReply);

            return Ok(new
            {
                ok = true,
                messageId = msgId,
                reply = cleanReply,
                swipes = new[] { cleanReply },
                activeSwipeIndex = 0,
                selfieUrl = (string?)null,
                selfiePending = !string.IsNullOrEmpty(renderJobId),
                renderJobId,
                memoriesRecalled = ctx.MemoriesCount,
                loreTriggered = ctx.LoreTriggeredCount,
                rpMode = ctx.RpMode,
                writingStyle = ctx.WritingStyle,
                affectMood = updatedAffect.PrimaryMood,
                currentOutfit = updatedOutfit,
                contextTokens = ctx.EstimatedTotalTokens,
                engine = _ai.ActiveEngineName
            });
        }
        catch (Exception ex)
        {
            _inflight.FailTurn(convId, ex.Message);
            throw;
        }
    }

    [HttpPost("stream")]
    public async Task Stream([FromBody] SendMessageRequest req, CancellationToken clientAborted)
    {
        if (string.IsNullOrWhiteSpace(req.Message))
        {
            Response.StatusCode = 400;
            await Response.WriteAsync("Message is required.", clientAborted);
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;
        var (cleanUserMsg, effectiveDirector) = ExtractInlineOoc(req.Message, req.DirectorNote);

        var ctx = await PrepareTurnContextAsync(convId, cardId, cleanUserMsg, saveUserMessage: true, req.MessageUuid, effectiveDirector, req.WritingStyle);
        var userMsgId = await _db.GetLastMessageId(convId);
        _inflight.StartTurn(convId, cardId, ctx.Card.Name, req.MessageUuid);

        // Decouple LLM generation & .hmb persistence from client socket disconnects so mobile
        // backgrounding or transient drops never abort a companion reply mid-sentence.
        bool clientConnected = !clientAborted.IsCancellationRequested;

        async Task SafeEmitAsync(object payload)
        {
            if (!clientConnected || clientAborted.IsCancellationRequested)
            {
                clientConnected = false;
                return;
            }
            try
            {
                await WriteSseEventAsync(payload, clientAborted);
            }
            catch (OperationCanceledException)
            {
                clientConnected = false;
            }
            catch (System.IO.IOException)
            {
                clientConnected = false;
            }
            catch (ObjectDisposedException)
            {
                clientConnected = false;
            }
        }

        await SafeEmitAsync(new
        {
            type = "meta",
            userMessageId = userMsgId,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            writingStyle = ctx.WritingStyle,
            affectMood = ctx.Affect.PrimaryMood,
            contextTokens = ctx.EstimatedTotalTokens
        });

        using var genCts = CreateGenerationCts();
        try
        {
            var reply = await _ai.StreamResponseAsync(
                ctx.SystemPrompt,
                cleanUserMsg,
                ctx.ActiveHistory,
                async token =>
                {
                    _inflight.AppendToken(convId, token);
                    await SafeEmitAsync(new { type = "token", token });
                },
                ctx.Sampling,
                genCts.Token,
                ctx.DepthInjection);

            if (string.IsNullOrWhiteSpace(reply))
                reply = "I'm right here with you. (Offline standby)";

            var (cleanReply, renderJobId, asstMsgId, updatedAffect, updatedOutfit) = await FinalizeAssistantTurnAsync(convId, cardId, ctx.Card, cleanUserMsg, reply, req.MessageUuid);
            _inflight.CompleteTurn(convId, asstMsgId, renderJobId, cleanReply);

            await SafeEmitAsync(new
            {
                type = "done",
                messageId = asstMsgId,
                reply = cleanReply,
                swipes = new[] { cleanReply },
                activeSwipeIndex = 0,
                selfieUrl = (string?)null,
                selfiePending = !string.IsNullOrEmpty(renderJobId),
                renderJobId,
                memoriesRecalled = ctx.MemoriesCount,
                loreTriggered = ctx.LoreTriggeredCount,
                rpMode = ctx.RpMode,
                writingStyle = ctx.WritingStyle,
                affectMood = updatedAffect.PrimaryMood,
                currentOutfit = updatedOutfit,
                contextTokens = ctx.EstimatedTotalTokens,
                engine = _ai.ActiveEngineName
            });
        }
        catch (Exception ex)
        {
            _inflight.FailTurn(convId, ex.Message);
            if (clientConnected) throw;
        }
    }

    /// <summary>
    /// Non-destructive Regenerate: generates a fresh alternate take and appends it to the last assistant message's
    /// Swipes list so the user can browse &lt; 1 / N &gt; instead of losing earlier takes.
    /// </summary>
    [HttpPost("regenerate")]
    public async Task<IActionResult> Regenerate([FromBody] RegenerateRequest req)
    {
        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        var history = await _db.GetChatMessages(convId, 100);
        var lastAsst = await _db.GetLastAssistantMessage(convId);
        var lastUser = history.LastOrDefault(m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase));
        if (lastUser == null)
            return BadRequest(new { ok = false, error = "No user message to regenerate from." });

        var priorHistory = history.Where(m => m.Id < lastUser.Id).ToList();
        var ctx = await PrepareTurnContextAsync(
            convId,
            cardId,
            lastUser.Content,
            saveUserMessage: false,
            null,
            req.DirectorNote,
            req.WritingStyle,
            explicitHistoryOverride: priorHistory);

        var regenSampling = ctx.Sampling with
        {
            Temperature = Math.Min(1.25, ctx.Sampling.Temperature + 0.08),
            TopP = Math.Min(0.98, ctx.Sampling.TopP + 0.02)
        };

        _inflight.StartTurn(convId, cardId, ctx.Card.Name);
        using var genCts = CreateGenerationCts();
        string reply;
        try
        {
            reply = await _ai.GenerateResponseAsync(
                ctx.SystemPrompt,
                lastUser.Content,
                ctx.ActiveHistory,
                regenSampling,
                genCts.Token,
                ctx.DepthInjection);
        }
        catch (Exception ex)
        {
            _inflight.FailTurn(convId, ex.Message);
            throw;
        }

        if (string.IsNullOrWhiteSpace(reply))
            reply = "I'm right here with you. (Offline standby)";

        var (cleanReply, pendingSceneSpec, updatedAffect, updatedOutfit) = await ProcessReplySideEffectsAsync(cardId, ctx.Card, lastUser.Content, reply);

        // Append non-destructively onto the last assistant message if it follows lastUser
        if (lastAsst != null && lastAsst.Id > lastUser.Id)
        {
            var (ok, swipes, activeIdx) = await _db.AppendSwipe(lastAsst.Id, cleanReply);
            string? renderJobId = pendingSceneSpec != null
                ? _sceneRenderer.QueueSceneRender(
                    cardId, ctx.Card.Name, convId, lastAsst.Id,
                    pendingSceneSpec.PositivePrompt,
                    ctx.Card.LoraModel, ctx.Card.LoraWeight,
                    negativePrompt: pendingSceneSpec.NegativePrompt,
                    loraTriggers: ctx.Card.LoraTriggers,
                    secondaryLoraModel: ctx.Card.SecondaryLoraModel,
                    secondaryLoraWeight: ctx.Card.SecondaryLoraWeight,
                    allowAutoMatchLoras: ctx.Card.AutoMatchLoras)
                : null;
            _inflight.CompleteTurn(convId, lastAsst.Id, renderJobId, cleanReply);
            return Ok(new
            {
                ok,
                messageId = lastAsst.Id,
                reply = cleanReply,
                swipes,
                activeSwipeIndex = activeIdx,
                selfieUrl = (string?)null,
                selfiePending = !string.IsNullOrEmpty(renderJobId),
                renderJobId,
                memoriesRecalled = ctx.MemoriesCount,
                loreTriggered = ctx.LoreTriggeredCount,
                rpMode = ctx.RpMode,
                writingStyle = ctx.WritingStyle,
                affectMood = updatedAffect.PrimaryMood,
                currentOutfit = updatedOutfit,
                engine = _ai.ActiveEngineName
            });
        }

        // Otherwise create a brand-new assistant message and queue async render if needed
        await _db.AddMessage(convId, "assistant", cleanReply, null, cardId);
        var newMsgId = await _db.GetLastMessageId(convId);
        string? newRenderJobId = pendingSceneSpec != null
            ? _sceneRenderer.QueueSceneRender(
                cardId, ctx.Card.Name, convId, newMsgId,
                pendingSceneSpec.PositivePrompt,
                ctx.Card.LoraModel, ctx.Card.LoraWeight,
                negativePrompt: pendingSceneSpec.NegativePrompt,
                loraTriggers: ctx.Card.LoraTriggers,
                secondaryLoraModel: ctx.Card.SecondaryLoraModel,
                secondaryLoraWeight: ctx.Card.SecondaryLoraWeight,
                allowAutoMatchLoras: ctx.Card.AutoMatchLoras)
            : null;
        _inflight.CompleteTurn(convId, newMsgId, newRenderJobId, cleanReply);
        return Ok(new
        {
            ok = true,
            messageId = newMsgId,
            reply = cleanReply,
            swipes = new[] { cleanReply },
            activeSwipeIndex = 0,
            selfieUrl = (string?)null,
            selfiePending = !string.IsNullOrEmpty(newRenderJobId),
            renderJobId = newRenderJobId,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            writingStyle = ctx.WritingStyle,
            affectMood = updatedAffect.PrimaryMood,
            currentOutfit = updatedOutfit,
            engine = _ai.ActiveEngineName
        });
    }

    /// <summary>
    /// Seamlessly continues narration from the last assistant message without repeating earlier lines,
    /// appending the continuation directly onto the active swipe in 64-bit .hmb.
    /// </summary>
    [HttpPost("continue")]
    public async Task<IActionResult> ContinueNarration([FromBody] ContinueRequest req)
    {
        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        var history = await _db.GetChatMessages(convId, 100);
        var lastAsst = await _db.GetLastAssistantMessage(convId);
        if (lastAsst == null)
            return BadRequest(new { ok = false, error = "No companion message to continue from." });

        var continuePrompt = "[Continue seamlessly right where your previous message ended. Advance the scene or dialogue naturally without repeating what you already wrote.]";
        var ctx = await PrepareTurnContextAsync(
            convId,
            cardId,
            continuePrompt,
            saveUserMessage: false,
            null,
            req.DirectorNote,
            req.WritingStyle,
            explicitHistoryOverride: history);

        _inflight.StartTurn(convId, cardId, ctx.Card.Name);
        using var genCts = CreateGenerationCts();
        string continuationRaw;
        try
        {
            continuationRaw = await _ai.GenerateResponseAsync(
                ctx.SystemPrompt,
                continuePrompt,
                ctx.ActiveHistory,
                ctx.Sampling,
                genCts.Token,
                ctx.DepthInjection);
        }
        catch (Exception ex)
        {
            _inflight.FailTurn(convId, ex.Message);
            throw;
        }

        if (string.IsNullOrWhiteSpace(continuationRaw) || continuationRaw.Contains("Offline standby", StringComparison.OrdinalIgnoreCase))
        {
            _inflight.FailTurn(convId, "Local engine is offline");
            return StatusCode(503, new { ok = false, error = "Local engine is offline; cannot continue narration." });
        }

        var (cleanCont, _, updatedAffect, updatedOutfit) = await ProcessReplySideEffectsAsync(cardId, ctx.Card, lastAsst.Content, continuationRaw);
        var merged = $"{lastAsst.Content.TrimEnd()}\n\n{cleanCont.TrimStart()}";
        await _db.UpdateMessage(lastAsst.Id, merged);
        _inflight.CompleteTurn(convId, lastAsst.Id, null, merged);

        return Ok(new
        {
            ok = true,
            messageId = lastAsst.Id,
            reply = merged,
            appended = cleanCont,
            affectMood = updatedAffect.PrimaryMood,
            currentOutfit = updatedOutfit,
            engine = _ai.ActiveEngineName
        });
    }

    private static (string CleanMessage, string? EffectiveDirectorNote) ExtractInlineOoc(string rawMessage, string? explicitDirector)
    {
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitDirector))
            notes.Add(explicitDirector.Trim());

        var cleaned = rawMessage;
        var matches = InlineOocRegex.Matches(rawMessage);
        if (matches.Count > 0)
        {
            foreach (Match m in matches)
            {
                var n = m.Groups[1].Value.Trim();
                if (!string.IsNullOrWhiteSpace(n)) notes.Add(n);
            }
            var stripped = InlineOocRegex.Replace(rawMessage, "").Trim();
            if (!string.IsNullOrWhiteSpace(stripped))
                cleaned = stripped;
        }

        return (cleaned, notes.Count > 0 ? string.Join(" ", notes) : null);
    }

    private sealed record TurnContext(
        CharacterCard Card,
        string SystemPrompt,
        DepthInjection? DepthInjection,
        List<ChatMessageRecord> ActiveHistory,
        SamplingOptions Sampling,
        int MemoriesCount,
        int LoreTriggeredCount,
        string RpMode,
        string WritingStyle,
        AffectState Affect,
        int EstimatedTotalTokens);

    private async Task<TurnContext> PrepareTurnContextAsync(
        string convId,
        string cardId,
        string userMessage,
        bool saveUserMessage,
        string? messageUuid,
        string? directorNote = null,
        string? writingStyleOverride = null,
        List<ChatMessageRecord>? explicitHistoryOverride = null)
    {
        var allHistory = explicitHistoryOverride ?? await _db.GetChatMessages(convId, 100);
        if (allHistory.Count == 0 && explicitHistoryOverride == null)
        {
            var existingCard = await _db.GetCard(cardId);
            if (existingCard != null)
            {
                await _db.SeedOpeningGreetingIfEmpty(convId, existingCard);
                allHistory = await _db.GetChatMessages(convId, 100);
            }
        }

        if (saveUserMessage)
        {
            await _db.AddMessage(convId, "user", userMessage, messageUuid, cardId);
            var memoryEngine = new PartnerMemoryEngine(_db);
            await memoryEngine.ExtractAndSaveMemories(cardId, userMessage);
        }

        var card = await _db.GetCard(cardId) ?? new CharacterCard
        {
            Id = cardId,
            Name = "Riley Jensen",
            Description = "A loving tomboy roomie who is fiercely practical, warm, and loyal.",
            SystemPrompt = "Speak in natural, casual everyday conversational language. Speak smoothly as a real person. NEVER use robotic or technical jargon."
        };

        var rpConfig = await _db.GetRoleplayConfig(cardId, card);
        var effectiveStyle = !string.IsNullOrWhiteSpace(writingStyleOverride)
            ? WritingStyles.Normalize(writingStyleOverride)
            : rpConfig.WritingStyle;
        rpConfig.WritingStyle = effectiveStyle;
        var sampling = WritingStyles.GetSampling(effectiveStyle);

        var userProfile = await _db.GetUserProfile();
        var xp = await _db.GetRelationshipXp(cardId);
        var progress = RelationshipEngine.ResolveProgress(rpConfig.Mode, xp, rpConfig.RelationshipStageOverride);

        // Evolve & persist real PAD emotional AffectState from the user's message
        var currentAffect = await _db.GetAffectState(cardId);
        if (saveUserMessage)
        {
            currentAffect = AffectEngine.EvolveAffect(currentAffect, cardId, userMessage);
            await _db.SaveAffectState(currentAffect);
        }

        // Multi-turn recursive Lorebook resolution across latest message + recent history
        var loreEntries = await _db.GetLorebooks(cardId);
        var triggeredLore = LorebookEngine.FindTriggeredEntries(userMessage, allHistory, loreEntries, maxTokens: 600);

        // 64-Bit HMB semantic vector recall
        var memories = await _db.SearchMemoriesSemantic(cardId, userMessage, topK: 8);

        // Persistent rolling Chapter Chronicle from earlier scenes
        var chronicle = await _db.GetChapterChronicle(cardId);

        // Dynamic Scene & Environment
        var savedOutfit = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}");
        var activeMood = await _db.GetSetting($"mood_{cardId}") ?? "CozyCaring";
        var envState = new EnvironmentState
        {
            CardId = cardId,
            Location = rpConfig.Location ?? "",
            CurrentOutfit = savedOutfit ?? "",
            TimeOfDay = rpConfig.TimeOfDay ?? "Auto",
            Activity = rpConfig.Activity ?? ""
        };

        var relState = new RelationshipState
        {
            CardId = cardId,
            Stage = progress.Status,
            UserNickname = userProfile.UserNickname,
            PartnerNickname = card.Name,
            ActiveMood = activeMood
        };

        var built = SanctuaryPromptBuilder.BuildPromptBundle(
            card,
            userProfile.UserName,
            currentAffect,
            envState,
            relState,
            userProfile,
            memories,
            rpConfig,
            progress,
            chronicle.RollingSummary,
            triggeredLore);

        // Merge optional Director Whisper (OOC) into immediate Depth injection without polluting dialogue
        string? combinedDepth = built.DepthGuidance;
        int effectiveDepth = built.DepthFromEnd;
        if (!string.IsNullOrWhiteSpace(directorNote))
        {
            var effUser = string.IsNullOrWhiteSpace(userProfile.UserName) ? "User" : userProfile.UserName;
            var effGender = !string.IsNullOrWhiteSpace(userProfile.Gender)
                && !userProfile.Gender.Trim().Equals("Prefer not to say", StringComparison.OrdinalIgnoreCase)
                ? userProfile.Gender.Trim() : "";
            var effPronouns = userProfile.ResolveEffectivePronouns();
            var dirBlock = $"[DIRECTOR WHISPER (OOC) — FOLLOW IN THIS NEXT REPLY WITHOUT MENTIONING THIS NOTE]\n{SanctuaryPromptBuilder.ParseMacros(directorNote.Trim(), card.Name, effUser, effGender, effPronouns)}";
            combinedDepth = string.IsNullOrWhiteSpace(combinedDepth) ? dirBlock : $"{combinedDepth}\n\n{dirBlock}";
            effectiveDepth = Math.Min(effectiveDepth, 1);
        }

        var depthInjection = !string.IsNullOrWhiteSpace(combinedDepth)
            ? new DepthInjection(combinedDepth, effectiveDepth)
            : null;

        // Token-budgeted history packing
        var packed = StoryContinuityEngine.PackHistoryToBudget(
            allHistory,
            built.SystemPrompt,
            combinedDepth,
            userMessage,
            rpConfig.ContextBudgetTokens);

        // Background non-blocking HMB Chapter Chronicle distillation when old turns overflow
        if (rpConfig.AutoSummarize && packed.OverflowMessages.Count >= 4)
        {
            var unsummarizedOverflow = packed.OverflowMessages
                .Where(m => m.Id > chronicle.LastSummarizedMessageId)
                .ToList();
            if (unsummarizedOverflow.Count >= 4)
            {
                var effUser = string.IsNullOrWhiteSpace(userProfile.UserName) ? "User" : userProfile.UserName;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await StoryContinuityEngine.SummarizeSpanAsync(
                            _db, _ai, cardId, card.Name, effUser, unsummarizedOverflow, allowLlm: true, CancellationToken.None);
                    }
                    catch { }
                });
            }
        }

        return new TurnContext(
            card,
            built.SystemPrompt,
            depthInjection,
            packed.ActiveHistory,
            sampling,
            memories.Count,
            triggeredLore.Count,
            rpConfig.Mode,
            effectiveStyle,
            currentAffect,
            packed.EstimatedPromptTokens + packed.EstimatedHistoryTokens);
    }

    private async Task<(string CleanReply, ContextualSceneRenderSpec? PendingSceneSpec, AffectState UpdatedAffect, string? UpdatedOutfit)> ProcessReplySideEffectsAsync(
        string cardId,
        CharacterCard card,
        string userMessage,
        string rawReply)
    {
        var cleanReply = SmartSelfieEngine.StripSelfieTags(rawReply);

        var memEngine = new PartnerMemoryEngine(_db);
        (cleanReply, _) = await memEngine.CommitRememberTagsAsync(cardId, cleanReply);

        var rpCfg = await _db.GetRoleplayConfig(cardId, card);
        SceneTagUpdate? sceneUpdate;
        (cleanReply, sceneUpdate) = AffectEngine.ExtractSceneTag(cleanReply);

        string? explicitOutfitTag;
        (cleanReply, explicitOutfitTag) = ClothingStateEngine.ExtractExplicitOutfitTag(cleanReply);

        var existingOutfit = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}");
        string? newOutfit = null;

        if (sceneUpdate != null)
        {
            var changed = false;
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Location)) { rpCfg.Location = sceneUpdate.Location; changed = true; }
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Activity)) { rpCfg.Activity = sceneUpdate.Activity; changed = true; }
            if (changed) await _db.SaveRoleplayConfig(rpCfg);
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Outfit))
                newOutfit = ClothingStateEngine.NormalizeSceneOutfitTag(sceneUpdate.Outfit, existingOutfit);
        }

        if (!string.IsNullOrWhiteSpace(explicitOutfitTag))
            newOutfit = ClothingStateEngine.NormalizeSceneOutfitTag(explicitOutfitTag, existingOutfit);

        // Automatically track natural-language clothing state changes in companion prose AND mutual user cues.
        // Also overrides a stale [SCENE:] tag if prose/user clearly undressed to nude/topless during this turn!
        var proseOutfit = ClothingStateEngine.DetectClothingChangeFromProse(cleanReply, existingOutfit, userMessage);
        if (string.IsNullOrWhiteSpace(newOutfit) ||
            (!string.IsNullOrWhiteSpace(proseOutfit) &&
             ClothingStateEngine.IsNudeState(proseOutfit) &&
             !ClothingStateEngine.IsNudeState(newOutfit)))
        {
            if (!string.IsNullOrWhiteSpace(proseOutfit))
                newOutfit = proseOutfit;
        }

        if (!string.IsNullOrWhiteSpace(newOutfit) && !string.Equals(newOutfit, existingOutfit, StringComparison.OrdinalIgnoreCase))
        {
            await _db.SetSetting($"outfit_{cardId}", newOutfit);
            Console.WriteLine($"[sanctuary-outfit] Synced live attire for {cardId}: '{newOutfit}'");
        }
        else
        {
            newOutfit = null; // unchanged this turn
        }

        var affect = AffectEngine.EvolveAffect(await _db.GetAffectState(cardId), cardId, userMessage, cleanReply);
        await _db.SaveAffectState(affect);

        ContextualSceneRenderSpec? pendingSceneSpec = null;
        if (SmartSelfieEngine.ShouldAutoTriggerSelfie(userMessage) || rawReply.Contains("[SELFIE", StringComparison.OrdinalIgnoreCase))
        {
            if (await _sd.IsSdAvailableAsync())
            {
                var wardrobe = newOutfit ?? existingOutfit ?? "";
                pendingSceneSpec = SmartSelfieEngine.BuildContextualSceneSpec(
                    rawReply,
                    userMessage,
                    card.VisualAnchor,
                    wardrobe,
                    card.Name,
                    rpCfg.Location);
            }
        }

        return (cleanReply, pendingSceneSpec, affect, newOutfit);
    }

    private async Task<(string CleanReply, string? RenderJobId, int MessageId, AffectState UpdatedAffect, string? UpdatedOutfit)> FinalizeAssistantTurnAsync(
        string convId,
        string cardId,
        CharacterCard card,
        string userMessage,
        string rawReply,
        string? messageUuid)
    {
        var (cleanReply, pendingSceneSpec, affect, updatedOutfit) = await ProcessReplySideEffectsAsync(cardId, card, userMessage, rawReply);

        // Save chat reply IMMEDIATELY (zero diffusion stall), then kick off non-blocking async render if triggered!
        var asstUuid = !string.IsNullOrEmpty(messageUuid) ? $"asst_{messageUuid}" : null;
        await _db.AddMessage(convId, "assistant", cleanReply, asstUuid, cardId);
        await _db.AddRelationshipXp(cardId, 5);
        var msgId = await _db.GetLastMessageId(convId);

        string? renderJobId = null;
        if (pendingSceneSpec != null)
        {
            renderJobId = _sceneRenderer.QueueSceneRender(
                cardId,
                card.Name,
                convId,
                msgId,
                pendingSceneSpec.PositivePrompt,
                card.LoraModel,
                card.LoraWeight,
                $"Scene with {card.Name} ✨",
                negativePrompt: pendingSceneSpec.NegativePrompt,
                loraTriggers: card.LoraTriggers,
                secondaryLoraModel: card.SecondaryLoraModel,
                secondaryLoraWeight: card.SecondaryLoraWeight,
                allowAutoMatchLoras: card.AutoMatchLoras);
        }

        return (cleanReply, renderJobId, msgId, affect, updatedOutfit);
    }

    private async Task WriteSseEventAsync(object payload, CancellationToken ct)
    {
        var line = $"data: {JsonSerializer.Serialize(payload)}\n\n";
        await Response.WriteAsync(line, Encoding.UTF8, ct);
        await Response.Body.FlushAsync(ct);
    }
}
