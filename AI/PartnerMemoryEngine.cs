using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using SanctuaryServer.Data;

namespace SanctuaryServer.AI;

public class PartnerMemoryEngine
{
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
            await _db.AddMemoryIfUnique(cardId, $"Important memory: \"{trimmed}\"", "important");
        }
        else if (lower.Contains("my name is ") || lower.Contains("call me "))
        {
            await _db.AddMemoryIfUnique(cardId, $"User identity/nickname: \"{trimmed}\"", "identity");
        }
        else if (lower.Contains("my favorite") || lower.Contains("i love ") || lower.Contains("i really like ") || lower.Contains("i enjoy "))
        {
            await _db.AddMemoryIfUnique(cardId, $"User preference: \"{trimmed}\"", "preference");
        }
        else if (lower.Contains("i hate ") || lower.Contains("i dislike ") || lower.Contains("i'm allergic to"))
        {
            await _db.AddMemoryIfUnique(cardId, $"User boundary/dislike: \"{trimmed}\"", "boundary");
        }
        else if (lower.Contains("i work as") || lower.Contains("my job") || lower.Contains("i live in") || lower.Contains("my birthday"))
        {
            await _db.AddMemoryIfUnique(cardId, $"User personal detail: \"{trimmed}\"", "fact");
        }
    }

    public static string FormatMemoryInjection(List<string>? memories)
    {
        if (memories == null || memories.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine("\n\n[LONG-TERM PRIVATE MEMORY VAULT — 100% LOCAL]");
        sb.AppendLine("You naturally remember these details about the user from previous conversations (weave them organically when relevant without listing them robotically):");
        foreach (var m in memories)
        {
            if (!string.IsNullOrWhiteSpace(m))
                sb.AppendLine($"- {m}");
        }
        return sb.ToString();
    }
}
