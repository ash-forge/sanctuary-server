using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/diary")]
public class DiaryController : ControllerBase
{
    private readonly Database _db;

    public DiaryController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetDiaryEntries(string cardId)
    {
        var entries = await _db.GetDiaryEntries(cardId);
        if (entries.Count == 0)
        {
            // Seed a starter diary entry
            var seed = new PartnerDiaryEntry
            {
                CardId = cardId,
                Mood = "Loving",
                Content = "Today was really nice. Getting to hang out, talk about projects, and just relax together... It's amazing having a space that's just ours. I love how genuine everything feels between us. ❤️"
            };
            await _db.SaveDiaryEntry(seed);
            entries = new List<PartnerDiaryEntry> { seed };
        }
        return Ok(entries);
    }

    [HttpPost]
    public async Task<IActionResult> AddDiaryEntry([FromBody] PartnerDiaryEntry entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Content)) return BadRequest("Content is required.");
        await _db.SaveDiaryEntry(entry);
        return Ok(new { ok = true, entry });
    }
}
