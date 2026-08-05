using System;

namespace SanctuaryServer.Models;

public class LoveNoteItem
{
    public int Id { get; set; }
    public string CardId { get; set; } = "default_card";
    public string NoteText { get; set; } = "";
    public bool IsRead { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
