using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private readonly LocalInferenceEngine _ai;

    public ModelRegistryController(LocalInferenceEngine ai)
    {
        _ai = ai;
    }

    [HttpGet]
    public IActionResult ListModels()
    {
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
                    var isActive = !string.IsNullOrWhiteSpace(_ai.ActiveModelPath) &&
                        string.Equals(Path.GetFullPath(_ai.ActiveModelPath), full, StringComparison.OrdinalIgnoreCase);
                    models.Add(new ModelItem(fi.Name, full, fi.Length, isActive, source));
                }
            }
            catch { }
        }

        return Ok(new { ok = true, count = models.Count, activeEngine = _ai.ActiveEngineName, models });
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
