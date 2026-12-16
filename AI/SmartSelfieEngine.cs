using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public sealed record ContextualSceneRenderSpec(string PositivePrompt, string NegativePrompt);

public static class SmartSelfieEngine
{
    private static readonly Regex ExplicitSelfieRequestRegex = new(
        @"\b(?:selfie|photo|picture|portrait|snapshot|send\s+(?:me\s+)?(?:a\s+)?(?:selfie|pic|picture|photo)|take\s+(?:a\s+)?(?:selfie|photo|pic)|show\s+(?:me\s+)?(?:your|what you're wearing|yourself)|camera|📷)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    private static readonly Regex LeadingSubjectRegex = new(
        @"^(?:(?:1girl|2girls|1boy|solo)\s*,\s*)+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool ShouldAutoTriggerSelfie(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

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
        var spec = BuildContextualSceneSpec(assistantReply, userMessage, visualAnchor, wardrobe, companionName, activeLocation);
        return Task.FromResult(spec.PositivePrompt);
    }

    public static ContextualSceneRenderSpec BuildContextualSceneSpec(
        string assistantReply,
        string userMessage,
        string visualAnchor,
        string wardrobe,
        string companionName,
        string? activeLocation = null)
    {
        var rawAnchor = string.IsNullOrWhiteSpace(visualAnchor) ? $"1girl, solo, {companionName}" : visualAnchor;
        var normalizedOutfit = !string.IsNullOrWhiteSpace(wardrobe)
            ? (ClothingStateEngine.NormalizeSceneOutfitTag(wardrobe) ?? wardrobe.Trim())
            : "";
        var location = string.IsNullOrWhiteSpace(activeLocation) ? "" : activeLocation.Trim();

        // 1. Direct explicit [SELFIE: ...] tag from assistant
        var tagMatch = Regex.Match(assistantReply ?? "", @"\[SELFIE:\s*(.*?)\]", RegexOptions.IgnoreCase);
        if (tagMatch.Success && !string.IsNullOrWhiteSpace(tagMatch.Groups[1].Value))
        {
            var extractedScene = tagMatch.Groups[1].Value.Trim();
            return BuildFinalRenderSpec(rawAnchor, normalizedOutfit, extractedScene, location);
        }

        // 2. Scan ALL physical *...* actions and pick the richest visual/clothing/pose action
        var actionMatches = Regex.Matches(assistantReply ?? "", @"\*(.*?)\*");
        var candidateActions = new List<string>();
        foreach (Match match in actionMatches)
        {
            var act = match.Groups[1].Value.Trim();
            if (act.Length > 8)
                candidateActions.Add(act);
        }

        if (candidateActions.Count > 0)
        {
            var chosen = candidateActions.LastOrDefault(HasClothingOrVisualCue)
                ?? candidateActions.OrderByDescending(a => a.Length).First();
            var cleanAct = Regex.Replace(chosen, @"\b(she|he|they|her|his)\b", "", RegexOptions.IgnoreCase).Trim();
            cleanAct = Regex.Replace(cleanAct, @"\s+", " ").Trim();
            if (cleanAct.Length > 120) cleanAct = cleanAct[..120].Trim();
            return BuildFinalRenderSpec(rawAnchor, normalizedOutfit, cleanAct, location);
        }

        // 3. Fast Zero-Overhead Prompt Template
        var defaultScene = ClothingStateEngine.IsRevealingOrUndressedState(normalizedOutfit)
            ? "looking at camera, warm seductive smile, soft cinematic lighting"
            : "looking at camera, expressive portrait, soft cinematic lighting";
        return BuildFinalRenderSpec(rawAnchor, normalizedOutfit, defaultScene, location);
    }

    private static bool HasClothingOrVisualCue(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return ClothingStateEngine.IsNudeState(text) ||
               ClothingStateEngine.IsToplessState(text) ||
               ClothingStateEngine.IsBottomlessState(text) ||
               ContainsExplicitClothingTerm(text);
    }

