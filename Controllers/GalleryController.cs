using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/gallery")]
public class GalleryController : ControllerBase
{
    private readonly Database _db;

    public GalleryController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetGallery(string cardId)
    {
        var items = await _db.GetGalleryItems(cardId);
        return Ok(items);
    }

    [HttpPost]
    public async Task<IActionResult> AddGalleryItem([FromBody] GalleryItem item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.ImageUrl)) return BadRequest("ImageUrl is required.");
        await _db.SaveGalleryItem(item);
        return Ok(new { ok = true, item });
    }

    [HttpPost("favorite")]
    public async Task<IActionResult> ToggleFavorite([FromBody] GalleryItem item)
    {
        if (item == null) return BadRequest("Invalid item.");
        item.IsFavorite = !item.IsFavorite;
        await _db.SaveGalleryItem(item);
        return Ok(new { ok = true, isFavorite = item.IsFavorite });
    }
}
