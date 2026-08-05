using System;

namespace SanctuaryServer.Models;

public class ScenarioItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public string SuggestedOutfit { get; set; } = "";
    public string Category { get; set; } = "Romantic"; // Romantic, Casual, Intimate, Adventure
}
