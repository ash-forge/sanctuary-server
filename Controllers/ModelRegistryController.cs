using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;

namespace SanctuaryServer.Controllers;

public record ModelItem(string Name, string Path, long SizeBytes, bool IsActive, string Source);
public record SelectModelRequest(string ModelPath);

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
        if (fileName.StartsWith("mmproj-", StringComparison.OrdinalIgnoreCase))
            return true;

        var shardMatch = MultiPartShardRegex.Match(fileName);
        if (shardMatch.Success && int.TryParse(shardMatch.Groups["part"].Value, out var partNum) && partNum > 1)
            return true;

        return false;
    }

    [HttpGet]
    public async Task<IActionResult> ListModels()
    {
        var diag = await _ai.GetDiagnosticsAsync();
        var activeModelName = diag.Healthy ? diag.ActiveModel?.Trim() : null;
        var activeModelStem = !string.IsNullOrWhiteSpace(activeModelName)
            ? Path.GetFileNameWithoutExtension(activeModelName)
            : null;
        // Only fall back to configured ActiveModelPath if the live backend didn't report a model name
        var activeModelFullPath = string.IsNullOrWhiteSpace(activeModelName) && !string.IsNullOrWhiteSpace(_ai.ActiveModelPath)
            ? Path.GetFullPath(_ai.ActiveModelPath)
            : null;

        var models = new List<ModelItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                    if (!seen.Add(full)) continue;
                    var fi = new FileInfo(full);
                    if (IsNonStandaloneAuxGguf(fi.Name)) continue;

                    var fileStem = Path.GetFileNameWithoutExtension(fi.Name);
                    var isActive =
                        (activeModelFullPath != null && string.Equals(activeModelFullPath, full, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrWhiteSpace(activeModelName) &&
                            (string.Equals(fi.Name, activeModelName, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(fileStem, activeModelName, StringComparison.OrdinalIgnoreCase) ||
                             (!string.IsNullOrWhiteSpace(activeModelStem) && string.Equals(fileStem, activeModelStem, StringComparison.OrdinalIgnoreCase))));

                    models.Add(new ModelItem(fi.Name, full, fi.Length, isActive, source));
                }
            }
            catch { }
        }

        models = models
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Ok(new
        {
            ok = true,
            count = models.Count,
            activeEngine = diag.Healthy ? diag.Engine : _ai.ActiveEngineName,
            activeModel = diag.ActiveModel,
            models
        });
    }

    [HttpPost("select")]
    public async Task<IActionResult> SelectModel([FromBody] SelectModelRequest req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.ModelPath))
            return BadRequest(new { ok = false, error = "ModelPath is required." });

        string fullPath;
        try { fullPath = Path.GetFullPath(req.ModelPath); }
        catch { return BadRequest(new { ok = false, error = "Invalid model path." }); }

        var isInsideAllowed = LocalInferenceEngine.GetModelSearchDirectories()
            .Where(Directory.Exists)
            .Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .Any(prefix => fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        if (!isInsideAllowed || !fullPath.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(fullPath))
            return BadRequest(new { ok = false, error = "Model path must be an existing .gguf inside a configured local models directory." });

        var ok = await _ai.SwitchModelAsync(fullPath);
        return Ok(new
        {
            ok,
            activeModel = fullPath,
            message = ok ? "Model sidecar hot-swapped successfully!" : "Selected model saved; local runtime is starting up."
        });
    }
}
