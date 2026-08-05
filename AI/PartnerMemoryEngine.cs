using System;
using System.Collections.Generic;
using System.Text;

namespace SanctuaryServer.AI;

public class PartnerMemoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CardId { get; set; } = "";
    public string Category { get; set; } = "Preference"; // Preference, InsideJoke, Milestone, Promise
    public string MemoryText { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class PartnerMemoryEngine
{
    public static string FormatMemoryInjection(List<PartnerMemoryItem> memories)
    {
        if (memories == null || memories.Count == 0) return "";

        var sb = new StringBuilder();
        sb.AppendLine("\n[PARTNER SHARED MEMORIES & USER PREFERENCES]");
        foreach (var mem in memories)
        {
            sb.AppendLine($"- [{mem.Category}] {mem.MemoryText}");
        }
        return sb.ToString();
    }
}
