using System;

namespace SanctuaryServer.Models;

public class RelationshipState
{
    public string CardId { get; set; } = "default_card";
    public string Stage { get; set; } = "Dating"; // Acquaintance, Flirty, Dating, Deep Intimacy
    public string UserNickname { get; set; } = "babe";
    public string PartnerNickname { get; set; } = "cutie";
    public int IntimacyPoints { get; set; } = 100;
    public string SpecialMilestone { get; set; } = "Met last summer";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
