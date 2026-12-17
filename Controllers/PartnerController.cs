using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record RequestSelfieDto(string CardId, string Outfit, string Setting);
public record SendGiftDto(string CardId, string GiftName);
public record SetMoodDto(string CardId, string Mood);
public record SaveRoleplayConfigDto(
    string CardId,
    string Mode,
    string? AuthorsNote,
    int AuthorsNoteDepth = 2,
    string? Location = null,
    string? TimeOfDay = "Auto",
    string? Activity = null,
    int ContextBudgetTokens = 3500,
    bool AutoSummarize = true,
    string? RelationshipStageOverride = null,
    string? WritingStyle = null);

public record SaveLorebookDto(
    string? Id,
    string CardId,
    string Title,
    List<string> Keywords,
    string Content,
    List<string>? SecondaryKeywords = null,
    int Priority = 100,
    bool Constant = false,
    bool Recursive = true,
    int ScanDepth = 4,
    bool Enabled = true);

[ApiController]
[Route("api/partner")]
public class PartnerController : ControllerBase
{
    private readonly SdImageGenerator _sd;
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;

    public PartnerController(SdImageGenerator sd, Database db, LocalInferenceEngine ai)
    {
        _sd = sd;
        _db = db;
        _ai = ai;
    }

    [HttpGet("status/{cardId}")]
    public async Task<IActionResult> GetPartnerStatus(string cardId)
    {
        var activeMood = await _db.GetSetting($"mood_{cardId}") ?? "CozyCaring";
        var userProfile = await _db.GetUserProfile();
        var card = await _db.GetCard(cardId) ?? new CharacterCard { Id = cardId, Name = "Riley Jensen" };
        var rpConfig = await _db.GetRoleplayConfig(cardId, card);
        var xp = await _db.GetRelationshipXp(cardId);
        var progress = RelationshipEngine.ResolveProgress(rpConfig.Mode, xp, rpConfig.RelationshipStageOverride);
        var affect = await _db.GetAffectState(cardId);
        var chronicle = await _db.GetChapterChronicle(cardId);

        var rel = new RelationshipState
        {
            CardId = cardId,
            Stage = $"{progress.Status} · {progress.Intimacy}",
            UserNickname = userProfile.UserNickname,
            PartnerNickname = card.Name,
            ActiveMood = activeMood
        };

        var activity = !string.IsNullOrWhiteSpace(rpConfig.Activity)
            ? rpConfig.Activity
            : PartnerGreetingEngine.GetCurrentActivity();
        var greeting = PartnerGreetingEngine.GenerateGreeting(card.Name, userProfile.UserNickname);

        return Ok(new
        {
            relationship = rel,
            progress,
            rpConfig,
            affect,
            chronicle,
            currentActivity = activity,
            greeting
        });
    }

    [HttpGet("rp-state/{cardId}")]
    public async Task<IActionResult> GetRoleplayState(string cardId)
    {
        var card = await _db.GetCard(cardId);
        var config = await _db.GetRoleplayConfig(cardId, card);
        var affect = await _db.GetAffectState(cardId);
        var xp = await _db.GetRelationshipXp(cardId);
        var progress = RelationshipEngine.ResolveProgress(config.Mode, xp, config.RelationshipStageOverride);
        var chronicle = await _db.GetChapterChronicle(cardId);
        var lorebooks = await _db.GetLorebooks(cardId);
        var currentOutfit = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}") ?? "";

