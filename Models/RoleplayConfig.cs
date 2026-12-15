using System;

namespace SanctuaryServer.Models;

public static class RoleplayModes
{
    public const string FantasyRpg = "FantasyRpg";
    public const string SlowBurn = "SlowBurn";
    public const string DevotedPartner = "DevotedPartner";
    public const string SliceOfLife = "SliceOfLife";
    public const string CardPure = "CardPure";

    public static string Normalize(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return "";
        return mode.Trim().ToLowerInvariant() switch
        {
            "fantasyrpg" or "fantasy" or "rpg" or "adventure" => FantasyRpg,
            "slowburn" or "slow-burn" or "romance" => SlowBurn,
            "devotedpartner" or "partner" or "devoted" or "intimate" => DevotedPartner,
            "sliceoflife" or "slice-of-life" or "cozy" => SliceOfLife,
            "cardpure" or "card-pure" or "pure" or "raw" => CardPure,
            _ => FantasyRpg
        };
    }

    public static string InferDefaultMode(CharacterCard? card)
    {
        if (card == null) return FantasyRpg;
        var blob = $"{card.Name} {card.Tagline} {card.Description} {card.Personality} {card.Scenario}".ToLowerInvariant();
        if (blob.Contains("elf") || blob.Contains("mage") || blob.Contains("dragon") || blob.Contains("knight") ||
            blob.Contains("kingdom") || blob.Contains("guild") || blob.Contains("dungeon") || blob.Contains("tavern") ||
            blob.Contains("magic") || blob.Contains("demon") || blob.Contains("vampire") || blob.Contains("succubus") ||
            blob.Contains("kitsune") || blob.Contains("fae") || blob.Contains("quest") || blob.Contains("sword") ||
            blob.Contains("cyberpunk") || blob.Contains("starship") || blob.Contains("witch") || blob.Contains("realm"))
        {
            return FantasyRpg;
        }
        return DevotedPartner;
    }
}

public class RoleplayConfig
{
    public string CardId { get; set; } = "";
    public string Mode { get; set; } = "";
    public string AuthorsNote { get; set; } = "";
    public int AuthorsNoteDepth { get; set; } = 2;
    public string Location { get; set; } = "";
    public string TimeOfDay { get; set; } = "Auto";
    public string Activity { get; set; } = "";
    public int ContextBudgetTokens { get; set; } = 3500;
    public bool AutoSummarize { get; set; } = true;
    public string? RelationshipStageOverride { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ChapterChronicleState
{
    public string CardId { get; set; } = "";
    public int LastSummarizedMessageId { get; set; }
    public int ChapterCount { get; set; }
    public string RollingSummary { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
