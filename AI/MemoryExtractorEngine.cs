using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SanctuaryServer.Data;

namespace SanctuaryServer.AI;

public static class MemoryExtractorEngine
{
    private static readonly Regex PreferencePattern = new(
        @"(?:i\s+(?:love|like|enjoy|prefer|want|crave|need|hate|dislike|always|never|work\s+as|am\s+a|feel)|my\s+(?:favorite|job|name|birthday|hobby|food|dream|kink|fantasy|desire|secret))\s+([^.,;!\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static async Task ExtractAndSaveMemoryAsync(string cardId, string userMessage, Database db)
    {
        if (string.IsNullOrWhiteSpace(userMessage) || userMessage.Length < 6) return;

        var matches = PreferencePattern.Matches(userMessage);
        foreach (Match match in matches)
        {
            var fact = match.Value.Trim();
            if (fact.Length >= 8 && fact.Length <= 120)
            {
                await db.AddMemory(cardId, $"User shared: \"{fact}\"", "preference");
            }
        }
    }
}
