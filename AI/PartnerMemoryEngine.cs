using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SanctuaryServer.Data;

namespace SanctuaryServer.AI;

public class PartnerMemoryEngine
{
    private static readonly Regex RememberTagRegex = new(
        @"\[REMEMBER:\s*([^|\]]+)\|\s*([^|\]]+)\|\s*([^\]]+)\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly Database _db;

    public PartnerMemoryEngine(Database db)
    {
        _db = db;
    }

    public async Task ExtractAndSaveMemories(string cardId, string userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage)) return;

        var trimmed = userMessage.Trim();
        if (trimmed.Length > 280) trimmed = trimmed[..280] + "…";
        var lower = trimmed.ToLowerInvariant();

        if (lower.Contains("remember that") || lower.Contains("don't forget") || lower.Contains("never forget") || lower.Contains("keep in mind"))
        {
            await _db.AddMemoryIfUnique(cardId, trimmed, "EMOTIONAL", "Pinned Memory");
        }
        else if (lower.Contains("my name is ") || lower.Contains("call me "))
        {
            await _db.AddMemoryIfUnique(cardId, trimmed, "CORE_IDENTITY", "User Identity");
        }
        else if (lower.Contains("my favorite") || lower.Contains("i love ") || lower.Contains("i really like ") || lower.Contains("i enjoy "))
        {
            await _db.AddMemoryIfUnique(cardId, trimmed, "SEMANTIC", "User Preference");
        }
        else if (lower.Contains("i hate ") || lower.Contains("i dislike ") || lower.Contains("i'm allergic to"))
        {
            await _db.AddMemoryIfUnique(cardId, trimmed, "CORE_IDENTITY", "User Boundary");
        }
        else if (lower.Contains("i work as") || lower.Contains("my job") || lower.Contains("i live in") || lower.Contains("my birthday"))
        {
            await _db.AddMemoryIfUnique(cardId, trimmed, "SEMANTIC", "Personal Fact");
        }
    }

    /// <summary>
    /// Extracts any [REMEMBER: CATEGORY | Title | Content] tags emitted by a companion,
    /// commits them into the native 64-bit .hmb vault, and strips the tags from visible reply text.
    /// </summary>
    public async Task<(string CleanedReply, int CommittedCount)> CommitRememberTagsAsync(string cardId, string reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return (reply ?? "", 0);
        var matches = RememberTagRegex.Matches(reply);
        if (matches.Count == 0) return (reply, 0);

        int count = 0;
        foreach (Match m in matches)
        {
            var cat = HmbVaultEngine.NormalizeCognitiveCategory(m.Groups[1].Value);
            var title = m.Groups[2].Value.Trim();
            var content = m.Groups[3].Value.Trim();
            if (string.IsNullOrWhiteSpace(content)) continue;
            if (await _db.AddMemoryIfUnique(cardId, content, cat, title))
                count++;
        }

        var cleaned = RememberTagRegex.Replace(reply, "").Trim();
        return (cleaned, count);
    }

    public static string FormatMemoryInjection(List<string>? memories)
    {
        if (memories == null || memories.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("\n\n[Hierarchical Memory Buffer (HMB) 64-Bit Semantic Recall]:");
        sb.AppendLine("Recalled from your 100% local .hmb binary vault (weave naturally when relevant; you may commit new permanent memories using [REMEMBER: CATEGORY | Concept Title | Content]):");
        foreach (var m in memories)
        {
            if (!string.IsNullOrWhiteSpace(m))
                sb.AppendLine($"• {m}");
        }
        sb.AppendLine("[End Memory Context]");
        return sb.ToString();
    }
}
