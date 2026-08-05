using System;

namespace SanctuaryServer.Models;

public class PartnerDiaryEntry
{
    public int Id { get; set; }
    public string CardId { get; set; } = "default_card";
    public string EntryDate { get; set; } = DateTime.Now.ToString("yyyy-MM-dd");
    public string Mood { get; set; } = "Thoughtful";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
