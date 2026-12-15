using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public sealed record PackedContextWindow(
    List<ChatMessageRecord> ActiveHistory,
    List<ChatMessageRecord> OverflowMessages,
    int EstimatedPromptTokens,
    int EstimatedHistoryTokens);

/// <summary>
/// Token-budgeted conversation packer and rolling 64-bit HMB Chapter Chronicle distiller.
/// Prevents both sudden context-window overflow and 20-turn amnesia across long fantasy campaigns.
/// </summary>
public static class StoryContinuityEngine
{
    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        return (int)Math.Ceiling(text.Length / 3.8) + 4;
    }

    public static PackedContextWindow PackHistoryToBudget(
        List<ChatMessageRecord> allRecentMessages,
        string systemPrompt,
        string? depthGuidance,
        string latestUserMessage,
        int totalContextBudgetTokens = 3500,
        int replyReserveTokens = 650)
    {
        var promptTokens = EstimateTokens(systemPrompt) + EstimateTokens(depthGuidance) + EstimateTokens(latestUserMessage) + 32;
        var historyBudget = Math.Max(450, Math.Clamp(totalContextBudgetTokens, 1024, 24576) - promptTokens - Math.Min(replyReserveTokens, totalContextBudgetTokens / 3));

        var active = new List<ChatMessageRecord>();
        int usedHistoryTokens = 0;

        // Walk backward from newest to oldest, packing as many full turns as fit inside historyBudget
        int splitIdx = allRecentMessages.Count;
        for (int i = allRecentMessages.Count - 1; i >= 0; i--)
        {
            var msg = allRecentMessages[i];
            int cost = EstimateTokens(msg.Content) + 6;
            if (active.Count >= 4 && usedHistoryTokens + cost > historyBudget)
            {
                break;
            }
            active.Add(msg);
            usedHistoryTokens += cost;
            splitIdx = i;
        }

        active.Reverse();
        var overflow = splitIdx > 0
            ? allRecentMessages.Take(splitIdx).ToList()
            : new List<ChatMessageRecord>();

        return new PackedContextWindow(active, overflow, promptTokens, usedHistoryTokens);
    }

    /// <summary>
    /// Distills newly-overflowed (or requested) turns into a concise Chapter Chronicle entry,
    /// persisted both in the rolling chronicle state and as a permanent EPISODIC anchor in 64-bit .hmb.
    /// Uses live haven-cpp when available and falls back deterministically if offline/standby.
    /// </summary>
    public static async Task<ChapterChronicleState> SummarizeSpanAsync(
        Database db,
        LocalInferenceEngine ai,
        string cardId,
        string charName,
        string userName,
        List<ChatMessageRecord> messagesToSummarize,
        bool allowLlm = true,
        CancellationToken ct = default)
    {
        var state = await db.GetChapterChronicle(cardId);
        var fresh = messagesToSummarize
            .Where(m => m.Id > state.LastSummarizedMessageId && !string.IsNullOrWhiteSpace(m.Content))
            .OrderBy(m => m.Id)
            .ToList();

        if (fresh.Count == 0)
            return state;

        var transcriptSb = new StringBuilder();
        foreach (var m in fresh.TakeLast(24))
        {
            var speaker = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? charName : userName;
            var snippet = m.Content.Trim();
            if (snippet.Length > 340) snippet = snippet[..340] + "…";
            transcriptSb.AppendLine($"{speaker}: {snippet}");
        }

        string? distilled = null;
        if (allowLlm && await ai.IsHealthyAsync())
        {
            try
            {
                var sys = "You are a concise fantasy story archivist. Summarize the key plot events, locations visited, promises made, items gained, and emotional turning points in 2-4 crisp bullet points. No meta-commentary or filler.";
                var prompt = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(state.RollingSummary))
                {
                    prompt.AppendLine("EXISTING CHRONICLE:");
                    prompt.AppendLine(state.RollingSummary);
                    prompt.AppendLine();
                }
                prompt.AppendLine("NEW SCENE EXCERPT TO MERGE:");
                prompt.AppendLine(transcriptSb.ToString());
                prompt.AppendLine("\nWrite an updated compact chronicle (max 140 words) capturing both prior continuity and new events:");

                var llmSummary = await ai.GenerateResponseAsync(
                    sys,
                    prompt.ToString(),
                    history: null,
                    sampling: new SamplingOptions(Temperature: 0.35, TopP: 0.9, MinP: 0.05, RepetitionPenalty: 1.05, DryMultiplier: 0.0, MaxTokens: 240),
                    ct: ct);

                if (!string.IsNullOrWhiteSpace(llmSummary) &&
                    !llmSummary.Contains("Offline standby", StringComparison.OrdinalIgnoreCase))
                {
                    distilled = llmSummary.Trim();
                }
            }
            catch { }
        }

        // Deterministic fallback extractive chronicle if LLM is offline or busy
        if (string.IsNullOrWhiteSpace(distilled))
        {
            var bullets = new List<string>();
            if (!string.IsNullOrWhiteSpace(state.RollingSummary))
            {
                foreach (var line in state.RollingSummary.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(3))
                    bullets.Add(line.Trim());
            }

            var firstSpeaker = string.Equals(fresh.First().Role, "assistant", StringComparison.OrdinalIgnoreCase) ? charName : userName;
            var lastSpeaker = string.Equals(fresh.Last().Role, "assistant", StringComparison.OrdinalIgnoreCase) ? charName : userName;
            var keySnippet = BuildExtractiveBeat(fresh, charName, userName);
            bullets.Add($"- Chapter {state.ChapterCount + 1}: {keySnippet} ({fresh.Count} turns between {firstSpeaker} and {lastSpeaker}).");
            distilled = string.Join("\n", bullets.TakeLast(5));
        }

        if (distilled.Length > 1400)
            distilled = distilled[..1400].TrimEnd() + "…";

        state.CardId = cardId;
        state.ChapterCount++;
        state.LastSummarizedMessageId = fresh.Max(m => m.Id);
        state.RollingSummary = distilled;
        state.UpdatedAt = DateTime.UtcNow;

        await db.SaveChapterChronicle(state);

        // Also anchor this chapter permanently in the 64-bit .hmb semantic vector store!
        var anchorFact = BuildExtractiveBeat(fresh, charName, userName);
        if (!string.IsNullOrWhiteSpace(anchorFact))
        {
            await db.AddMemoryIfUnique(
                cardId,
                anchorFact,
                category: "EPISODIC",
                conceptTitle: $"Chapter {state.ChapterCount} Chronicle");
        }

        return state;
    }

    private static string BuildExtractiveBeat(List<ChatMessageRecord> msgs, string charName, string userName)
    {
        var picks = msgs
            .Where(m => !string.IsNullOrWhiteSpace(m.Content))
            .OrderByDescending(m => m.Content.Length)
            .Take(2)
            .OrderBy(m => m.Id)
            .Select(m =>
            {
                var who = string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? charName : userName;
                var clean = m.Content.Replace("\r", " ").Replace("\n", " ").Trim();
                if (clean.Length > 130) clean = clean[..130] + "…";
                return $"{who}: \"{clean}\"";
            });
        return string.Join(" -> ", picks);
    }
}
