using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

public record TtsRequest(string Text, string? Voice, string? CardId);

[ApiController]
[Route("api/voice")]
public class VoiceController : ControllerBase
{
    private readonly NeuralVoiceService _voice;
    private readonly Database _db;

    public VoiceController(NeuralVoiceService voice, Database db)
    {
        _voice = voice;
        _db = db;
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var diag = await _voice.GetDiagnosticsAsync(ct);
        return Ok(new
        {
            ok = true,
            offlineOnly = diag.OfflineOnly,
            engine = diag.ActiveEngine,
            available = diag.Available,
            isNeural = diag.IsNeural,
            installed = diag.Installed,
            canStart = !diag.IsNeural && diag.Installed,
            managed = diag.Managed,
            endpoint = diag.Endpoint
        });
    }

    [HttpGet("voices")]
    public async Task<IActionResult> ListVoices(CancellationToken ct)
    {
        var diag = await _voice.GetDiagnosticsAsync(ct);
        var voices = await _voice.ListAvailableVoicesAsync(ct);
        return Ok(new
        {
            ok = true,
            engine = diag.ActiveEngine,
            isNeural = diag.IsNeural,
            installed = diag.Installed,
            canStart = !diag.IsNeural && diag.Installed,
            managed = diag.Managed,
            endpoint = diag.Endpoint,
            count = voices.Count,
            voices
        });
    }

    [HttpPost("tts")]
    public async Task<IActionResult> Synthesize([FromBody] TtsRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Text)) return BadRequest("Text is required.");

        var voiceId = req.Voice;
        if (string.IsNullOrWhiteSpace(voiceId) && !string.IsNullOrWhiteSpace(req.CardId))
        {
            var card = await _db.GetCard(req.CardId);
            if (card != null && !string.IsNullOrWhiteSpace(card.VoiceModel))
            {
                voiceId = card.VoiceModel;
            }
        }

        var result = await _voice.SynthesizeSpeechDetailedAsync(req.Text, voiceId, req.CardId, ct);
        if (result != null && !string.IsNullOrEmpty(result.AudioUrl))
        {
            return Ok(new
            {
                ok = true,
                audioUrl = result.AudioUrl,
                engine = result.Engine,
                isNeural = result.IsNeural
            });
        }

        return StatusCode(500, new { ok = false, error = "Failed to synthesize neural audio." });
    }
}
