using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/notes")]
public class LoveNotesController : ControllerBase
{
    private readonly Database _db;

    public LoveNotesController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetNotes(string cardId)
    {
        var notes = await _db.GetLoveNotes(cardId);
        if (notes.Count == 0)
        {
            var profile = await _db.GetUserProfile();
            var text = LoveNoteGenerator.GeneratePersonalNote("Riley", profile);
            var seed = new LoveNoteItem
            {
                CardId = cardId,
                NoteText = text
            };
            await _db.SaveLoveNote(seed);
            notes = new List<LoveNoteItem> { seed };
        }
        return Ok(notes);
    }

    [HttpPost("generate")]
    public async Task<IActionResult> GenerateNewNote([FromQuery] string cardId = "default_card")
    {
        var profile = await _db.GetUserProfile();
        var text = LoveNoteGenerator.GeneratePersonalNote("Riley", profile);
        var note = new LoveNoteItem
        {
            CardId = cardId,
            NoteText = text
        };
        await _db.SaveLoveNote(note);
        return Ok(new { ok = true, note });
    }

    [HttpPost]
    public async Task<IActionResult> AddNote([FromBody] LoveNoteItem note)
    {
        if (note == null || string.IsNullOrWhiteSpace(note.NoteText)) return BadRequest("Note text is required.");
        await _db.SaveLoveNote(note);
        return Ok(new { ok = true, note });
    }
}
