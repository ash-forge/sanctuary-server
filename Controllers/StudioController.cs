using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

public record RenderStudioImageRequest(
    string? CompanionName,
    string? Outfit,
    string? Setting,
    string? Pose,
    string? Lighting,
    int? Width,
    int? Height
);

[ApiController]
[Route("api/studio")]
public class StudioController : ControllerBase
{
    private readonly SdImageGenerator _sd;
    private readonly Database _db;

    public StudioController(SdImageGenerator sd, Database db)
    {
        _sd = sd;
        _db = db;
    }

    [HttpPost("render")]
    public async Task<IActionResult> RenderStudioImage([FromBody] RenderStudioImageRequest req)
    {
        var ready = await _sd.IsSdAvailableAsync();
        if (!ready)
        {
            return StatusCode(503, new { error = "Local diffusion engine (haven-diff-server :1235 / sd-server :7860) is not running." });
        }

        var charName = string.IsNullOrWhiteSpace(req?.CompanionName) ? "Riley Jensen" : req.CompanionName;
        var outfit = string.IsNullOrWhiteSpace(req?.Outfit) ? "casual cozy clothes" : req.Outfit;
        var setting = string.IsNullOrWhiteSpace(req?.Setting) ? "cozy bedroom" : req.Setting;
        var pose = string.IsNullOrWhiteSpace(req?.Pose) ? "looking at viewer, warm smile" : req.Pose;
        var lighting = string.IsNullOrWhiteSpace(req?.Lighting) ? "soft ambient lighting" : req.Lighting;

        var fullPrompt = $"1girl, {charName}, {outfit}, in {setting}, {pose}, {lighting}, masterpiece, best quality, highly detailed, realistic 8k photo";

        var (imgUrl, err) = await _sd.GenerateImageAsync(
            fullPrompt,
            "worst quality, low quality, distorted, bad anatomy, deformed",
            req?.Width ?? 512,
            req?.Height ?? 512
        );

        if (!string.IsNullOrEmpty(err)) return BadRequest(new { error = err });

        return Ok(new { url = imgUrl, prompt = fullPrompt });
    }

    [HttpPost("vrm-snap")]
    public async Task<IActionResult> RenderVrmSnap([FromBody] RenderStudioImageRequest req)
    {
        var ready = await _sd.IsSdAvailableAsync();
        if (!ready) return StatusCode(503, new { error = "Offline SD sidecar not active." });

        var pose = string.IsNullOrWhiteSpace(req?.Pose) ? "standing naturally, 3D VRM pose" : req.Pose;
        var fullPrompt = $"1girl, Riley Jensen, 3D avatar pose {pose}, masterpiece, best quality, photorealistic, 8k render";

        var (imgUrl, err) = await _sd.GenerateImageAsync(fullPrompt, "distorted, low quality", 512, 512);
        if (!string.IsNullOrEmpty(err)) return BadRequest(new { error = err });

        return Ok(new { ok = true, url = imgUrl, pose = pose });
    }
}
