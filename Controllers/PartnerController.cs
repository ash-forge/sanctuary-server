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
        var setting = string.IsNullOrWhiteSpace(dto.Setting) ? "cozy bedroom" : dto.Setting;
        var anchor = string.IsNullOrWhiteSpace(card.VisualAnchor) ? $"1girl, solo, {card.Name}" : card.VisualAnchor;
        var prompt = $"{anchor}, wearing {outfit}, in {setting}, candid mobile selfie, looking at camera, warm affectionate smile";

        string selfieUrl = "/uploads/default_partner_portrait.png";
        var ready = await _sd.IsSdAvailableAsync();
        if (ready)
        {
            var (url, err) = await _sd.GenerateImageAsync(prompt, "", 512, 768);
            if (!string.IsNullOrEmpty(url))
            {
                selfieUrl = url;
            }
        }

        // Save to Gallery database so it appears in Mobile Gallery tab for this specific companion
        var galleryItem = new GalleryItem
        {
            Id = Guid.NewGuid().ToString(),
            CardId = cardId,
            ImageUrl = selfieUrl,
            Prompt = prompt,
            Caption = $"Selfie in {setting} ({outfit}) ❤️",
            IsFavorite = true
        };
        await _db.SaveGalleryItem(galleryItem);
        await _db.AddRelationshipXp(cardId, 15);

        return Ok(new
        {
            ok = true,
            url = selfieUrl,
            message = "Here's a selfie for you babe! ❤️"
        });
    }

    [HttpPost("send-gift")]
    public async Task<IActionResult> SendGift([FromBody] SendGiftDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        var gift = string.IsNullOrWhiteSpace(dto.GiftName) ? "Flowers" : dto.GiftName;
        await _db.AddRelationshipXp(cardId, 25);

        return Ok(new
        {
            ok = true,
            reply = $"Aww, thank you so much for the {gift}! You're the best, babe. ❤️"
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
