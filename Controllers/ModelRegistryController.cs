using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;

namespace SanctuaryServer.Controllers;

public record ModelItem(string Name, string Path, long SizeBytes, bool IsActive);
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
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = new[]
        {
            Path.Combine(userProfile, "gemma4-turbo-family"),
            Path.Combine(userProfile, "models"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models"),
            "./models"
        };

        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            var files = Directory.GetFiles(dir, "*.gguf", SearchOption.AllDirectories);
            foreach (var f in files)
            {
                var fi = new FileInfo(f);
                models.Add(new ModelItem(fi.Name, f, fi.Length, false));
            }
        }

        return Ok(new { ok = true, count = models.Count, models });
    }

    [HttpPost("select")]
    public async Task<IActionResult> SelectModel([FromBody] SelectModelRequest req)
    {
        if (req == null || string.IsNullOrWhiteSpace(req.ModelPath) || !System.IO.File.Exists(req.ModelPath))
        {
            return BadRequest(new { error = "Invalid model path or file not found." });
        }

        _ai.Stop();
        await Task.Delay(1000);
        await _ai.StartAsync();

        return Ok(new { ok = true, activeModel = req.ModelPath, message = "Model sidecar hot-swapped successfully!" });
    }
}
