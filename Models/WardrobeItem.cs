using System;

namespace SanctuaryServer.Models;

public class WardrobeItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CardId { get; set; } = "default_card";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "Casual"; // Casual, Sleepwear, Formal, Athletic, Cozy, Intimate
    public string PromptDescription { get; set; } = "";
    public bool IsActive { get; set; } = false;
}
