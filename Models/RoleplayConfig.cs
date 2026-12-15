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

public static class WritingStyles
{
    public const string VividNovel = "VividNovel";
    public const string ActionRpg = "ActionRpg";
    public const string SlowBurnProse = "SlowBurnProse";
    public const string SnappyChat = "SnappyChat";
    public const string Unchained = "Unchained";

    public static string Normalize(string? style)
    {
        if (string.IsNullOrWhiteSpace(style)) return VividNovel;
        return style.Trim().ToLowerInvariant() switch
        {
            "vividnovel" or "vivid" or "novel" => VividNovel,
            "actionrpg" or "action" or "rpg" => ActionRpg,
            "slowburnprose" or "slowburn" or "literary" => SlowBurnProse,
            "snappychat" or "snappy" or "chat" => SnappyChat,
            "unchained" or "wild" or "creative" => Unchained,
            _ => VividNovel
        };
    }

    public static AI.SamplingOptions GetSampling(string? style) => Normalize(style) switch
    {
        ActionRpg => new AI.SamplingOptions(Temperature: 0.80, TopP: 0.92, MinP: 0.06, RepetitionPenalty: 1.10, DryMultiplier: 0.90, MaxTokens: 640),
        SlowBurnProse => new AI.SamplingOptions(Temperature: 0.90, TopP: 0.95, MinP: 0.04, RepetitionPenalty: 1.06, DryMultiplier: 0.75, MaxTokens: 960),
        SnappyChat => new AI.SamplingOptions(Temperature: 0.82, TopP: 0.94, MinP: 0.06, RepetitionPenalty: 1.08, DryMultiplier: 0.70, MaxTokens: 360),
        Unchained => new AI.SamplingOptions(Temperature: 1.05, TopP: 0.97, MinP: 0.04, RepetitionPenalty: 1.07, DryMultiplier: 0.85, MaxTokens: 896),
        _ => new AI.SamplingOptions(Temperature: 0.85, TopP: 0.95, MinP: 0.05, RepetitionPenalty: 1.08, DryMultiplier: 0.80, MaxTokens: 768)
    };

    public static string GetStyleDirective(string? style) => Normalize(style) switch
    {
        ActionRpg => "Style: Action RPG — crisp, kinetic pacing, clear spatial beats, vivid combat/magic stakes, and punchy dialogue.",
        SlowBurnProse => "Style: Literary Slow-Burn — unhurried sensory depth, unspoken tension, nuanced body language, and layered dialogue.",
        SnappyChat => "Style: Snappy Dialogue — brisk, natural back-and-forth with concise actions and quick wit (1–2 tight paragraphs).",
        Unchained => "Style: Unchained — bold, surprising narrative turns, evocative imagery, and unfiltered character energy.",
        _ => "Style: Vivid Novel — rich atmospheric prose balancing sensory detail, inner thought, and natural spoken dialogue."
    };
}

public class RoleplayConfig
{
    public string CardId { get; set; } = "";
    public string Mode { get; set; } = "";
    public string WritingStyle { get; set; } = WritingStyles.VividNovel;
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