        return Ok(new
        {
            ok = true,
            config,
            affect,
            progress,
            chronicle,
            lorebooks,
            currentOutfit
        });
    }

    [HttpPost("rp-config")]
    public async Task<IActionResult> SaveRoleplayConfig([FromBody] SaveRoleplayConfigDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId.Trim();
        var existingCfg = await _db.GetRoleplayConfig(cardId);
        var cfg = new RoleplayConfig
        {
            CardId = cardId,
            Mode = string.IsNullOrWhiteSpace(dto.Mode) ? existingCfg.Mode : RoleplayModes.Normalize(dto.Mode),
            WritingStyle = string.IsNullOrWhiteSpace(dto.WritingStyle) ? existingCfg.WritingStyle : WritingStyles.Normalize(dto.WritingStyle),
            AuthorsNote = dto.AuthorsNote != null ? dto.AuthorsNote.Trim() : existingCfg.AuthorsNote,
            AuthorsNoteDepth = Math.Clamp(dto.AuthorsNoteDepth, 0, 8),
            Location = dto.Location != null ? dto.Location.Trim() : existingCfg.Location,
            TimeOfDay = string.IsNullOrWhiteSpace(dto.TimeOfDay) ? existingCfg.TimeOfDay : dto.TimeOfDay.Trim(),
            Activity = dto.Activity != null ? dto.Activity.Trim() : existingCfg.Activity,
            ContextBudgetTokens = Math.Clamp(dto.ContextBudgetTokens <= 0 ? existingCfg.ContextBudgetTokens : dto.ContextBudgetTokens, 1024, 24576),
            AutoSummarize = dto.AutoSummarize,
            RelationshipStageOverride = dto.RelationshipStageOverride != null
                ? (string.IsNullOrWhiteSpace(dto.RelationshipStageOverride) ? null : dto.RelationshipStageOverride.Trim())
                : existingCfg.RelationshipStageOverride
        };

        await _db.SaveRoleplayConfig(cfg);
        var xp = await _db.GetRelationshipXp(cardId);
        var progress = RelationshipEngine.ResolveProgress(cfg.Mode, xp, cfg.RelationshipStageOverride);

        return Ok(new
        {
            ok = true,
            config = cfg,
            progress,
            message = $"Saved {cfg.Mode} roleplay configuration."
        });
    }

    [HttpPost("summarize/{cardId}")]
    public async Task<IActionResult> SummarizeChapter(string cardId, CancellationToken ct)
    {
        var cid = string.IsNullOrWhiteSpace(cardId) ? "default_card" : cardId.Trim();
        var convId = $"session_{cid}";
        var card = await _db.GetCard(cid) ?? new CharacterCard { Id = cid, Name = "Companion" };
        var profile = await _db.GetUserProfile();
        var msgs = await _db.GetChatMessages(convId, 100);

        if (msgs.Count == 0)
            return Ok(new { ok = true, chronicle = await _db.GetChapterChronicle(cid), message = "No chat turns yet to summarize." });

        var effUser = string.IsNullOrWhiteSpace(profile.UserName) ? "User" : profile.UserName;
        var chronicle = await StoryContinuityEngine.SummarizeSpanAsync(_db, _ai, cid, card.Name, effUser, msgs, allowLlm: true, ct);
        return Ok(new
        {
            ok = true,
            chronicle,
            message = $"Chapter {chronicle.ChapterCount} distilled and anchored into 64-bit .hmb!"
        });
    }

    [HttpGet("lorebook/{cardId}")]
    public async Task<IActionResult> ListLorebook(string cardId)
    {
        var entries = await _db.GetLorebooks(cardId);
        return Ok(new { ok = true, count = entries.Count, entries });
    }

    [HttpPost("lorebook")]
    public async Task<IActionResult> SaveLorebook([FromBody] SaveLorebookDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Content))
            return BadRequest(new { ok = false, error = "Lore content is required." });

        var entry = new LorebookEntry
        {
            Id = string.IsNullOrWhiteSpace(dto.Id) ? $"lore_{Guid.NewGuid().ToString("N")[..8]}" : dto.Id.Trim(),
            CardId = string.IsNullOrWhiteSpace(dto.CardId) ? "*" : dto.CardId.Trim(),
            Title = (dto.Title ?? "").Trim(),
            Keywords = (dto.Keywords ?? new List<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList(),
            SecondaryKeywords = (dto.SecondaryKeywords ?? new List<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToList(),
            Content = dto.Content.Trim(),
            Priority = dto.Priority,
            Constant = dto.Constant,
            Recursive = dto.Recursive,
            ScanDepth = Math.Clamp(dto.ScanDepth <= 0 ? 4 : dto.ScanDepth, 1, 16),
            Enabled = dto.Enabled
        };

        await _db.SaveLorebook(entry);
        return Ok(new { ok = true, entry });
    }

    [HttpDelete("lorebook/{id}")]
    public async Task<IActionResult> DeleteLorebook(string id)
    {
        var removed = await _db.DeleteLorebook(id);
        return removed ? Ok(new { ok = true }) : NotFound(new { ok = false, error = "Lorebook entry not found." });
    }

    [HttpPost("mood")]
    public async Task<IActionResult> SetMood([FromBody] SetMoodDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Mood)) return BadRequest("Mood is required.");
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;

        await _db.SetSetting($"mood_{cardId}", dto.Mood.Trim());

        return Ok(new
        {
            ok = true,
            activeMood = dto.Mood.Trim(),
            message = $"Partner active mood set to: {dto.Mood.Trim()} ❤️"
        });
    }

    [HttpGet("greeting/{cardId}")]
    public async Task<IActionResult> GetGreeting(string cardId)
    {
        var userProfile = await _db.GetUserProfile();
        var card = await _db.GetCard(cardId) ?? new CharacterCard { Id = cardId, Name = "Riley Jensen" };
        var greeting = PartnerGreetingEngine.GenerateGreeting(card.Name, userProfile.UserNickname);
        var activity = PartnerGreetingEngine.GetCurrentActivity();
        return Ok(new { ok = true, greeting, activity });
    }

    [HttpPost("request-selfie")]
    public async Task<IActionResult> RequestPartnerSelfie([FromBody] RequestSelfieDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        var card = await _db.GetCard(cardId) ?? new CharacterCard { Id = cardId, Name = "Riley Jensen" };
        var rpCfg = await _db.GetRoleplayConfig(cardId, card);
        var savedWardrobe = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}");
        var rawOutfit = string.IsNullOrWhiteSpace(dto.Outfit) ? (savedWardrobe ?? "cozy comfortable clothes") : dto.Outfit.Trim();
        var outfit = ClothingStateEngine.NormalizeSceneOutfitTag(rawOutfit) ?? rawOutfit;
        var fallbackSetting = !string.IsNullOrWhiteSpace(rpCfg.Location) ? rpCfg.Location : "cozy bedroom";
        var rawSetting = string.IsNullOrWhiteSpace(dto.Setting) ? fallbackSetting : dto.Setting;
        var setting = System.Text.RegularExpressions.Regex.Replace(rawSetting, @"[^\u0020-\u007E]", "").Trim();
        if (string.IsNullOrWhiteSpace(setting)) setting = "cozy bedroom";

        var rawAnchor = string.IsNullOrWhiteSpace(card.VisualAnchor) ? $"1girl, solo, {card.Name}" : card.VisualAnchor;
        var poseText = ClothingStateEngine.IsRevealingOrUndressedState(outfit)
            ? "looking at camera, warm seductive smile, natural pose"
            : "candid mobile selfie, looking at camera, warm affectionate smile";
        var renderSpec = SmartSelfieEngine.BuildFinalRenderSpec(rawAnchor, outfit, poseText, setting);
        var prompt = renderSpec.PositivePrompt;
        var negativePrompt = renderSpec.NegativePrompt;

        var ready = await _sd.IsSdAvailableAsync();
        if (!ready)
        {
            return StatusCode(503, new
            {
                ok = false,
                error = "Local diffusion engine (haven-diff-server :1235) is offline. Start Haven Diffusion to render portraits."
            });
        }

        var (selfieUrl, err) = await _sd.GenerateImageAsync(
            prompt,
            negativePrompt,
            512,
            640,
            card.LoraModel,
            card.LoraWeight,
            card.LoraTriggers,
            card.SecondaryLoraModel,
            card.SecondaryLoraWeight,
            card.AutoMatchLoras);
        if (string.IsNullOrWhiteSpace(selfieUrl))
        {
            return StatusCode(502, new
            {
                ok = false,
                error = string.IsNullOrWhiteSpace(err) ? "Portrait generation failed." : err
            });
        }

        // Save to Chat History before Gallery so live cross-device polls stay 100% synced with zero race window
        var replyText = "Here's a selfie for you! ❤️";
        var convId = $"session_{cardId}";
        var existingMsgs = await _db.GetMessages(convId, 1);
        if (existingMsgs.Count == 0 && !string.IsNullOrWhiteSpace(card.FirstMsg))
        {
            await _db.AddMessage(convId, "assistant", card.FirstMsg, null, cardId);
        }

        var galleryItem = new GalleryItem
        {
            Id = Guid.NewGuid().ToString(),
            CardId = cardId,
            ImageUrl = selfieUrl,
            Prompt = prompt,
            Caption = $"Selfie in {setting} ({outfit}) ❤️",
            IsFavorite = true
        };
        await _db.AddMessage(convId, "assistant", replyText, $"gallery_{galleryItem.Id}", cardId, selfieUrl);
        await _db.SaveGalleryItem(galleryItem);
        await _db.AddRelationshipXp(cardId, 15);
        var msgId = await _db.GetLastMessageId(convId);

        return Ok(new
        {
            ok = true,
            messageId = msgId,
            url = selfieUrl,
            message = replyText
        });
    }

    [HttpPost("send-gift")]
    public async Task<IActionResult> SendGift([FromBody] SendGiftDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        var card = await _db.GetCard(cardId) ?? new CharacterCard { Id = cardId, Name = "Riley Jensen" };
        var gift = string.IsNullOrWhiteSpace(dto.GiftName) ? "Flowers" : dto.GiftName;
        var convId = $"session_{cardId}";
        var reply = $"Aww, thank you so much for the {gift}! You're the best. ❤️";

        var existingMsgs = await _db.GetMessages(convId, 1);
        if (existingMsgs.Count == 0 && !string.IsNullOrWhiteSpace(card.FirstMsg))
        {
            await _db.AddMessage(convId, "assistant", card.FirstMsg, null, cardId);
        }

        await _db.AddMessage(convId, "user", $"*Gives {card.Name} {gift}*", null, cardId);
        await _db.AddMessage(convId, "assistant", reply, null, cardId);
        await _db.AddRelationshipXp(cardId, 25);

        return Ok(new
        {
            ok = true,
            reply
        });
    }

    [HttpPost("react-touch")]
    public async Task<IActionResult> ReactToTouch([FromBody] RequestSelfieDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        await _db.AddRelationshipXp(cardId, 10);
        var userProfile = await _db.GetUserProfile();
        var name = !string.IsNullOrEmpty(userProfile.UserNickname) ? userProfile.UserNickname : "you";

        var touchReplies = new[]
        {
            $"*giggles* You always know how to make me blush, {name}! ❤️",
            $"*leans in softly* I love when you hold my hand...",
            $"*smiles warmly* Hey, what's on your mind? ✨",
            $"*blushes* Mm, your hands are always so warm, {name}.",
            $"*wraps arms around you* Just staying close to you makes my day."
        };

        var reply = touchReplies[Random.Shared.Next(touchReplies.Length)];
        return Ok(new
        {
            ok = true,
            reply,
            blush = true
        });
    }
}
