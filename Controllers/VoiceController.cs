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

    [HttpPost("tts")]
    public async Task<IActionResult> Synthesize([FromBody] TtsRequest req)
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

        var audioUrl = await _voice.SynthesizeSpeechAsync(req.Text, voiceId, req.CardId);
        if (!string.IsNullOrEmpty(audioUrl))
        {
            return Ok(new { ok = true, audioUrl = audioUrl });
        }

        return StatusCode(500, new { ok = false, error = "Failed to synthesize neural audio." });
    }
}
