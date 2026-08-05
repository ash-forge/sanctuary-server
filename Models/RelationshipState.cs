using System;

namespace SanctuaryServer.Models;

public class RelationshipState
{
    public string CardId { get; set; } = "default_card";
    public string Stage { get; set; } = "Committed Partner (100% Deep Intimacy & Devotion)";
    public string UserNickname { get; set; } = "babe";
    public string PartnerNickname { get; set; } = "cutie";
    public string ActiveMood { get; set; } = "CozyCaring"; // CozyCaring, PlayfulWitty, PassionateIntimate, LoyalProtective
    public string SpecialMilestone { get; set; } = "Deeply in love";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
