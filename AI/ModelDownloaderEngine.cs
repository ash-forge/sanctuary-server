using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public sealed record SovereignCatalogEntry(
    string Id,
    string Name,
    string Repo,
    string Author,
    string FileName,
    string Category,
    long SizeBytes,
    string DownloadUrl,
    string RepoUrl,
    string Description,
    string? Badge,
    bool Recommended,
    bool Installed,
    string? LocalPath);

public sealed class ModelDownloadJob
{
    public string Id { get; init; } = "";
    public string FileName { get; init; } = "";
    public string Category { get; init; } = "llm";
    public string Url { get; init; } = "";
    public string DestPath { get; init; } = "";
    public string Status { get; set; } = "starting"; // starting, downloading, completed, failed, cancelled
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public double Percent => TotalBytes > 0 ? Math.Round(BytesDownloaded * 100.0 / TotalBytes, 1) : 0;
    public double SpeedBytesPerSec { get; set; }
    public string? Error { get; set; }
    public DateTime StartedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
}

public static class ModelDownloaderEngine
{
    private static readonly HttpClient _httpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        Timeout = TimeSpan.FromHours(4)
    };

    private static readonly HttpClient _metaHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private static readonly Regex SafeNameRegex = new(@"[^a-zA-Z0-9._\-]", RegexOptions.Compiled);
    private static readonly Regex MultiPartShardRegex = new(@"-(?<part>\d{5})-of-\d{5}\.gguf$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, ModelDownloadJob> _jobs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> _jobTokens = new(StringComparer.OrdinalIgnoreCase);

    private static readonly SemaphoreSlim _catalogGate = new(1, 1);
    private static List<SovereignCatalogEntry>? _cachedLiveCatalog;
    private static DateTime _cachedLiveCatalogUtc = DateTime.MinValue;

    static ModelDownloaderEngine()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectSanctuary/2.3 (https://ash-forge.com)");
        _metaHttp.DefaultRequestHeaders.UserAgent.ParseAdd("ProjectSanctuary/2.3 (https://ash-forge.com)");
    }

    public static string NormalizeCategory(string? category)
    {
        var c = (category ?? "").Trim().ToLowerInvariant();
        return c switch
        {
            "diffusion" or "sd" or "image" or "checkpoint" => "diffusion",
            "lora" or "loras" or "adapter" => "lora",
            _ => "llm"
        };
    }

    public static string GetPrimaryDirectoryForCategory(string category)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return NormalizeCategory(category) switch
        {
            "diffusion" => Path.GetFullPath(Path.Combine(userProfile, "HavenSuite", "models", "diffusion")),
            "lora" => Path.GetFullPath(LoraRegistry.GetPrimaryLoraDirectory()),
            _ => Path.GetFullPath(Path.Combine(userProfile, "HavenSuite", "models", "llm"))
        };
    }

    public static IEnumerable<string> GetSearchDirectoriesForCategory(string category)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return NormalizeCategory(category) switch
        {
            "diffusion" => new[]
            {
                Path.Combine(userProfile, "HavenSuite", "models", "diffusion"),
                Path.Combine(userProfile, "stable-diffusion-cpp", "models"),
                Path.GetFullPath(Path.Combine(".", "models", "diffusion"))
            },
            "lora" => new[]
            {
                LoraRegistry.GetPrimaryLoraDirectory(),
                Path.Combine(userProfile, "HavenSuite", "models", "loras"),
                Path.Combine(userProfile, "stable-diffusion-cpp", "models", "loras")
            },
            _ => LocalInferenceEngine.GetModelSearchDirectories()
        };
    }

    public static string? FindInstalledFile(string category, string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var baseName = Path.GetFileName(fileName);
        foreach (var dir in GetSearchDirectoriesForCategory(category))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                var direct = Path.Combine(dir, baseName);
                if (File.Exists(direct)) return Path.GetFullPath(direct);
            }
            catch { }
        }
        return null;
    }

    public static List<ModelDownloadJob> ListDownloadJobs() =>
        _jobs.Values
            .OrderByDescending(j => j.StartedAtUtc)
            .Take(25)
            .ToList();

    public static bool CancelDownloadJob(string jobId)
    {
        if (string.IsNullOrWhiteSpace(jobId)) return false;
        if (_jobTokens.TryGetValue(jobId.Trim(), out var cts))
        {
            try { cts.Cancel(); } catch { }
            if (_jobs.TryGetValue(jobId.Trim(), out var job) && job.Status is "starting" or "downloading")
            {
                job.Status = "cancelled";
                job.CompletedAtUtc = DateTime.UtcNow;
            }
            return true;
        }
        return false;
    }

    public static async Task<(bool Ok, ModelDownloadJob? Job, string? Error)> StartBackgroundDownloadAsync(
        string url,
        string category,
        string? customFileName = null)
    {
        if (string.IsNullOrWhiteSpace(url))
            return (false, null, "Download URL is required.");

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, "Only HTTPS download URLs are permitted.");
        }

        var (hostAllowed, hostReason) = await ValidatePublicHostAsync(uri.Host);
        if (!hostAllowed)
            return (false, null, hostReason);

        var normCat = NormalizeCategory(category);
        var targetDir = GetPrimaryDirectoryForCategory(normCat);
        Directory.CreateDirectory(targetDir);

        var rawName = !string.IsNullOrWhiteSpace(customFileName)
            ? Path.GetFileName(customFileName.Trim())
            : Path.GetFileName(Uri.UnescapeDataString(uri.LocalPath));

        var fileName = SafeNameRegex.Replace(rawName ?? "", "_").Trim('.', '_');
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length < 3 || fileName.Contains(".."))
            fileName = $"model_{Guid.NewGuid().ToString("N")[..8]}";

        if (!fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) &&
            !fileName.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase))
        {
            fileName += normCat == "lora" ? ".safetensors" : ".gguf";
        }

        var destPath = Path.GetFullPath(Path.Combine(targetDir, fileName));
        var dirPrefix = targetDir.EndsWith(Path.DirectorySeparatorChar) ? targetDir : targetDir + Path.DirectorySeparatorChar;
        if (!destPath.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
            return (false, null, "Invalid target filename.");

        var activeDup = _jobs.Values.FirstOrDefault(j =>
            string.Equals(j.DestPath, destPath, StringComparison.OrdinalIgnoreCase) &&
            j.Status is "starting" or "downloading");
        if (activeDup != null)
            return (true, activeDup, null);

        var job = new ModelDownloadJob
        {
            Id = $"dl_{Guid.NewGuid().ToString("N")[..10]}",
            FileName = fileName,
            Category = normCat,
            Url = uri.ToString(),
            DestPath = destPath,
            Status = "starting",
            StartedAtUtc = DateTime.UtcNow
        };

        var cts = new CancellationTokenSource();
        _jobs[job.Id] = job;
        _jobTokens[job.Id] = cts;

        _ = Task.Run(async () =>
        {
            var tempPath = destPath + ".part";
            try
            {
                using var resp = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();

                job.TotalBytes = resp.Content.Headers.ContentLength ?? 0;
                job.Status = "downloading";

                var started = DateTime.UtcNow;
                var buffer = new byte[131072];
                await using (var remoteStream = await resp.Content.ReadAsStreamAsync(cts.Token))
                await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
                {
                    int read;
                    while ((read = await remoteStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cts.Token)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                        job.BytesDownloaded += read;
                        var elapsedSec = Math.Max(0.2, (DateTime.UtcNow - started).TotalSeconds);
                        job.SpeedBytesPerSec = Math.Round(job.BytesDownloaded / elapsedSec, 1);
                    }
                }

                if (job.TotalBytes <= 0)
                    job.TotalBytes = job.BytesDownloaded;

                File.Move(tempPath, destPath, overwrite: true);
                job.Status = "completed";
                job.CompletedAtUtc = DateTime.UtcNow;
            }
            catch (OperationCanceledException)
            {
                job.Status = "cancelled";
                job.Error = "Download cancelled by user.";
                job.CompletedAtUtc = DateTime.UtcNow;
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
            catch (Exception ex)
            {
                job.Status = "failed";
                job.Error = ex.Message;
                job.CompletedAtUtc = DateTime.UtcNow;
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
            finally
            {
                _jobTokens.TryRemove(job.Id, out _);
                cts.Dispose();
            }
        });

        return (true, job, null);
    }

    public static async Task<(List<SovereignCatalogEntry> Models, bool SyncedLive)> GetSovereignCatalogAsync(
        bool includeLiveSync = false,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var curated = BuildCuratedCatalog();
        var merged = new List<SovereignCatalogEntry>(curated);
        var syncedLive = false;

        if (includeLiveSync)
        {
            var liveItems = await FetchLiveHuggingFaceCatalogAsync(forceRefresh, ct);
            if (liveItems.Count > 0)
            {
                syncedLive = true;
                var seenKeys = new HashSet<string>(
                    merged.Select(m => $"{m.Repo}/{m.FileName}"),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var item in liveItems)
                {
                    if (seenKeys.Add($"{item.Repo}/{item.FileName}"))
                        merged.Add(item);
                }
            }
        }

        // Refresh real-time Installed status for every entry
        var resolved = merged.Select(m =>
        {
            var local = FindInstalledFile(m.Category, m.FileName);
            return m with { Installed = local != null, LocalPath = local };
        }).ToList();

        return (resolved, syncedLive);
    }

    private static List<SovereignCatalogEntry> BuildCuratedCatalog()
    {
        static SovereignCatalogEntry Make(
            string repo, string file, string category, long sizeBytes,
            string displayName, string desc, string? badge = null, bool recommended = false)
        {
            var author = repo.Split('/')[0];
            return new SovereignCatalogEntry(
                Id: $"{repo}:{file}",
                Name: displayName,
                Repo: repo,
                Author: author,
                FileName: file,
                Category: category,
                SizeBytes: sizeBytes,
                DownloadUrl: $"https://huggingface.co/{repo}/resolve/main/{file}",
                RepoUrl: $"https://huggingface.co/{repo}",
                Description: desc,
                Badge: badge,
                Recommended: recommended,
                Installed: false,
                LocalPath: null);
        }

        return new List<SovereignCatalogEntry>
        {
            // Official Haven AI Companion & Grey Liquid LLMs
            Make("haven-ai-companion/haven-chat-v5.0", "haven-chat-v5.0.gguf", "llm", 5_302_250_000L,
                "Haven Chat v5.0 (Companion Flagship)",
                "Official Sanctuary & Haven companion roleplay LLM tuned for expressive long-context conversation on haven-cpp.",
                "Recommended LLM", recommended: true),
            Make("ssfdre38/gemma4.5-turbo-gguf", "gemma4.5-e4b-haven-turbo-iq4xs.gguf", "llm", 5_057_900_000L,
                "Gemma 4.5 E4B Haven Turbo (IQ4_XS)",
                "Fast, sharp IQ4_XS quantized Gemma 4.5 E4B tuned for consumer CPUs & GPUs (8 GB+ RAM).",
                "Fast Turbo", recommended: true),
            Make("ssfdre38/gemma4.5-turbo-gguf", "gemma4.5-e2b-haven-turbo-iq4xs.gguf", "llm", 3_298_300_000L,
                "Gemma 4.5 E2B Haven Turbo (Ultra-Light)",
                "Compact 3.1 GB companion LLM built for laptops and low-RAM systems.",
                "Low RAM (6 GB+)"),
            Make("haven-ai-companion/gemma4-e4b-merged-iq4xs-turbo", "gemma4-e4b-merged-iq4xs-turbo.gguf", "llm", 5_091_500_000L,
                "Gemma 4 E4B Merged IQ4_XS Turbo",
                "Community-proven merged Gemma 4 E4B Haven companion weights.",
                "haven-ai-companion"),
            Make("ssfdre38/ava", "ava-4.5-26b-haven-turbo-iq4xs.gguf", "llm", 14_063_800_000L,
                "Ava 4.5 26B-A4B Sparse MoE (IQ4_XS)",
                "Flagship 26B Sparse MoE sovereign companion model (16–24 GB+ RAM).",
                "26B MoE Flagship"),

            // Official Haven Diffusion Checkpoints
            Make("haven-ai-companion/dreamshaper8-lcm-gguf", "DreamShaper8_LCM_q8_0.gguf", "diffusion", 1_802_200_000L,
                "DreamShaper 8 LCM (Q8_0 GGUF)",
                "Official 6-step fast portrait & scene model for haven-diff-server — runs smoothly on CPU AVX2 or GPU.",
                "Recommended Diffusion", recommended: true),
            Make("haven-ai-companion/dreamshaper8-lcm-gguf", "DreamShaper8_LCM_q4_0.gguf", "diffusion", 1_625_400_000L,
                "DreamShaper 8 LCM (Q4_0 Compact)",
                "Lighter Q4_0 quantized DreamShaper 8 LCM checkpoint for lower-RAM machines.",
                "Compact Diffusion"),
            Make("haven-ai-companion/haven-sd-dreamshaper-lcm", "DreamShaper8_LCM.safetensors", "diffusion", 2_133_850_000L,
                "DreamShaper 8 LCM (FP16 SafeTensors)",
                "Unquantized FP16 SafeTensors DreamShaper 8 LCM checkpoint.",
                "FP16 SafeTensors"),

            // Official Haven Companion LoRAs
            Make("haven-ai-companion/haven-lora-models", "detail_slider_v1.safetensors", "lora", 37_850_000L,
                "Portrait Detail Slider v1 (SD 1.5)",
                "Lightweight 36 MB detail & lighting enhancer LoRA used across Sanctuary companion portraits.",
                "Recommended LoRA", recommended: true),
            Make("haven-ai-companion/haven-lora-models", "ghibli_style_v1.safetensors", "lora", 37_850_000L,
                "Ghibli Painterly Style v1 (SD 1.5)",
                "Warm illustrated painterly anime aesthetic LoRA for cozy fantasy scenes.",
                "Style LoRA"),
            Make("haven-ai-companion/haven-lora-models", "civitai_fantasy_paseer.safetensors", "lora", 37_850_000L,
                "Fantasy Paseer Style (SD 1.5)",
                "Rich fantasy costume & atmospheric lighting LoRA for SD 1.5 checkpoints.",
                "Fantasy LoRA"),
            Make("haven-ai-companion/haven-lora-models", "add-detail-xl.safetensors", "lora", 228_480_000L,
                "Add Detail XL (SDXL / Pony)",
                "High-resolution micro-detail LoRA for SDXL and Pony checkpoints.",
                "SDXL LoRA")
        };
    }

    private static async Task<List<SovereignCatalogEntry>> FetchLiveHuggingFaceCatalogAsync(bool forceRefresh, CancellationToken ct)
    {
        if (!forceRefresh && _cachedLiveCatalog != null && (DateTime.UtcNow - _cachedLiveCatalogUtc) < TimeSpan.FromMinutes(15))
            return _cachedLiveCatalog;

        await _catalogGate.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _cachedLiveCatalog != null && (DateTime.UtcNow - _cachedLiveCatalogUtc) < TimeSpan.FromMinutes(15))
                return _cachedLiveCatalog;

            var results = new List<SovereignCatalogEntry>();
            var authors = new[] { "haven-ai-companion", "ssfdre38" };

            foreach (var author in authors)
            {
                try
                {
                    using var listResp = await _metaHttp.GetAsync($"https://huggingface.co/api/models?author={author}&limit=40", ct);
                    if (!listResp.IsSuccessStatusCode) continue;
                    using var listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync(ct));
                    if (listDoc.RootElement.ValueKind != JsonValueKind.Array) continue;

                    var repoIds = listDoc.RootElement.EnumerateArray()
                        .Select(el => el.TryGetProperty("id", out var idEl) ? idEl.GetString() : null)
                        .Where(id => !string.IsNullOrWhiteSpace(id))
                        .Cast<string>()
                        .ToList();

                    var repoTasks = repoIds.Select(repoId => FetchRepoFilesAsync(repoId, author, ct)).ToArray();
                    var repoBatches = await Task.WhenAll(repoTasks);
                    foreach (var batch in repoBatches)
                        results.AddRange(batch);
                }
                catch { }
            }

            if (results.Count > 0)
            {
                _cachedLiveCatalog = results;
                _cachedLiveCatalogUtc = DateTime.UtcNow;
            }
            return _cachedLiveCatalog ?? results;
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    private static async Task<List<SovereignCatalogEntry>> FetchRepoFilesAsync(string repoId, string author, CancellationToken ct)
    {
        var items = new List<SovereignCatalogEntry>();
        try
        {
            using var resp = await _metaHttp.GetAsync($"https://huggingface.co/api/models/{repoId}?blobs=true", ct);
            if (!resp.IsSuccessStatusCode) return items;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("siblings", out var sibs) || sibs.ValueKind != JsonValueKind.Array)
                return items;

            var repoLow = repoId.ToLowerInvariant();
            foreach (var s in sibs.EnumerateArray())
            {
                var rfile = s.TryGetProperty("rfilename", out var rf) ? rf.GetString() : null;
                if (string.IsNullOrWhiteSpace(rfile)) continue;

                var low = rfile.ToLowerInvariant();
                if (!low.EndsWith(".gguf") && !low.EndsWith(".safetensors")) continue;

                var fileName = Path.GetFileName(rfile);
                var fnameLow = fileName.ToLowerInvariant();
                if (fnameLow.StartsWith("mmproj-") || fnameLow.StartsWith("taesd") || fnameLow == "adapter_model.safetensors")
                    continue;
                var shardMatch = MultiPartShardRegex.Match(fileName);
                if (shardMatch.Success && int.TryParse(shardMatch.Groups["part"].Value, out var part) && part > 1)
                    continue;

                long size = 0;
                if (s.TryGetProperty("size", out var szEl) && szEl.TryGetInt64(out var sz1))
                    size = sz1;
                else if (s.TryGetProperty("lfs", out var lfsEl) && lfsEl.ValueKind == JsonValueKind.Object &&
                         lfsEl.TryGetProperty("size", out var lfsSz) && lfsSz.TryGetInt64(out var sz2))
                    size = sz2;

                string category;
                if (repoLow.Contains("lora"))
                    category = "lora";
                else if (repoLow.Contains("dreamshaper") || repoLow.Contains("-sd-") || repoLow.Contains("diffusion") || repoLow.Contains("flux"))
                    category = "diffusion";
                else if (low.EndsWith(".gguf"))
                    category = "llm";
                else
                    continue; // Skip raw HF sharded safetensors weights from non-diffusion/lora repos

                var prettyName = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ');
                var badge = author == "haven-ai-companion" ? "haven-ai-companion" : "ssfdre38";
                var desc = category switch
                {
                    "diffusion" => $"Diffusion checkpoint synced live from huggingface.co/{repoId}.",
                    "lora" => $"LoRA adapter synced live from huggingface.co/{repoId}.",
                    _ => $"GGUF companion language model synced live from huggingface.co/{repoId}."
                };

                items.Add(new SovereignCatalogEntry(
                    Id: $"{repoId}:{rfile}",
                    Name: prettyName,
                    Repo: repoId,
                    Author: author,
                    FileName: fileName,
                    Category: category,
                    SizeBytes: size,
                    DownloadUrl: $"https://huggingface.co/{repoId}/resolve/main/{rfile}",
                    RepoUrl: $"https://huggingface.co/{repoId}",
                    Description: desc,
                    Badge: badge,
                    Recommended: false,
                    Installed: false,
                    LocalPath: null));
            }
        }
        catch { }
        return items;
    }

    public static async Task<(bool success, string? savedPath, string? error)> DownloadLoraAsync(string url, string? customName = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                return (false, null, "URL is required.");

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, "Only HTTPS download URLs are permitted.");
            }

            var (hostAllowed, hostReason) = await ValidatePublicHostAsync(uri.Host);
            if (!hostAllowed)
                return (false, null, hostReason);

            var loraDir = Path.GetFullPath(LoraRegistry.GetPrimaryLoraDirectory());
            Directory.CreateDirectory(loraDir);

            var rawName = !string.IsNullOrWhiteSpace(customName)
                ? Path.GetFileName(customName.Trim())
                : Path.GetFileName(uri.LocalPath);

            var fileName = SafeNameRegex.Replace(rawName ?? "", "_").Trim('.', '_');
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length < 3 || fileName.Contains(".."))
                fileName = $"lora_{Guid.NewGuid().ToString("N")[..8]}";

            if (!fileName.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase) &&
                !fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".safetensors";
            }

            var destPath = Path.GetFullPath(Path.Combine(loraDir, fileName));
            var dirPrefix = loraDir.EndsWith(Path.DirectorySeparatorChar) ? loraDir : loraDir + Path.DirectorySeparatorChar;
            if (!destPath.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
                return (false, null, "Invalid target filename.");

            using var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var tempPath = destPath + ".part";
            await using (var stream = await response.Content.ReadAsStreamAsync())
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                await stream.CopyToAsync(fileStream);
            }

            File.Move(tempPath, destPath, overwrite: true);
            return (true, destPath, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public static async Task<(bool Allowed, string Reason)> ValidatePublicHostAsync(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return (false, "Missing host.");

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Blocked private/local host for download security.");
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host);
            if (addresses.Length == 0)
                return (false, "Host did not resolve.");

            foreach (var ip in addresses)
            {
                if (IsPrivateOrLoopback(ip))
                    return (false, $"Blocked non-public IP address ({ip}) for download security.");
            }
            return (true, "OK");
        }
        catch
        {
            return (false, "Unable to resolve download host.");
        }
    }

    public static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10) return true;
            if (b[0] == 127) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
            if (b[0] == 0) return true;
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return true;
        }

        return false;
    }
}
