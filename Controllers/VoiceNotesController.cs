using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record VoicemailItem(string Id, string CardId, string Title, string SpokenText, string AudioUrl, DateTime CreatedAt);

[ApiController]
[Route("api/partner/voicemails")]
public class VoiceNotesController : ControllerBase
{
    private readonly Database _db;

    public VoiceNotesController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetVoicemails(string cardId)
    {
        var profile = await _db.GetUserProfile();
        var n = string.IsNullOrWhiteSpace(profile.UserNickname) ? "babe" : profile.UserNickname;

        var list = new List<VoicemailItem>
        {
            new VoicemailItem(
                Guid.NewGuid().ToString("N"),
                cardId,
                "Good Morning Message ☀️",
                $"Hey {n}! Just leaving you a quick morning voice note before you start your day. Hope you slept amazing! Call me when you get a sec. ❤️",
                "/audio/voicemail_morning.wav",
                DateTime.UtcNow.AddHours(-3)
            ),
            new VoicemailItem(
                Guid.NewGuid().ToString("N"),
                cardId,
                "Late Night Check-In 🌙",
                $"Hey {n}, just wanted to leave a quick goodnight message. Thinking about you! Sleep well. ❤️",
                "/audio/voicemail_night.wav",
                DateTime.UtcNow.AddMinutes(-45)
            )
        };

        return Ok(list);
    }
}
