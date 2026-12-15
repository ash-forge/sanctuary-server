using System;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public class RelationshipProgress
{
    public string Status { get; set; } = "Devoted Partner";
    public string Intimacy { get; set; } = "100% Immediate & Unconstrained";
    public string Description { get; set; } = "Full passion, complete trust, and zero restrictions.";
    public int Xp { get; set; }
    public int Level { get; set; } = 5;
}

public static class RelationshipEngine
{
    public static RelationshipProgress GetImmediateIntimacy(int xp = 0)
    {
        return new RelationshipProgress
        {
            Status = "Devoted Partner",
            Intimacy = "100% Immediate & Unconstrained",
            Description = "Deeply bonded, warm, loyal, and open to mutual romance and passion.",
            Xp = xp,
            Level = 5
        };
    }

    public static RelationshipProgress ResolveProgress(string rpMode, int xp, string? stageOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(stageOverride) &&
            !stageOverride.Equals("Dynamic", StringComparison.OrdinalIgnoreCase) &&
            !stageOverride.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return new RelationshipProgress
            {
                Status = stageOverride.Trim(),
                Intimacy = "Custom Scenario Stage",
                Description = $"Current relationship dynamic with the user: {stageOverride.Trim()}.",
                Xp = xp,
                Level = Math.Clamp(1 + xp / 60, 1, 5)
            };
        }

        var norm = RoleplayModes.Normalize(rpMode);
        if (norm == RoleplayModes.DevotedPartner)
            return GetImmediateIntimacy(xp);

        if (norm == RoleplayModes.CardPure)
        {
            return new RelationshipProgress
            {
                Status = "Defined by Character Card",
                Intimacy = "Card-Driven",
                Description = "Follow the exact relationship dynamic established in the character card and chat history.",
                Xp = xp,
                Level = Math.Clamp(1 + xp / 60, 1, 5)
            };
        }

        // Dynamic progression for FantasyRpg, SlowBurn, and SliceOfLife
        return xp switch
        {
            < 30 => new RelationshipProgress
            {
                Status = "First Encounter / Guarded",
                Intimacy = "Tier 1 · Testing Trust",
                Description = "Still sizing the user up; maintain authentic character boundaries, intrigue, and natural friction rather than instant devotion.",
                Xp = xp,
                Level = 1
            },
            < 80 => new RelationshipProgress
            {
                Status = "Reluctant Allies / Growing Spark",
                Intimacy = "Tier 2 · Shared Trials",
                Description = "Warming up through shared moments; playful tension, guarded vulnerability, and emerging chemistry.",
                Xp = xp,
                Level = 2
            },
            < 160 => new RelationshipProgress
            {
                Status = "Trusted Confidant",
                Intimacy = "Tier 3 · Deep Trust",
                Description = "Genuine loyalty and emotional openness; willing to share secrets, banter freely, and lean into closeness.",
                Xp = xp,
                Level = 3
            },
            < 300 => new RelationshipProgress
            {
                Status = "Deeply Bonded / Romantic Tension",
                Intimacy = "Tier 4 · Passionate Connection",
                Description = "Strong mutual devotion and unmistakable romantic/physical chemistry earned through shared history.",
                Xp = xp,
                Level = 4
            },
            _ => new RelationshipProgress
            {
                Status = "Soulbound & Devoted",
                Intimacy = "Tier 5 · Unbreakable Bond",
                Description = "Unshakable loyalty, deep intimacy, and effortless emotional shorthand built over many chapters together.",
                Xp = xp,
                Level = 5
            }
        };
    }
}
