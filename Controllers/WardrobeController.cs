using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record SelectOutfitDto(string CardId, string OutfitId);

[ApiController]
[Route("api/partner/wardrobe")]
public class WardrobeController : ControllerBase
{
    private readonly Database _db;

    private static readonly List<WardrobeItem> PresetWardrobe = new()
    {
        new WardrobeItem { Id = "casual_tomboy", Name = "Faded Band Tee & Cutoffs 🎸", Category = "Casual", PromptDescription = "faded vintage band tee and denim cutoffs", IsActive = true },
        new WardrobeItem { Id = "cozy_hoodie", Name = "Oversized Hoodie & Shorts ☕", Category = "Cozy", PromptDescription = "oversized warm grey hoodie and soft lounge shorts", IsActive = false },
        new WardrobeItem { Id = "evening_dress", Name = "Elegant Evening Dress 👗", Category = "Formal", PromptDescription = "black fitted evening dress with silver jewelry", IsActive = false },
        new WardrobeItem { Id = "silk_pajamas", Name = "Silk Pajama Set 🌙", Category = "Sleepwear", PromptDescription = "soft silk lace pajama camisole set", IsActive = false },
        new WardrobeItem { Id = "athletic_wear", Name = "Gym Tank & Leggings 🏋️", Category = "Athletic", PromptDescription = "athletic cropped tank top and high-waisted gym leggings", IsActive = false }
    };

    public WardrobeController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public IActionResult GetWardrobe(string cardId)
    {
        return Ok(PresetWardrobe);
    }

    [HttpPost("select")]
    public async Task<IActionResult> SelectOutfit([FromBody] SelectOutfitDto dto)
    {
        var item = PresetWardrobe.Find(w => w.Id == dto.OutfitId);
        if (item == null) return BadRequest("Invalid outfit ID.");

        foreach (var w in PresetWardrobe) w.IsActive = (w.Id == dto.OutfitId);

        // Update environment state in SQLite
        await _db.SetSetting($"outfit_{dto.CardId}", item.PromptDescription);

        return Ok(new
        {
            ok = true,
            selected = item,
            message = $"Partner is now wearing: {item.Name} ❤️"
        });
    }
}
