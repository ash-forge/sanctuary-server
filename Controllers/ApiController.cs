using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api")]
public class ApiController : ControllerBase
{
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;

    public ApiController(Database db, LocalInferenceEngine ai)
    {
        _db = db;
        _ai = ai;
    }

    [HttpGet("health")]
    public async Task<IActionResult> Health()
    {
        var aiHealthy = await _ai.IsHealthyAsync();
        return Ok(new
        {
            status = "online",
            app = "Project Sanctuary Server",
            version = "1.0.0-offline",
            ai_status = aiHealthy ? "ready" : "offline_standby",
            timestamp = DateTime.UtcNow
        });
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        var port = await _db.GetSetting("ServerPort", "5200");
        return Ok(new { port });
    }

    [HttpGet("cards")]
    public async Task<IActionResult> GetCards()
    {
        var cards = await _db.GetCards();
        return Ok(cards);
    }

    [HttpPost("cards")]
    public async Task<IActionResult> SaveCard([FromBody] Models.CharacterCard card)
    {
        if (string.IsNullOrWhiteSpace(card.Id)) card.Id = Guid.NewGuid().ToString("N");
        await _db.SaveCard(card);
        return Ok(new { ok = true, card });
    }

    [HttpPost("cards/upload")]
    public async Task<IActionResult> UploadCardFile(Microsoft.AspNetCore.Http.IFormFile file)
    {
        if (file == null || file.Length == 0) return BadRequest("File is empty.");

        using var ms = new System.IO.MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();

        Models.CharacterCard card;
        if (file.FileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            card = Cards.CardParser.ParsePng(bytes);
        }
        else
        {
            var json = System.Text.Encoding.UTF8.GetString(bytes);
            card = Cards.CardParser.ParseJson(json);
        }

        await _db.SaveCard(card);
        return Ok(new { ok = true, card });
    }
}
