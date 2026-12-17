using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public sealed class SceneRenderJob
{
    public string JobId { get; init; } = "";
    public string CardId { get; init; } = "";
    public string ConversationId { get; init; } = "";
    public int MessageId { get; init; }
    public string Status { get; set; } = "rendering"; // rendering | completed | failed
    public string? ImageUrl { get; set; }
    public string? Error { get; set; }
    public string Prompt { get; init; } = "";
    public string? LockedLora { get; init; }
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}

/// <summary>
/// Non-blocking asynchronous scene/selfie render manager so chat text streams at full speed
/// while haven-diff-server renders character-consistent art with locked LoRA + visual anchor + scene context.
/// </summary>
public class AsyncSceneRenderer
{
    private readonly ConcurrentDictionary<string, SceneRenderJob> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Database _db;
    private readonly SdImageGenerator _sd;

    public AsyncSceneRenderer(Database db, SdImageGenerator sd)
    {
        _db = db;
        _sd = sd;
    }

    public SceneRenderJob? GetJob(string jobId) =>
        _jobs.TryGetValue(jobId, out var job) ? job : null;

    public string QueueSceneRender(
        string cardId,
        string cardName,
        string conversationId,
        int messageId,
        string prompt,
        string? loraModel,
        float loraWeight,
        string? caption = null,
        int width = 512,
        int height = 640,
        string negativePrompt = "",
        string? loraTriggers = null,
        string? secondaryLoraModel = null,
        float secondaryLoraWeight = 0.6f,
        bool allowAutoMatchLoras = true)
    {
        PruneOldJobs();

        var jobId = $"render_{Guid.NewGuid().ToString("N")[..12]}";
        var job = new SceneRenderJob
        {
            JobId = jobId,
            CardId = cardId,
            ConversationId = conversationId,
            MessageId = messageId,
            Status = "rendering",
            Prompt = prompt,
            LockedLora = string.IsNullOrWhiteSpace(loraModel) ? null : loraModel.Trim()
        };
        _jobs[jobId] = job;

        _ = Task.Run(async () =>
        {
            try
            {
                var (imageUrl, err) = await _sd.GenerateImageAsync(
                    prompt,
                    negativePrompt ?? "",
                    width,
                    height,
                    loraModel,
                    loraWeight,
                    loraTriggers,
                    secondaryLoraModel,
                    secondaryLoraWeight,
                    allowAutoMatchLoras);
                if (!string.IsNullOrWhiteSpace(imageUrl))
                {
                    // Attach to chat message FIRST, then persist gallery item so cross-device sync never races
                    await _db.AttachImageToMessage(messageId, imageUrl);
                    await _db.SaveGalleryItem(new GalleryItem
                    {
                        Id = Guid.NewGuid().ToString(),
                        CardId = cardId,
                        ImageUrl = imageUrl,
                        Prompt = prompt,
                        Caption = string.IsNullOrWhiteSpace(caption) ? $"Scene with {cardName} ✨" : caption,
                        IsFavorite = false
                    });
                    job.ImageUrl = imageUrl;
                    job.Status = "completed";
                    job.CompletedAtUtc = DateTime.UtcNow;
                }
                else
                {
                    job.Error = string.IsNullOrWhiteSpace(err) ? "Local diffusion engine did not return an image." : err;
                    job.Status = "failed";
                    job.CompletedAtUtc = DateTime.UtcNow;
                }
            }
            catch (Exception ex)
            {
                job.Error = ex.Message;
                job.Status = "failed";
                job.CompletedAtUtc = DateTime.UtcNow;
            }
        });

        return jobId;
    }

    private void PruneOldJobs()
    {
        if (_jobs.Count < 80) return;
        var cutoff = DateTime.UtcNow.AddMinutes(-30);
        foreach (var kv in _jobs.Where(k => k.Value.CreatedAtUtc < cutoff).ToList())
            _jobs.TryRemove(kv.Key, out _);
    }
}
