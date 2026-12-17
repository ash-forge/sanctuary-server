using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

public record CallMessageDto(string CardId, string UserSpeech);

[ApiController]
[Route("api/partner/call")]
public class CallSessionController : ControllerBase
{
    private readonly LocalInferenceEngine _ai;
    private readonly Database _db;

    public CallSessionController(LocalInferenceEngine ai, Database db)
    {
        _ai = ai;
        _db = db;
    }

    [HttpPost("start")]
    public async Task<IActionResult> StartCall([FromBody] CallMessageDto dto)
    {
        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        var userProfile = await _db.GetUserProfile();
        var greeting = PartnerGreetingEngine.GenerateGreeting("Riley", userProfile.UserNickname);

        return Ok(new
        {
            ok = true,
            sessionId = Guid.NewGuid().ToString("N"),
            greeting = greeting,
            message = "Voice call connected cleanly over local Wi-Fi. 📞❤️"
        });
    }

    [HttpPost("talk")]
    public async Task<IActionResult> SendCallSpeech([FromBody] CallMessageDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.UserSpeech)) return BadRequest("UserSpeech is required.");

        var cardId = string.IsNullOrWhiteSpace(dto.CardId) ? "default_card" : dto.CardId;
        var card = await _db.GetCard(cardId);
        var userProfile = await _db.GetUserProfile();

        var effectiveGender = !string.IsNullOrWhiteSpace(userProfile.Gender)
            && !userProfile.Gender.Trim().Equals("Prefer not to say", StringComparison.OrdinalIgnoreCase)
            ? userProfile.Gender.Trim() : "";
        var effectivePronouns = userProfile.ResolveEffectivePronouns();
        var identityHint = (effectiveGender, effectivePronouns) switch
        {
            ({ Length: > 0 }, { Length: > 0 }) => $" ({effectiveGender}, pronouns: {effectivePronouns})",
            ({ Length: > 0 }, _) => $" ({effectiveGender})",
            (_, { Length: > 0 }) => $" (pronouns: {effectivePronouns})",
            _ => ""
        };

        var systemPrompt = $"You are {card?.Name ?? "Riley"}, talking to {userProfile.UserName}{identityHint} on a phone call. Keep replies brief, natural, warm, and conversational.";
        var reply = await _ai.GenerateResponseAsync(systemPrompt, dto.UserSpeech);

        // Strip action asterisks for voice output
        var cleanVoiceText = System.Text.RegularExpressions.Regex.Replace(reply, @"\*.*?\*", "").Trim();
        if (string.IsNullOrEmpty(cleanVoiceText)) cleanVoiceText = reply;

        return Ok(new
        {
            ok = true,
            reply = reply,
            spokenText = cleanVoiceText
        });
    }
}
