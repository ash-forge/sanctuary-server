using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public static class SmartSelfieEngine
{
    private static readonly Regex ExplicitSelfieRequestRegex = new(
        @"\b(?:selfie|photo|picture|portrait|snapshot|send\s+(?:me\s+)?(?:a\s+)?(?:selfie|pic|picture|photo)|take\s+(?:a\s+)?(?:selfie|photo|pic)|show\s+(?:me\s+)?(?:your|what you're wearing|yourself)|camera|📷)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static bool ShouldAutoTriggerSelfie(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        // Explicit tag in LLM generation: [SELFIE: ...] or [PHOTO: ...]
        if (text.Contains("[SELFIE", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("[PHOTO", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("[IMAGE", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ExplicitSelfieRequestRegex.IsMatch(text);
    }

    public static Task<string> GenerateContextualSelfiePromptAsync(
        string assistantReply,
        string userMessage,
        string visualAnchor,
        string wardrobe,
        string companionName,
        LocalInferenceEngine? ai = null,
        string? activeLocation = null)
    {
        var baseAnchor = string.IsNullOrWhiteSpace(visualAnchor) ? $"1girl, solo, {companionName}" : visualAnchor;
        var outfit = string.IsNullOrWhiteSpace(wardrobe) ? "" : wardrobe.Trim();
        var location = string.IsNullOrWhiteSpace(activeLocation) ? "" : activeLocation.Trim();

        // 1. Direct explicit [SELFIE: ...] tag from assistant
        var tagMatch = Regex.Match(assistantReply, @"\[SELFIE:\s*(.*?)\]", RegexOptions.IgnoreCase);
        if (tagMatch.Success && !string.IsNullOrWhiteSpace(tagMatch.Groups[1].Value))
        {
            var extractedScene = tagMatch.Groups[1].Value.Trim();
            return Task.FromResult(BuildFinalPrompt(baseAnchor, outfit, extractedScene, location));
        }

        // 2. Check for physical action in asterisks *...*
        var actionMatches = Regex.Matches(assistantReply, @"\*(.*?)\*");
        foreach (Match match in actionMatches)
        {
            var act = match.Groups[1].Value.Trim();
            if (act.Length > 8)
            {
                var cleanAct = Regex.Replace(act, @"\b(she|he|they|her|his)\b", "", RegexOptions.IgnoreCase).Trim();
                if (cleanAct.Length > 80) cleanAct = cleanAct[..80];
                return Task.FromResult(BuildFinalPrompt(baseAnchor, outfit, cleanAct, location));
            }
        }

        // 3. Fast Zero-Overhead Prompt Template
        return Task.FromResult(BuildFinalPrompt(baseAnchor, outfit, "looking at camera, expressive portrait, soft cinematic lighting", location));
    }

    private static string BuildFinalPrompt(string baseAnchor, string wardrobe, string scene, string location)
    {
        var cleanScene = scene.Trim();
        bool hasClothingOrState =
            cleanScene.Contains("wearing", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("hoodie", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("sweater", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("shirt", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("tee", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("tank top", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("top", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("shorts", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("pants", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("sweatpants", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("jeans", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("skirt", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("dress", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("armor", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("robe", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("cloak", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("bikini", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("underwear", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("lingerie", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("towel", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("bottomless", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("pantless", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("nude", StringComparison.OrdinalIgnoreCase) ||
            cleanScene.Contains("naked", StringComparison.OrdinalIgnoreCase);

        var clothingSegment = (hasClothingOrState || string.IsNullOrWhiteSpace(wardrobe)) ? "" : $", wearing {wardrobe}";
        var locationSegment = string.IsNullOrWhiteSpace(location) || cleanScene.Contains(location, StringComparison.OrdinalIgnoreCase)
            ? ""
            : $", setting: {location}";
        return $"{baseAnchor}{clothingSegment}{locationSegment}, {cleanScene}, atmospheric natural lighting, sharp focus";
    }

    public static string StripSelfieTags(string text)
    {
        return Regex.Replace(text, @"\[SELFIE:\s*.*?\]", "", RegexOptions.IgnoreCase).Trim();
    }
}
