using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Chat;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record SendMessageRequest(string ConversationId, string CardId, string Message, string? MessageUuid);
public record RegenerateRequest(string ConversationId, string CardId);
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
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;
    private readonly SdImageGenerator _sd;

    public ChatController(Database db, LocalInferenceEngine ai, SdImageGenerator sd)
    {
        _db = db;
        _ai = ai;
        _sd = sd;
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
            if (card != null && !string.IsNullOrWhiteSpace(card.FirstMsg))
            {
                await _db.AddMessage(conversationId, "assistant", card.FirstMsg, null, cardId);
                msgs = await _db.GetMessages(conversationId, 100);
            }
        }
        return Ok(msgs);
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
    public async Task<IActionResult> Send([FromBody] SendMessageRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Message)) return BadRequest("Message is required.");

        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        var ctx = await PrepareTurnContextAsync(convId, cardId, req.Message, saveUserMessage: true, req.MessageUuid);

        var reply = await _ai.GenerateResponseAsync(
            ctx.SystemPrompt,
            req.Message,
            ctx.ActiveHistory,
            SamplingOptions.Default,
            ct,
            ctx.DepthInjection);

        if (string.IsNullOrWhiteSpace(reply))
            reply = "I'm right here with you. (Offline standby)";

        var (cleanReply, selfieUrl, msgId, updatedAffect) = await FinalizeAssistantTurnAsync(convId, cardId, ctx.Card, req.Message, reply, req.MessageUuid);

        return Ok(new
        {
            ok = true,
            messageId = msgId,
            reply = cleanReply,
            selfieUrl,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            affectMood = updatedAffect.PrimaryMood,
            contextTokens = ctx.EstimatedTotalTokens,
            engine = _ai.ActiveEngineName
        });
    }

    [HttpPost("stream")]
    public async Task Stream([FromBody] SendMessageRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Message))
        {
            Response.StatusCode = 400;
            await Response.WriteAsync("Message is required.", ct);
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers["Cache-Control"] = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        var ctx = await PrepareTurnContextAsync(convId, cardId, req.Message, saveUserMessage: true, req.MessageUuid);
        var userMsgId = await _db.GetLastMessageId(convId);

        await WriteSseEventAsync(new
        {
            type = "meta",
            userMessageId = userMsgId,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            affectMood = ctx.Affect.PrimaryMood,
            contextTokens = ctx.EstimatedTotalTokens
        }, ct);

        var reply = await _ai.StreamResponseAsync(
            ctx.SystemPrompt,
            req.Message,
            ctx.ActiveHistory,
            async token => await WriteSseEventAsync(new { type = "token", token }, ct),
            SamplingOptions.Default,
            ct,
            ctx.DepthInjection);

        if (string.IsNullOrWhiteSpace(reply))
            reply = "I'm right here with you. (Offline standby)";

        var (cleanReply, selfieUrl, asstMsgId, updatedAffect) = await FinalizeAssistantTurnAsync(convId, cardId, ctx.Card, req.Message, reply, req.MessageUuid);

        await WriteSseEventAsync(new
        {
            type = "done",
            messageId = asstMsgId,
            reply = cleanReply,
            selfieUrl,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            affectMood = updatedAffect.PrimaryMood,
            contextTokens = ctx.EstimatedTotalTokens,
            engine = _ai.ActiveEngineName
        }, ct);
    }

    [HttpPost("regenerate")]
    public async Task<IActionResult> Regenerate([FromBody] RegenerateRequest req, CancellationToken ct)
    {
        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        await _db.DeleteLastAssistantMessage(convId);
        var history = await _db.GetChatMessages(convId, 100);
        var lastUser = history.LastOrDefault(m => string.Equals(m.Role, "user", StringComparison.OrdinalIgnoreCase));
        if (lastUser == null)
            return BadRequest(new { ok = false, error = "No user message to regenerate from." });

        var priorHistory = history.Where(m => m.Id < lastUser.Id).ToList();
        var ctx = await PrepareTurnContextAsync(convId, cardId, lastUser.Content, saveUserMessage: false, null, explicitHistoryOverride: priorHistory);

        var reply = await _ai.GenerateResponseAsync(
            ctx.SystemPrompt,
            lastUser.Content,
            ctx.ActiveHistory,
            SamplingOptions.Default with { Temperature = 0.92, TopP = 0.96 },
            ct,
            ctx.DepthInjection);

        if (string.IsNullOrWhiteSpace(reply))
            reply = "I'm right here with you. (Offline standby)";

        var (cleanReply, selfieUrl, msgId, updatedAffect) = await FinalizeAssistantTurnAsync(convId, cardId, ctx.Card, lastUser.Content, reply, null);

        return Ok(new
        {
            ok = true,
            messageId = msgId,
            reply = cleanReply,
            selfieUrl,
            memoriesRecalled = ctx.MemoriesCount,
            loreTriggered = ctx.LoreTriggeredCount,
            rpMode = ctx.RpMode,
            affectMood = updatedAffect.PrimaryMood,
            engine = _ai.ActiveEngineName
        });
    }

    private sealed record TurnContext(
        CharacterCard Card,
        string SystemPrompt,
        DepthInjection? DepthInjection,
        List<ChatMessageRecord> ActiveHistory,
        int MemoriesCount,
        int LoreTriggeredCount,
        string RpMode,
        AffectState Affect,
        int EstimatedTotalTokens);

    private async Task<TurnContext> PrepareTurnContextAsync(
        string convId,
        string cardId,
        string userMessage,
        bool saveUserMessage,
        string? messageUuid,
        List<ChatMessageRecord>? explicitHistoryOverride = null)
    {
        var allHistory = explicitHistoryOverride ?? await _db.GetChatMessages(convId, 100);
        if (allHistory.Count == 0 && explicitHistoryOverride == null)
        {
            var existingCard = await _db.GetCard(cardId);
            if (existingCard != null && !string.IsNullOrWhiteSpace(existingCard.FirstMsg))
            {
                await _db.AddMessage(convId, "assistant", existingCard.FirstMsg, null, cardId);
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

        // Dynamic Scene & Environment (never force living room / denim cutoffs onto Fantasy RPG or CardPure!)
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

        var depthInjection = !string.IsNullOrWhiteSpace(built.DepthGuidance)
            ? new DepthInjection(built.DepthGuidance, built.DepthFromEnd)
            : null;

        // Token-budgeted history packing (no blind 20-message cutoff!)
        var packed = StoryContinuityEngine.PackHistoryToBudget(
            allHistory,
            built.SystemPrompt,
            built.DepthGuidance,
            userMessage,
            rpConfig.ContextBudgetTokens);

        // Background non-blocking HMB Chapter Chronicle distillation when old turns overflow the active context window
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
            memories.Count,
            triggeredLore.Count,
            rpConfig.Mode,
            currentAffect,
            packed.EstimatedPromptTokens + packed.EstimatedHistoryTokens);
    }

    private async Task<(string CleanReply, string? SelfieUrl, int MessageId, AffectState UpdatedAffect)> FinalizeAssistantTurnAsync(
        string convId,
        string cardId,
        CharacterCard card,
        string userMessage,
        string rawReply,
        string? messageUuid)
    {
        var cleanReply = SmartSelfieEngine.StripSelfieTags(rawReply);

        var memEngine = new PartnerMemoryEngine(_db);
        (cleanReply, _) = await memEngine.CommitRememberTagsAsync(cardId, cleanReply);

        // Extract optional [SCENE: location | outfit | activity] updates cleanly into .hmb state
        SceneTagUpdate? sceneUpdate;
        (cleanReply, sceneUpdate) = AffectEngine.ExtractSceneTag(cleanReply);
        if (sceneUpdate != null)
        {
            var rpCfg = await _db.GetRoleplayConfig(cardId, card);
            var changed = false;
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Location)) { rpCfg.Location = sceneUpdate.Location; changed = true; }
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Activity)) { rpCfg.Activity = sceneUpdate.Activity; changed = true; }
            if (changed) await _db.SaveRoleplayConfig(rpCfg);
            if (!string.IsNullOrWhiteSpace(sceneUpdate.Outfit))
                await _db.SetSetting($"outfit_{cardId}", sceneUpdate.Outfit);
        }

        // Update live PAD emotional affect from the assistant's reply
        var affect = AffectEngine.EvolveAffect(await _db.GetAffectState(cardId), cardId, userMessage, cleanReply);
        await _db.SaveAffectState(affect);

        string? triggerSelfieUrl = null;
        string? triggerSelfiePrompt = null;
        if (SmartSelfieEngine.ShouldAutoTriggerSelfie(userMessage) || rawReply.Contains("[SELFIE", StringComparison.OrdinalIgnoreCase))
        {
            if (await _sd.IsSdAvailableAsync())
            {
                var wardrobe = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}") ?? "casual comfortable clothes";
                var selfiePrompt = await SmartSelfieEngine.GenerateContextualSelfiePromptAsync(rawReply, userMessage, card.VisualAnchor, wardrobe, card.Name);
                var (selfieUrl, _) = await _sd.GenerateImageAsync(selfiePrompt, "", 512, 640);
                triggerSelfieUrl = selfieUrl;
                triggerSelfiePrompt = selfiePrompt;
            }
        }

        // Write chat message before gallery entry so live cross-device polls never race reconciliation
        var asstUuid = !string.IsNullOrEmpty(messageUuid) ? $"asst_{messageUuid}" : null;
        await _db.AddMessage(convId, "assistant", cleanReply, asstUuid, cardId, triggerSelfieUrl);
        if (!string.IsNullOrEmpty(triggerSelfieUrl))
        {
            await _db.SaveGalleryItem(new GalleryItem
            {
                Id = Guid.NewGuid().ToString(),
                CardId = cardId,
                ImageUrl = triggerSelfieUrl,
                Prompt = triggerSelfiePrompt ?? "",
                Caption = $"Surprise Selfie from {card.Name} ❤️",
                IsFavorite = false
            });
        }
        await _db.AddRelationshipXp(cardId, 5);
        var msgId = await _db.GetLastMessageId(convId);

        return (cleanReply, triggerSelfieUrl, msgId, affect);
    }

    private async Task WriteSseEventAsync(object payload, CancellationToken ct)
    {
        var line = $"data: {JsonSerializer.Serialize(payload)}\n\n";
        await Response.WriteAsync(line, Encoding.UTF8, ct);
        await Response.Body.FlushAsync(ct);
    }
}
