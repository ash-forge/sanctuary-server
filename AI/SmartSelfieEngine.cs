using System;
using System.Text.RegularExpressions;

namespace SanctuaryServer.AI;

public static class SmartSelfieEngine
{
    private static readonly Regex SelfieRegex = new(
        @"(?:send|sending|take|taking|here's|here is|snap|snapping|look|check out|thought you'd like|wanted to show)\s+(?:a\s+)?(?:photo|pic|picture|selfie|snapshot|look|outfit)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static bool ShouldAutoTriggerSelfie(string text)
    {
        return SelfieRegex.IsMatch(text) || text.Contains("[SELFIE", StringComparison.OrdinalIgnoreCase);
    }

    public static string ExtractSelfiePrompt(string text, string companionName, string appearanceDesc)
    {
        var match = Regex.Match(text, @"\[SELFIE:\s*(.*?)\]", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return $"1girl, {companionName}, {appearanceDesc}, {match.Groups[1].Value.Trim()}";
        }

        var cleanText = Regex.Replace(text, @"\[.*?\]", "").Trim();
        var prompt = $"1girl, {companionName}, {appearanceDesc}, {cleanText}";
        if (prompt.Length > 250) prompt = prompt[..250];
        return prompt;
    }

    public static string StripSelfieTags(string text)
    {
        return Regex.Replace(text, @"\[SELFIE:\s*.*?\]", "", RegexOptions.IgnoreCase).Trim();
    }
}