    private static bool ContainsExplicitClothingTerm(string cleanScene)
    {
        return cleanScene.Contains("wearing", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("hoodie", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("sweater", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("shirt", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("tee", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("tank top", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("crop top", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("shorts", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("pants", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("sweatpants", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("jeans", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("skirt", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("dress", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("gown", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("nightgown", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("armor", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("robe", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("cloak", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("corset", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("bodysuit", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("kimono", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("bikini", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("swimsuit", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("underwear", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("lingerie", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("bra", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("panties", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("towel", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("bottomless", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("pantless", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("topless", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("nude", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("naked", StringComparison.OrdinalIgnoreCase) ||
               cleanScene.Contains("unclothed", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds a CLIP-optimal Diffusion prompt that front-loads the live clothing/undressed state
    /// right after the subject prefix (tokens #3-#15 for maximum SD 1.5 / SDXL adherence), strips
    /// conflicting garments from VisualAnchor and stale [SELFIE:] tags, and generates a strong
    /// weighted negative prompt.
    /// </summary>
    public static ContextualSceneRenderSpec BuildFinalRenderSpec(string rawAnchor, string wardrobe, string scene, string location)
    {
        var effectiveWardrobe = !string.IsNullOrWhiteSpace(wardrobe)
            ? (ClothingStateEngine.NormalizeSceneOutfitTag(wardrobe) ?? wardrobe.Trim())
            : "";

        // Sanitize scene: strips '|' pipe leaks, parentheticals, negated garment phrases, and stale clothes overridden by live wardrobe
        var cleanScene = ClothingStateEngine.SanitizeSceneText(scene, effectiveWardrobe);
        var sceneHasClothing = HasClothingOrVisualCue(cleanScene);
        var effectiveAttireSource = !string.IsNullOrWhiteSpace(effectiveWardrobe)
            ? effectiveWardrobe
            : (sceneHasClothing ? cleanScene : "");

        var strippedAnchor = !string.IsNullOrWhiteSpace(effectiveAttireSource)
            ? ClothingStateEngine.StripClothingFromVisualAnchor(rawAnchor, effectiveAttireSource)
            : rawAnchor.Trim();

        // Extract subject prefix (e.g. "1girl, solo") so live attire sits IMMEDIATELY after it in CLIP token slots #3-#15!
        var subjectPrefix = strippedAnchor.Contains("2girls", StringComparison.OrdinalIgnoreCase)
            ? "2girls"
            : "1girl, solo";
        var identityBody = LeadingSubjectRegex.Replace(strippedAnchor, "").Trim().TrimStart(',').Trim();

        var frontAttire = !string.IsNullOrWhiteSpace(effectiveWardrobe)
            ? ClothingStateEngine.FormatDiffusionFrontAttire(effectiveWardrobe)
            : "";

        var parts = new List<string> { subjectPrefix };
        if (!string.IsNullOrWhiteSpace(frontAttire)) parts.Add(frontAttire);
        if (!string.IsNullOrWhiteSpace(identityBody)) parts.Add(identityBody);
        if (!string.IsNullOrWhiteSpace(location) && !cleanScene.Contains(location, StringComparison.OrdinalIgnoreCase))
            parts.Add($"in {location}");
        if (!string.IsNullOrWhiteSpace(cleanScene)) parts.Add(cleanScene);

        var positive = string.Join(", ", parts);
        var negative = ClothingStateEngine.BuildClothingNegativePrompt(
            !string.IsNullOrWhiteSpace(effectiveWardrobe) ? effectiveWardrobe : cleanScene);

        return new ContextualSceneRenderSpec(positive, negative);
    }

    public static string StripSelfieTags(string text)
    {
        return Regex.Replace(text, @"\[SELFIE:\s*.*?\]", "", RegexOptions.IgnoreCase).Trim();
    }
}
