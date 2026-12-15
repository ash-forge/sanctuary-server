using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public class LorebookEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CardId { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> Keywords { get; set; } = new();
    public List<string> SecondaryKeywords { get; set; } = new();
    public string Content { get; set; } = "";
    public int Priority { get; set; } = 100;
    public bool Constant { get; set; } = false;
    public bool Recursive { get; set; } = true;
    public int ScanDepth { get; set; } = 4;
    public bool Enabled { get; set; } = true;
}

public static class LorebookEngine
{
    public static List<LorebookEntry> FindTriggeredEntries(string text, List<LorebookEntry> entries)
        => FindTriggeredEntries(text, null, entries, maxTokens: 600);

    /// <summary>
    /// Multi-turn recursive World Info resolver:
    /// 1. Always includes enabled Constant entries.
    /// 2. Scans the latest user message plus the most recent N turns of history (per entry ScanDepth).
    /// 3. Runs up to 2 recursive passes so triggered lore entries can chain-activate related world entries.
    /// 4. Orders by Constant -> Priority descending and respects a strict token budget.
    /// </summary>
    public static List<LorebookEntry> FindTriggeredEntries(
        string latestText,
        List<ChatMessageRecord>? recentHistory,
        List<LorebookEntry>? entries,
        int maxTokens = 600,
        int maxRecursionDepth = 2)
    {
        if (entries == null || entries.Count == 0) return new List<LorebookEntry>();

        var enabled = entries.Where(e => e.Enabled && !string.IsNullOrWhiteSpace(e.Content)).ToList();
        if (enabled.Count == 0) return new List<LorebookEntry>();

        // Pre-build descending history text windows so each entry honors its ScanDepth cleanly
        var historyTexts = new List<string>();
        if (!string.IsNullOrWhiteSpace(latestText))
            historyTexts.Add(latestText);
        if (recentHistory != null && recentHistory.Count > 0)
        {
            for (int i = recentHistory.Count - 1; i >= 0 && historyTexts.Count < 16; i--)
            {
                if (!string.IsNullOrWhiteSpace(recentHistory[i].Content))
                    historyTexts.Add(recentHistory[i].Content);
            }
        }

        var matched = new List<LorebookEntry>();
        var matchedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pass 0: Constant entries + direct history-window keyword triggers
        foreach (var entry in enabled)
        {
            if (entry.Constant)
            {
                if (matchedIds.Add(entry.Id)) matched.Add(entry);
                continue;
            }

            int depth = Math.Clamp(entry.ScanDepth <= 0 ? 4 : entry.ScanDepth, 1, 16);
            var corpus = string.Join("\n", historyTexts.Take(depth)).ToLowerInvariant();
            if (MatchesEntry(corpus, entry))
            {
                if (matchedIds.Add(entry.Id)) matched.Add(entry);
            }
        }

        // Pass 1..maxRecursionDepth: Recursive chaining across already-triggered lore text
        for (int pass = 0; pass < maxRecursionDepth; pass++)
        {
            var recursiveCorpus = string.Join("\n", matched.Where(m => m.Recursive).Select(m => m.Content)).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(recursiveCorpus)) break;

            bool addedAny = false;
            foreach (var entry in enabled)
            {
                if (matchedIds.Contains(entry.Id)) continue;
                if (MatchesEntry(recursiveCorpus, entry))
                {
                    matchedIds.Add(entry.Id);
                    matched.Add(entry);
                    addedAny = true;
                }
            }
            if (!addedAny) break;
        }

        // Apply priority ordering & token budget
        var ordered = matched
            .OrderByDescending(e => e.Constant)
            .ThenByDescending(e => e.Priority)
            .ToList();

        var budgeted = new List<LorebookEntry>();
        int usedTokens = 0;
        int budget = Math.Max(120, maxTokens);

        foreach (var entry in ordered)
        {
            int est = EstimateTokens(entry.Content) + 8;
            if (budgeted.Count > 0 && usedTokens + est > budget)
                continue;
            budgeted.Add(entry);
            usedTokens += est;
        }

        return budgeted;
    }

    private static bool MatchesEntry(string lowerCorpus, LorebookEntry entry)
    {
        if (string.IsNullOrWhiteSpace(lowerCorpus) || entry.Keywords == null || entry.Keywords.Count == 0)
            return false;

        bool primaryHit = false;
        foreach (var kw in entry.Keywords)
        {
            if (!string.IsNullOrWhiteSpace(kw) && lowerCorpus.Contains(kw.Trim().ToLowerInvariant()))
            {
                primaryHit = true;
                break;
            }
        }
        if (!primaryHit) return false;

        if (entry.SecondaryKeywords != null && entry.SecondaryKeywords.Count > 0)
        {
            foreach (var skw in entry.SecondaryKeywords)
            {
                if (!string.IsNullOrWhiteSpace(skw) && lowerCorpus.Contains(skw.Trim().ToLowerInvariant()))
                    return true;
            }
            return false;
        }

        return true;
    }

    private static int EstimateTokens(string s) => string.IsNullOrEmpty(s) ? 0 : (int)Math.Ceiling(s.Length / 3.8);

    public static string FormatLoreInjection(List<LorebookEntry> triggeredEntries)
    {
        if (triggeredEntries == null || triggeredEntries.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("\n[WORLD INFO & BACKGROUND LORE]");
        foreach (var entry in triggeredEntries)
        {
            var label = !string.IsNullOrWhiteSpace(entry.Title) ? $"{entry.Title.Trim()}: " : "";
            sb.AppendLine($"- {label}{entry.Content.Trim()}");
        }
        return sb.ToString();
    }
}
