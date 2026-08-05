using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

public record SoundscapeItem(string Id, string Name, string Category, string AudioUrl);

[ApiController]
[Route("api/partner/soundscapes")]
public class SoundscapeController : ControllerBase
{
    private static readonly List<SoundscapeItem> DefaultSoundscapes = new()
    {
        new SoundscapeItem("rain_fireplace", "Rain & Crackling Fireplace 🌧️🔥", "Cozy", "/audio/rain_fireplace.mp3"),
        new SoundscapeItem("lofi_late_night", "Lofi Chill Beats 🌌🎧", "Relaxation", "/audio/lofi_chill.mp3"),
        new SoundscapeItem("ocean_waves", "Night Ocean Waves & Breeze 🌊", "Nature", "/audio/ocean_waves.mp3"),
        new SoundscapeItem("coffee_shop", "Cozy Acoustic Coffee Shop ☕", "Acoustic", "/audio/coffee_shop.mp3")
    };

    [HttpGet]
    public IActionResult GetSoundscapes()
    {
        return Ok(DefaultSoundscapes);
    }
}
