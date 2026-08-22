using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Chat;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record SendMessageRequest(string ConversationId, string CardId, string Message, string? MessageUuid);
public record RawChatRequest(string SystemPrompt, string UserPrompt, double Temperature = 0.8, double TopP = 0.95);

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
        var msgs = await _db.GetMessages(conversationId);
        if (msgs.Count == 0 && conversationId.StartsWith("session_"))
        {
            var cardId = conversationId.Substring("session_".Length);
            var card = await _db.GetCard(cardId);
            if (card != null && !string.IsNullOrWhiteSpace(card.FirstMsg))
            {
                await _db.AddMessage(conversationId, "assistant", card.FirstMsg, null, cardId);
                msgs = await _db.GetMessages(conversationId);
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

    [HttpPost("raw")]
    public async Task<IActionResult> RawChat([FromBody] RawChatRequest req)
    {
        var reply = await _ai.GenerateResponseAsync(req.SystemPrompt, req.UserPrompt);
        return Ok(new { reply });
    }

    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] SendMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Message)) return BadRequest("Message is required.");

        var cardId = string.IsNullOrWhiteSpace(req.CardId) ? "default_card" : req.CardId;
        var convId = string.IsNullOrWhiteSpace(req.ConversationId) ? $"session_{cardId}" : req.ConversationId;

        // Fetch recent conversation history prior to new message for LLM context
        var recentHistory = await _db.GetChatMessages(convId, 10);
        if (recentHistory.Count == 0)
        {
            var existingCard = await _db.GetCard(cardId);
            if (existingCard != null && !string.IsNullOrWhiteSpace(existingCard.FirstMsg))
            {
                await _db.AddMessage(convId, "assistant", existingCard.FirstMsg, null, cardId);
                recentHistory = await _db.GetChatMessages(convId, 10);
            }
        }

        // 1. Save user message
        await _db.AddMessage(convId, "user", req.Message, req.MessageUuid, cardId);

        // Extract and save long-term memory facts automatically
        var memoryEngine = new PartnerMemoryEngine(_db);
        await memoryEngine.ExtractAndSaveMemories(cardId, req.Message);

        // 2. Fetch card or fallback
        var card = await _db.GetCard(cardId) ?? new CharacterCard
        {
            Id = cardId,
            Name = "Riley Jensen",
            Description = "A loving tomboy roomie who is fiercely practical, warm, and loyal.",
            SystemPrompt = "Speak in natural, casual everyday conversational language. Speak smoothly as a real person. NEVER use robotic or technical jargon."
        };

        // 3. Check for Lorebook triggers
        var loreEntries = await _db.GetLorebooks(cardId);
        var triggeredLore = LorebookEngine.FindTriggeredEntries(req.Message, loreEntries);

        // 4. Build system prompt with 100% Virtual Partner Devotion, User Persona, Active Outfit, and Mood Directive
        var activeOutfit = await _db.GetSetting($"outfit_{cardId}") ?? "faded band tee & denim cutoffs";
        var activeMood = await _db.GetSetting($"mood_{cardId}") ?? "CozyCaring";
        var envState = new EnvironmentState { CardId = cardId, CurrentOutfit = activeOutfit, Location = "Cozy living room" };
        var userProfile = await _db.GetUserProfile();
        var relState = new RelationshipState { CardId = cardId, Stage = "Committed Partner (100% Deep Intimacy & Devotion)", UserNickname = userProfile.UserNickname, PartnerNickname = card.Name, ActiveMood = activeMood };
        var systemPrompt = SanctuaryPromptBuilder.BuildSystemPrompt(card, userProfile.UserName, null, envState, relState, userProfile);
        if (triggeredLore.Count > 0)
        {
            systemPrompt += LorebookEngine.FormatLoreInjection(triggeredLore);
        }

        // 5. Generate AI response with multi-turn conversation context
        var reply = await _ai.GenerateResponseAsync(systemPrompt, req.Message, recentHistory);
        if (string.IsNullOrWhiteSpace(reply))
        {
            reply = "I'm right here with you. (Offline standby)";
        }

        // Clean selfie tags from assistant reply text
        var cleanReply = SmartSelfieEngine.StripSelfieTags(reply);

        // 6. Check for selfie trigger ONLY when user explicitly asks or explicit [SELFIE] tag
        string? triggerSelfieUrl = null;
        if (SmartSelfieEngine.ShouldAutoTriggerSelfie(req.Message) || reply.Contains("[SELFIE", StringComparison.OrdinalIgnoreCase))
        {
            var sdAvailable = await _sd.IsSdAvailableAsync();
            if (sdAvailable)
            {
                var wardrobe = await _db.GetSetting($"wardrobe_{cardId}") ?? "casual comfortable clothes";
                var selfiePrompt = await SmartSelfieEngine.GenerateContextualSelfiePromptAsync(reply, req.Message, card.VisualAnchor, wardrobe, card.Name);
                var (selfieUrl, _) = await _sd.GenerateImageAsync(selfiePrompt);
                triggerSelfieUrl = selfieUrl;

                if (!string.IsNullOrEmpty(selfieUrl))
                {
                    await _db.SaveGalleryItem(new GalleryItem
                    {
                        Id = Guid.NewGuid().ToString(),
                        CardId = cardId,
                        ImageUrl = selfieUrl,
                        Prompt = selfiePrompt,
                        Caption = $"Surprise Selfie from {card.Name} ❤️",
                        IsFavorite = false
                    });
                }
            }
        }

        // 7. Save assistant reply with attached character-isolated image
        var asstUuid = !string.IsNullOrEmpty(req.MessageUuid) ? $"asst_{req.MessageUuid}" : null;
        await _db.AddMessage(convId, "assistant", cleanReply, asstUuid, cardId, triggerSelfieUrl);
        await _db.AddRelationshipXp(cardId, 5);

        return Ok(new
        {
            ok = true,
            reply = cleanReply,
            selfieUrl = triggerSelfieUrl
        });
    }
}
