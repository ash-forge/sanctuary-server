using System;
using System.Collections.Concurrent;
using System.Text;

namespace SanctuaryServer.Chat;

public sealed class InflightTurnSnapshot
{
    public string ConversationId { get; init; } = "";
    public string CardId { get; init; } = "";
    public string CardName { get; init; } = "";
    public string? MessageUuid { get; init; }
    public bool Active { get; init; }
    public string PartialReply { get; init; } = "";
    public int? MessageId { get; init; }
    public string? RenderJobId { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? FinishedAtUtc { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// Tracks live per-conversation generation state across client disconnects so mobile apps
/// returning from background or network handoffs can seamlessly reattach to an active reply
/// (or pick up the finished messageId / async renderJobId immediately).
/// </summary>
public sealed class InflightGenerationTracker
{
    private sealed class Entry
    {
        public readonly object Gate = new();
        public string ConversationId { get; init; } = "";
        public string CardId { get; init; } = "";
        public string CardName { get; init; } = "";
        public string? MessageUuid { get; init; }
        public bool Active { get; set; } = true;
        public StringBuilder Buffer { get; } = new();
        public int? MessageId { get; set; }
        public string? RenderJobId { get; set; }
        public DateTime StartedAtUtc { get; init; } = DateTime.UtcNow;
        public DateTime? FinishedAtUtc { get; set; }
        public string? Error { get; set; }

        public InflightTurnSnapshot ToSnapshot()
        {
            lock (Gate)
            {
                return new InflightTurnSnapshot
                {
                    ConversationId = ConversationId,
                    CardId = CardId,
                    CardName = CardName,
                    MessageUuid = MessageUuid,
                    Active = Active,
                    PartialReply = Buffer.ToString(),
                    MessageId = MessageId,
                    RenderJobId = RenderJobId,
                    StartedAtUtc = StartedAtUtc,
                    FinishedAtUtc = FinishedAtUtc,
                    Error = Error
                };
            }
        }
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public void StartTurn(string conversationId, string cardId, string cardName, string? messageUuid = null)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) return;
        PruneStale();
        _entries[conversationId] = new Entry
        {
            ConversationId = conversationId,
            CardId = cardId,
            CardName = cardName,
            MessageUuid = messageUuid,
            Active = true,
            StartedAtUtc = DateTime.UtcNow
        };
    }

    public void AppendToken(string conversationId, string token)
    {
        if (string.IsNullOrEmpty(token)) return;
        if (_entries.TryGetValue(conversationId, out var entry))
        {
            lock (entry.Gate)
            {
                if (entry.Active) entry.Buffer.Append(token);
            }
        }
    }

    public void CompleteTurn(string conversationId, int? messageId, string? renderJobId, string? finalReply = null)
    {
        if (_entries.TryGetValue(conversationId, out var entry))
        {
            lock (entry.Gate)
            {
                if (!string.IsNullOrEmpty(finalReply))
                {
                    entry.Buffer.Clear();
                    entry.Buffer.Append(finalReply);
                }
                entry.MessageId = messageId;
                entry.RenderJobId = renderJobId;
                entry.Active = false;
                entry.FinishedAtUtc = DateTime.UtcNow;
            }
        }
    }

    public void FailTurn(string conversationId, string error)
    {
        if (_entries.TryGetValue(conversationId, out var entry))
        {
            lock (entry.Gate)
            {
                entry.Error = error;
                entry.Active = false;
                entry.FinishedAtUtc = DateTime.UtcNow;
            }
        }
    }

    public InflightTurnSnapshot? GetSnapshot(string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId)) return null;
        if (!_entries.TryGetValue(conversationId, out var entry)) return null;
        var snap = entry.ToSnapshot();
        // Expire completed snapshots after 3 minutes so UI stays crisp
        if (!snap.Active && snap.FinishedAtUtc.HasValue && (DateTime.UtcNow - snap.FinishedAtUtc.Value) > TimeSpan.FromMinutes(3))
        {
            _entries.TryRemove(conversationId, out _);
            return null;
        }
        return snap;
    }

    private void PruneStale()
    {
        var cutoff = DateTime.UtcNow.AddMinutes(-10);
        foreach (var kv in _entries)
        {
            var snap = kv.Value.ToSnapshot();
            if (!snap.Active && snap.FinishedAtUtc.HasValue && snap.FinishedAtUtc.Value < cutoff)
            {
                _entries.TryRemove(kv.Key, out _);
            }
        }
    }
}
