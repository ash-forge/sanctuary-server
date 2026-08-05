using System;
using System.Text.RegularExpressions;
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

        var lower = userMessage.ToLower();

        // Pattern matching for automatic long-term memory extraction
        if (lower.Contains("my favorite") || lower.Contains("i love ") || lower.Contains("i like "))
        {
            await _db.AddMemory(cardId, $"User preference/like mentioned: \"{userMessage}\"", "preference");
        }
        else if (lower.Contains("i work as") || lower.Contains("my job") || lower.Contains("i live in"))
        {
            await _db.AddMemory(cardId, $"User personal detail: \"{userMessage}\"", "fact");
        }
        else if (lower.Contains("remember that") || lower.Contains("don't forget"))
        {
            await _db.AddMemory(cardId, $"Important note: \"{userMessage}\"", "important");
        }
    }
}
