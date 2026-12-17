using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;

namespace SanctuaryServer.Controllers;

public record ModelItem(string Name, string Path, long SizeBytes, bool IsActive, string Source);
public record SelectModelRequest(string ModelPath);
public record DownloadModelRequest(string Url, string? Category = "llm", string? FileName = null);

[ApiController]
[Route("api/models")]
public class ModelRegistryController : ControllerBase
{
    private static readonly Regex MultiPartShardRegex = new(@"-(?<part>\d{5})-of-\d{5}\.gguf$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly LocalInferenceEngine _ai;

    public ModelRegistryController(LocalInferenceEngine ai)
    {
        _ai = ai;
    }

    private static bool IsNonStandaloneAuxGguf(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return true;
        if (fileName.StartsWith("mmproj-", StringComparison.OrdinalIgnoreCase))
            return true;

        var shardMatch = MultiPartShardRegex.Match(fileName);
        if (shardMatch.Success && int.TryParse(shardMatch.Groups["part"].Value, out var partNum) && partNum > 1)
            return true;

        return false;
    }

    private static bool MatchesActiveName(string fileName, string? activeModelName, string? activeModelStem)
    {
        if (string.IsNullOrWhiteSpace(activeModelName)) return false;
        var fileStem = Path.GetFileNameWithoutExtension(fileName);
        return string.Equals(fileName, activeModelName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileStem, activeModelName, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(activeModelStem) && string.Equals(fileStem, activeModelStem, StringComparison.OrdinalIgnoreCase));
    }

    [HttpGet]
    public async Task<IActionResult> ListModels(CancellationToken ct)
    {
        var diag = await _ai.GetDiagnosticsAsync(ct);
        var liveBackendModels = diag.Healthy ? await _ai.GetLiveBackendModelsAsync(ct) : new List<BackendModelEntry>();
        var activeModelName = diag.Healthy ? diag.ActiveModel?.Trim() : null;
        var activeModelStem = !string.IsNullOrWhiteSpace(activeModelName)
            ? Path.GetFileNameWithoutExtension(activeModelName)
            : null;
        var activeModelFullPath = string.IsNullOrWhiteSpace(activeModelName) && !string.IsNullOrWhiteSpace(_ai.ActiveModelPath)
            ? Path.GetFullPath(_ai.ActiveModelPath)
            : null;

        var models = new List<ModelItem>();
        var seenFullPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Scan Sanctuary / Ash Forge / HavenSuite local GGUF folders (gives exact local disk path)
        foreach (var dir in LocalInferenceEngine.GetModelSearchDirectories())
        {
            if (!Directory.Exists(dir)) continue;
            var source = dir.Contains("HavenSuite", StringComparison.OrdinalIgnoreCase)
                ? "Ash Forge / HavenSuite"
                : "Local GGUF";

            try
            {
                var files = Directory.GetFiles(dir, "*.gguf", SearchOption.AllDirectories);
                foreach (var f in files)
                {
                    var full = Path.GetFullPath(f);
                    if (!seenFullPaths.Add(full)) continue;
                    var fi = new FileInfo(full);
                    if (IsNonStandaloneAuxGguf(fi.Name)) continue;

                    var isActive =
                        (activeModelFullPath != null && string.Equals(activeModelFullPath, full, StringComparison.OrdinalIgnoreCase)) ||
                        MatchesActiveName(fi.Name, activeModelName, activeModelStem);

                    seenFileNames.Add(fi.Name);
                    models.Add(new ModelItem(fi.Name, full, fi.Length, isActive, source));
                }
            }
            catch { }
        }

        // 2. Merge any extra models registered directly inside live haven-cpp (custom folders / MLX)
        foreach (var bm in liveBackendModels)
        {
            if (IsNonStandaloneAuxGguf(bm.FileName)) continue;
            if (!seenFileNames.Add(bm.FileName)) continue;

            var isActive = bm.IsActive || MatchesActiveName(bm.FileName, activeModelName, activeModelStem);
            models.Add(new ModelItem(bm.FileName, bm.FileName, bm.SizeBytes, isActive, bm.Source));
        }

        models = models
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Ok(new
        {
            ok = true,
            count = models.Count,
            activeEngine = diag.Healthy ? diag.Engine : _ai.ActiveEngineName,
            hardwareBackend = diag.HardwareBackend,
            supportsHotSwap = diag.SupportsHotSwap,
            activeModel = diag.ActiveModel,
            models
        });
    }

    [HttpPost("select")]
    public async Task<IActionResult> SelectModel([FromBody] SelectModelRequest req, CancellationToken ct)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.ModelPath))
            return BadRequest(new { ok = false, error = "ModelPath is required." });

        var rawInput = req.ModelPath.Trim();
        string validatedTarget;

        if (Path.IsPathRooted(rawInput) || rawInput.Contains('\\') || rawInput.Contains('/'))
        {
            string fullPath;
            try { fullPath = Path.GetFullPath(rawInput); }
            catch { return BadRequest(new { ok = false, error = "Invalid model path." }); }

            var isInsideAllowed = LocalInferenceEngine.GetModelSearchDirectories()
                .Where(Directory.Exists)
                .Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
                .Any(prefix => fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

            if (!isInsideAllowed || !fullPath.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(fullPath))
                return BadRequest(new { ok = false, error = "Model path must be an existing .gguf inside a configured local models directory." });

            validatedTarget = fullPath;
        }
        else
        {
            // Safe filename/id reported directly by live haven-cpp
            if (rawInput.Contains("..") || rawInput.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return BadRequest(new { ok = false, error = "Invalid model identifier." });

            var live = await _ai.GetLiveBackendModelsAsync(ct);
            var matched = live.FirstOrDefault(m =>
                string.Equals(m.FileName, rawInput, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.Id, rawInput, StringComparison.OrdinalIgnoreCase));
            if (matched == null)
                return BadRequest(new { ok = false, error = $"Model '{rawInput}' was not found in local directories or live haven-cpp registry." });

            validatedTarget = matched.FileName;
        }

        var result = await _ai.SwitchModelAsync(validatedTarget, ct);
        var payload = new
        {
            ok = result.Ok,
            engine = result.Engine,
            activeModel = result.ActiveModel ?? Path.GetFileName(validatedTarget),
            hotSwapped = result.HotSwapped,
            message = result.Message,
            error = result.Ok ? null : result.Message
        };

        return result.Ok ? Ok(payload) : StatusCode(502, payload);
    }

    // ── Sovereign Model Hub (huggingface.co/haven-ai-companion & ssfdre38) ──

    [HttpGet("catalog")]
    public async Task<IActionResult> GetCatalog([FromQuery] bool live = true, [FromQuery] bool refresh = false, CancellationToken ct = default)
    {
        var (models, syncedLive) = await ModelDownloaderEngine.GetSovereignCatalogAsync(live, refresh, ct);
        return Ok(new
        {
            ok = true,
            syncedLive,
            count = models.Count,
            sources = new[]
            {
                "https://huggingface.co/haven-ai-companion/models",
                "https://huggingface.co/ssfdre38"
            },
            directories = new
            {
                llm = ModelDownloaderEngine.GetPrimaryDirectoryForCategory("llm"),
                diffusion = ModelDownloaderEngine.GetPrimaryDirectoryForCategory("diffusion"),
                lora = ModelDownloaderEngine.GetPrimaryDirectoryForCategory("lora")
            },
            models
        });
    }

    [HttpPost("download")]
    public async Task<IActionResult> StartDownload([FromBody] DownloadModelRequest req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.Url))
            return BadRequest(new { ok = false, error = "Download URL is required." });

        var (ok, job, err) = await ModelDownloaderEngine.StartBackgroundDownloadAsync(
            req.Url,
            req.Category ?? "llm",
            req.FileName);

        if (!ok || job == null)
            return BadRequest(new { ok = false, error = err ?? "Failed to start model download." });

        return Ok(new { ok = true, job });
    }

    [HttpGet("downloads")]
    public IActionResult ListDownloads()
    {
        var jobs = ModelDownloaderEngine.ListDownloadJobs();
        return Ok(new { ok = true, count = jobs.Count, jobs });
    }

    [HttpPost("downloads/{jobId}/cancel")]
    public IActionResult CancelDownload(string jobId)
    {
        var cancelled = ModelDownloaderEngine.CancelDownloadJob(jobId);
        return cancelled
            ? Ok(new { ok = true, message = "Download cancelled." })
            : NotFound(new { ok = false, error = "Active download job not found." });
    }
}
