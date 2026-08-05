using System;

namespace SanctuaryServer.Models;

public class CalendarEventItem
{
    public int Id { get; set; }
    public string CardId { get; set; } = "default_card";
    public string EventTitle { get; set; } = "";
    public string EventDate { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string Category { get; set; } = "DateNight"; // DateNight, Anniversary, PlannedTrip, Milestone
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
