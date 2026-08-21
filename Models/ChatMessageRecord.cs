using System;

namespace SanctuaryServer.Models;

public class ChatMessageRecord
{
    public int Id { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    public string? MsgUuid { get; set; }
    public string? ImageUrl { get; set; }
    public string CreatedAt { get; set; } = "";
}
