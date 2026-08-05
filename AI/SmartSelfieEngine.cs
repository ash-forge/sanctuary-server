using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public static class SmartSelfieEngine
{
    private static readonly Regex SelfieRegex = new(
        @"(?:send|sending|take|taking|here's|here is|snap|snapping)\s+(?:a\s+)?(?:photo|pic|picture|selfie|snapshot)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static bool ShouldAutoTriggerSelfie(string text)
    {
        return SelfieRegex.IsMatch(text);
    }

    public static string ExtractSelfiePrompt(string text, string companionName, string appearanceDesc)
    {
        var cleanText = Regex.Replace(text, @"\[.*?\]", "").Trim();
        var prompt = $"1girl, {companionName}, {appearanceDesc}, {cleanText}";
        if (prompt.Length > 250) prompt = prompt[..250];
        return prompt;
    }
}
