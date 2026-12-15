using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record RequestSelfieDto(string CardId, string Outfit, string Setting);
public record SendGiftDto(string CardId, string GiftName);
public record SetMoodDto(string CardId, string Mood);

[ApiController]
[Route("api/partner")]
public class PartnerController : ControllerBase
{
    private readonly SdImageGenerator _sd;
    private readonly Database _db;

    public PartnerController(SdImageGenerator sd, Database db)
    {
        _sd = sd;
        _db = db;
    }

    [HttpGet("status/{cardId}")]
    public async Task<IActionResult> GetPartnerStatus(string cardId)
    {
        var activeMood = await _db.GetSetting($"mood_{cardId}") ?? "CozyCaring";
        var userProfile = await _db.GetUserProfile();
        var card = await _db.GetCard(cardId) ?? new CharacterCard { Id = cardId, Name = "Riley Jensen" };
        var progress = RelationshipEngine.GetImmediateIntimacy();

        var rel = new RelationshipState
        {
            CardId = cardId,
            Stage = "Devoted Partner (100% Immediate Intimacy & Passion)",
            UserNickname = userProfile.UserNickname,
            PartnerNickname = card.Name,
            ActiveMood = activeMood
        };

        var activity = PartnerGreetingEngine.GetCurrentActivity();
        var greeting = PartnerGreetingEngine.GenerateGreeting(card.Name, userProfile.UserNickname);

        return Ok(new
        {
            relationship = rel,
            progress = progress,
            currentActivity = activity,
            greeting = greeting
        });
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
        var savedWardrobe = await _db.GetSetting($"outfit_{cardId}") ?? await _db.GetSetting($"wardrobe_{cardId}");
        var outfit = string.IsNullOrWhiteSpace(dto.Outfit) ? (savedWardrobe ?? "cozy comfortable clothes") : dto.Outfit;
        var rawSetting = string.IsNullOrWhiteSpace(dto.Setting) ? "cozy bedroom" : dto.Setting;
        var setting = System.Text.RegularExpressions.Regex.Replace(rawSetting, @"[^\u0020-\u007E]", "").Trim();
        if (string.IsNullOrWhiteSpace(setting)) setting = "cozy bedroom";

        var anchor = string.IsNullOrWhiteSpace(card.VisualAnchor) ? $"1girl, solo, {card.Name}" : card.VisualAnchor;
        var prompt = $"{anchor}, wearing {outfit}, in {setting}, candid mobile selfie, looking at camera, warm affectionate smile";

        var ready = await _sd.IsSdAvailableAsync();
        if (!ready)
        {
            return StatusCode(503, new
            {
                ok = false,
                error = "Local diffusion engine (haven-diff-server :1235) is offline. Start Haven Diffusion to render portraits."
            });
        }

        var (selfieUrl, err) = await _sd.GenerateImageAsync(prompt, "", 512, 640);
        if (string.IsNullOrWhiteSpace(selfieUrl))
        {
            return StatusCode(502, new
            {
                ok = false,
                error = string.IsNullOrWhiteSpace(err) ? "Portrait generation failed." : err
            });
        }

        // Save to Chat History before Gallery so live cross-device polls stay 100% synced with zero race window
        var replyText = "Here's a selfie for you babe! ❤️";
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
        var reply = $"Aww, thank you so much for the {gift}! You're the best, babe. ❤️";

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
        var name = !string.IsNullOrEmpty(userProfile.UserNickname) ? userProfile.UserNickname : "babe";
        
        var touchReplies = new[]
        {
            $"*giggles* You always know how to make me blush, {name}! ❤️",
            $"*leans in softly* I love when you hold my hand...",
            $"*smiles warmly* Hey handsome, what's on your mind? ✨",
            $"*blushes* Mm, your hands are always so warm, {name}.",
            $"*wraps arms around you* Just staying close to you makes my day."
        };

        var reply = touchReplies[System.Random.Shared.Next(touchReplies.Length)];
        return Ok(new
        {
            ok = true,
            reply = reply,
            blush = true
        });
    }
}
