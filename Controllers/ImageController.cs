using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

public record GenerateImageRequest(string Prompt, string? NegativePrompt, int? Width, int? Height);

[ApiController]
[Route("api/image")]
public class ImageController : ControllerBase
{
    private readonly SdImageGenerator _sd;
    private readonly Database _db;

    public ImageController(SdImageGenerator sd, Database db)
    {
        _sd = sd;
        _db = db;
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status()
    {
        var ready = await _sd.IsSdAvailableAsync();
        return Ok(new { ready, port = _sd.SdPort });
    }

    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GenerateImageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Prompt)) return BadRequest("Prompt is required.");

        var ready = await _sd.IsSdAvailableAsync();
        if (!ready)
        {
            return StatusCode(503, new { error = "Local diffusion engine (haven-diff-server :1235 / sd-server :7860) is not running." });
        }

        var (imgUrl, err) = await _sd.GenerateImageAsync(
            req.Prompt,
            req.NegativePrompt ?? "",
            req.Width ?? 512,
            req.Height ?? 512
        );

        if (imgUrl == null)
        {
            return StatusCode(500, new { error = err ?? "Image generation failed." });
        }

        return Ok(new { ok = true, url = imgUrl });
    }
}
