using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

public record SpeakRequestDto(string Text, string? VoiceName);

[ApiController]
[Route("api/voice")]
public class VoiceController : ControllerBase
{
    private readonly HttpClient _http = new();

    [HttpPost("speak")]
    public async Task<IActionResult> Speak([FromBody] SpeakRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.Text)) return BadRequest("Text is required.");

        // Placeholder for Piper / Kokoro ONNX local TTS engine binding
        // Generates WAV audio bytes and returns audio stream
        var cleanText = System.Text.RegularExpressions.Regex.Replace(req.Text, @"\*.*?\*", "").Trim();
        if (string.IsNullOrEmpty(cleanText)) cleanText = req.Text;

        return Ok(new
        {
            ok = true,
            message = "Voice synthesis endpoint ready.",
            text = cleanText
        });
    }
}
