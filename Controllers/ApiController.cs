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
    private readonly SdSidecarManager _sd;

    public ApiController(Database db, LocalInferenceEngine ai, SdSidecarManager sd)
    {
        _db = db;
        _ai = ai;
        _sd = sd;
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

            // Save the PNG image as the character avatar
            var avatarDir = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "wwwroot", "avatars");
            System.IO.Directory.CreateDirectory(avatarDir);
            var avatarFile = System.IO.Path.Combine(avatarDir, $"{card.Id}.png");
            await System.IO.File.WriteAllBytesAsync(avatarFile, bytes);
            card.AvatarPath = $"/avatars/{card.Id}.png";
        }
        else
        {
            var json = System.Text.Encoding.UTF8.GetString(bytes);
            card = Cards.CardParser.ParseJson(json);
        }

        await _db.SaveCard(card);
        return Ok(new { ok = true, card });
    }

    [HttpPost("cards/import-json")]
    public async Task<IActionResult> ImportCardJson([FromBody] System.Text.Json.JsonElement payload)
    {
        var rawJson = payload.GetRawText();
        var card = await TavernImportEngine.ImportFromJsonAsync(rawJson, _db);
        if (card != null)
        {
            return Ok(new { ok = true, card });
        }
        return BadRequest(new { ok = false, error = "Failed to parse character card JSON." });
    }

    public record GenerateFantasyRequestDto(string Concept);

    [HttpPost("cards/generate-fantasy")]
    public async Task<IActionResult> GenerateFantasy([FromBody] GenerateFantasyRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.Concept)) return BadRequest(new { ok = false, error = "Concept is required." });
        var generator = new FantasyCompanionGenerator(_ai, _db);
        var card = await generator.GenerateFantasyCardAsync(req.Concept);
        return Ok(new { ok = true, card });
    }

    [HttpGet("loras")]
    public IActionResult GetInstalledLoras()
    {
        var loras = LoraRegistry.GetInstalledLoras();
        return Ok(loras);
    }

    public record DownloadLoraRequestDto(string Url, string? CustomName = null);

    [HttpPost("loras/download")]
    public async Task<IActionResult> DownloadLora([FromBody] DownloadLoraRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.Url)) return BadRequest(new { ok = false, error = "URL is required." });
        var (success, path, error) = await ModelDownloaderEngine.DownloadLoraAsync(req.Url, req.CustomName);
        if (success)
        {
            return Ok(new { ok = true, message = "LoRA downloaded successfully!", path });
        }
        return StatusCode(500, new { ok = false, error });
    }

    [HttpGet("sd/models")]
    public IActionResult GetSdModels()
    {
        var models = _sd.GetAvailableBaseModels();
        return Ok(new
        {
            activeModel = _sd.ActiveModelFileName,
            models
        });
    }

    public record SwitchSdModelRequestDto(string ModelFileName);

    [HttpPost("sd/switch-model")]
    public async Task<IActionResult> SwitchSdModel([FromBody] SwitchSdModelRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.ModelFileName)) return BadRequest(new { ok = false, error = "Model file name is required." });
        var success = await _sd.SwitchBaseModelAsync(req.ModelFileName);
        if (success)
        {
            return Ok(new { ok = true, activeModel = _sd.ActiveModelFileName, message = $"Successfully switched base diffusion model to {req.ModelFileName}!" });
        }
        return StatusCode(500, new { ok = false, error = $"Failed to hot-swap to model {req.ModelFileName}." });
    }
}
