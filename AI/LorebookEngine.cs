using System;
using System.Collections.Generic;
using System.Text;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public class LorebookEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CardId { get; set; } = "";
    public List<string> Keywords { get; set; } = new();
    public string Content { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public static class LorebookEngine
{
    public static List<LorebookEntry> FindTriggeredEntries(string text, List<LorebookEntry> entries)
    {
        var triggered = new List<LorebookEntry>();
        if (string.IsNullOrWhiteSpace(text) || entries == null) return triggered;

        var lowerText = text.ToLowerInvariant();

        foreach (var entry in entries)
        {
            if (!entry.Enabled || string.IsNullOrWhiteSpace(entry.Content)) continue;

            foreach (var kw in entry.Keywords)
            {
                if (!string.IsNullOrWhiteSpace(kw) && lowerText.Contains(kw.ToLowerInvariant()))
                {
                    triggered.Add(entry);
                    break;
                }
            }
        }
        return triggered;
    }

    public static string FormatLoreInjection(List<LorebookEntry> triggeredEntries)
    {
        if (triggeredEntries == null || triggeredEntries.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("\n[RELEVANT WORLD INFO & BACKGROUND LORE]");
        foreach (var entry in triggeredEntries)
        {
            sb.AppendLine($"- {entry.Content}");
        }
        return sb.ToString();
    }
}
