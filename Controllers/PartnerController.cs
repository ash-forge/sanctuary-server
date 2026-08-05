using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record RequestSelfieDto(string CardId, string Outfit, string Setting);
public record SendGiftDto(string CardId, string GiftName);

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
    public IActionResult GetPartnerStatus(string cardId)
    {
        var rel = new RelationshipState
        {
            CardId = cardId,
            Stage = "Deep Intimacy",
            UserNickname = "babe",
            PartnerNickname = "Riley"
        };
        return Ok(rel);
    }

    [HttpPost("request-selfie")]
    public async Task<IActionResult> RequestPartnerSelfie([FromBody] RequestSelfieDto dto)
    {
        var ready = await _sd.IsSdAvailableAsync();
        if (!ready)
        {
            return StatusCode(503, new { error = "Local Stable Diffusion sidecar engine is offline." });
        }

        var outfit = string.IsNullOrWhiteSpace(dto.Outfit) ? "cozy comfortable clothes" : dto.Outfit;
        var setting = string.IsNullOrWhiteSpace(dto.Setting) ? "cozy bedroom" : dto.Setting;

        var prompt = $"1girl, Riley Jensen, {outfit}, in {setting}, looking at viewer, warm affectionate smile, masterpiece, best quality, realistic 8k photo";

        var (url, err) = await _sd.GenerateImageAsync(prompt, "worst quality, low quality", 512, 512);
        if (url == null) return StatusCode(500, new { error = err ?? "Selfie render failed." });

        return Ok(new
        {
            ok = true,
            url,
            message = "Here's a selfie for you babe! ❤️"
        });
    }

    [HttpPost("send-gift")]
    public IActionResult SendGift([FromBody] SendGiftDto dto)
    {
        var gift = string.IsNullOrWhiteSpace(dto.GiftName) ? "Flowers" : dto.GiftName;
        return Ok(new
        {
            ok = true,
            reply = $"Aww, thank you so much for the {gift}! You're the best, babe. ❤️"
        });
    }
}
