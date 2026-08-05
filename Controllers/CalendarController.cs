using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/calendar")]
public class CalendarController : ControllerBase
{
    private readonly Database _db;

    public CalendarController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetEvents(string cardId)
    {
        var events = await _db.GetCalendarEvents(cardId);
        if (events.Count == 0)
        {
            var seed = new CalendarEventItem
            {
                CardId = cardId,
                EventTitle = "Cozy Rainy Movie Night 🍿",
                EventDate = System.DateTime.Now.AddDays(2).ToString("yyyy-MM-dd"),
                Category = "DateNight",
                Description = "Binge watch our favorite sci-fi series with hot chocolate and heavy blankets."
            };
            await _db.SaveCalendarEvent(seed);
            events = new List<CalendarEventItem> { seed };
        }
        return Ok(events);
    }

    [HttpPost]
    public async Task<IActionResult> AddEvent([FromBody] CalendarEventItem item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.EventTitle)) return BadRequest("EventTitle is required.");
        await _db.SaveCalendarEvent(item);
        return Ok(new { ok = true, item });
    }
}
