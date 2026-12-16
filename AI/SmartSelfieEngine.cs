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
        var outfit = string.IsNullOrWhiteSpace(wardrobe) ? "" : wardrobe.Trim();
        var location = string.IsNullOrWhiteSpace(activeLocation) ? "" : activeLocation.Trim();

        // 1. Direct explicit [SELFIE: ...] tag from assistant
        var tagMatch = Regex.Match(assistantReply ?? "", @"\[SELFIE:\s*(.*?)\]", RegexOptions.IgnoreCase);
        if (tagMatch.Success && !string.IsNullOrWhiteSpace(tagMatch.Groups[1].Value))
        {
            var extractedScene = tagMatch.Groups[1].Value.Trim();
            return BuildFinalRenderSpec(rawAnchor, outfit, extractedScene, location);
        }

        // 2. Scan ALL physical *...* actions and pick the richest visual/clothing/pose action (never stop at "*smiles warmly*")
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
            // Prefer the last action that mentions clothing/undressing/pose, otherwise the longest/most descriptive action
            var chosen = candidateActions.LastOrDefault(HasClothingOrVisualCue)
                ?? candidateActions.OrderByDescending(a => a.Length).First();
            var cleanAct = Regex.Replace(chosen, @"\b(she|he|they|her|his)\b", "", RegexOptions.IgnoreCase).Trim();
            cleanAct = Regex.Replace(cleanAct, @"\s+", " ").Trim();
            if (cleanAct.Length > 150) cleanAct = cleanAct[..150].Trim();
            return BuildFinalRenderSpec(rawAnchor, outfit, cleanAct, location);
        }

        // 3. Fast Zero-Overhead Prompt Template
        return BuildFinalRenderSpec(rawAnchor, outfit, "looking at camera, expressive portrait, soft cinematic lighting", location);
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

    private static ContextualSceneRenderSpec BuildFinalRenderSpec(string rawAnchor, string wardrobe, string scene, string location)
    {
        var cleanScene = scene.Trim();
        var sceneHasClothing = HasClothingOrVisualCue(cleanScene);
        var effectiveAttireSource = !string.IsNullOrWhiteSpace(wardrobe) ? wardrobe : (sceneHasClothing ? cleanScene : "");

        // Strip conflicting old clothes baked into the card's VisualAnchor whenever live attire or scene specifies clothing/nudity!
        var baseAnchor = !string.IsNullOrWhiteSpace(effectiveAttireSource)
            ? ClothingStateEngine.StripClothingFromVisualAnchor(rawAnchor, effectiveAttireSource)
            : rawAnchor;

        // Always include live wardrobe attire unless the scene already describes the exact same clothing/nudity state
        var formattedWardrobe = ClothingStateEngine.FormatAttireForDiffusion(wardrobe);
        var includeWardrobe = !string.IsNullOrWhiteSpace(formattedWardrobe) &&
                              (!sceneHasClothing || ClothingStateEngine.IsNudeState(wardrobe) || ClothingStateEngine.IsToplessState(wardrobe));

        var clothingSegment = includeWardrobe ? $", {formattedWardrobe}" : "";
        var locationSegment = string.IsNullOrWhiteSpace(location) || cleanScene.Contains(location, StringComparison.OrdinalIgnoreCase)
            ? ""
            : $", setting: {location}";

        var positive = $"{baseAnchor}{clothingSegment}{locationSegment}, {cleanScene}, atmospheric natural lighting, sharp focus";
        var negative = ClothingStateEngine.BuildClothingNegativePrompt(!string.IsNullOrWhiteSpace(wardrobe) ? wardrobe : cleanScene);

        return new ContextualSceneRenderSpec(positive, negative);
    }

    public static string StripSelfieTags(string text)
    {
        return Regex.Replace(text, @"\[SELFIE:\s*.*?\]", "", RegexOptions.IgnoreCase).Trim();
    }
}
