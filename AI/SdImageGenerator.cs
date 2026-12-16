using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace SanctuaryServer.AI;

public sealed record DiffusionDiagnostics(
    bool Available,
    string Engine,
    string Endpoint,
    bool Installed = false,
    bool Managed = false,
    string? BinaryPath = null);

public class SdImageGenerator
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(600) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly IWebHostEnvironment _env;
    private readonly SdSidecarManager _sidecar;

    public string Host { get; }
    public int SdPort { get; }
    public string HavenDiffusionUrl { get; }

    public SdImageGenerator(IWebHostEnvironment env, IConfiguration config, SdSidecarManager sidecar)
    {
        _env = env;
        _sidecar = sidecar;
        Host = config.GetValue<string>("Sanctuary:SdServerHost")
            ?? config.GetValue<string>("Sanctuary:ServerHost")
            ?? "127.0.0.1";
        SdPort = config.GetValue<int>("Sanctuary:SdServerPort", 7860);
        var diffPort = config.GetValue<int>("Sanctuary:HavenDiffusionPort", 1235);
        HavenDiffusionUrl = (config.GetValue<string>("Sanctuary:HavenDiffusionUrl") ?? $"http://127.0.0.1:{diffPort}").TrimEnd('/');
    }

    public async Task<bool> IsSdAvailableAsync()
    {
        var diag = await GetDiagnosticsAsync();
        return diag.Available;
    }

    public async Task<DiffusionDiagnostics> GetDiagnosticsAsync()
    {
        var binPath = _sidecar.FindHavenDiffusionBinary();
        var installed = !string.IsNullOrEmpty(binPath);
        var managed = _sidecar.IsManagedProcessRunning;

        if (await _sidecar.IsHavenDiffusionHealthyAsync())
            return new DiffusionDiagnostics(true, "haven-diff-server", HavenDiffusionUrl, installed, managed, binPath);

        var hosts = new[] { Host, "127.0.0.1" }.Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1500);
                using var resp = await _probeHttp.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode)
                    return new DiffusionDiagnostics(true, "sd-server", $"http://{h}:{SdPort}", installed, managed, binPath);
            }
            catch { }
        }
        return new DiffusionDiagnostics(false, "offline_standby", HavenDiffusionUrl, installed, managed, binPath);
    }

    public async Task<(string? url, string? error)> GenerateImageAsync(
        string prompt,
        string negativePrompt = "",
        int width = 512,
        int height = 768,
        string? explicitLoraFile = null,
        float explicitLoraWeight = 0.8f)
    {
        var isRevealing = ClothingStateEngine.IsRevealingOrUndressedState(prompt) || !string.IsNullOrWhiteSpace(negativePrompt);
        var positiveEnhancers = isRevealing
            ? "raw photo, natural lighting, realistic skin texture, soft shadows, sharp focus, masterpiece"
            : "raw photo, 8k uhd, dslr, high quality, film grain, candid selfie, natural lighting, realistic skin texture, sharp focus, masterpiece";
        var defaultNegatives = "(deformed, distorted, disfigured:1.3), poorly drawn, bad anatomy, wrong anatomy, extra limb, missing limb, floating limbs, (mutated hands and fingers:1.4), disconnected limbs, mutation, mutated, ugly, blurry, watermark, signature, text, cartoon, 3d, cgi, render, illustration";
        var effectiveNeg = string.IsNullOrEmpty(negativePrompt) ? defaultNegatives : $"{negativePrompt}, {defaultNegatives}";

        // Priority 1: Bare-metal ISO C++20 haven-diff-server (:1235)
        if (await _sidecar.IsHavenDiffusionHealthyAsync())
        {
            var res = await GenerateViaHavenDiffusionAsync(prompt, positiveEnhancers, effectiveNeg, width, height, explicitLoraFile, explicitLoraWeight, hasStrongNegative: !string.IsNullOrWhiteSpace(negativePrompt));
            if (res.url != null) return res;
            Console.Error.WriteLine($"[sanctuary-sd] haven-diff-server attempt returned error: {res.error}");
        }

        // Priority 2: Legacy sd-server (:7860)
        return await GenerateViaLegacySdAsync(prompt, positiveEnhancers, effectiveNeg, width, height);
    }

    private async Task<(string? ModelName, string? ModelFamily, HashSet<string> ServerLoras)> ProbeHavenDiffusionStateAsync()
    {
        string? modelName = null;
        string? modelFamily = null;
        var serverLoras = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var cts = new CancellationTokenSource(1500);
            using var resp = await _probeHttp.GetAsync($"{HavenDiffusionUrl}/api/telemetry", cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("model_name", out var mn)) modelName = mn.GetString();
                if (doc.RootElement.TryGetProperty("model_family", out var mf)) modelFamily = mf.GetString();
            }
        }
        catch { }

        try
        {
            using var cts = new CancellationTokenSource(1500);
            using var resp = await _probeHttp.GetAsync($"{HavenDiffusionUrl}/api/loras", cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("loras", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        var fn = el.GetString();
                        if (!string.IsNullOrWhiteSpace(fn)) serverLoras.Add(fn);
                    }
                }
            }
        }
        catch { }

        return (modelName, modelFamily, serverLoras);
    }

    private static bool IsLoraCompatibleWithFamily(string fileName, string? modelFamily)
    {
        if (string.IsNullOrWhiteSpace(modelFamily)) return true;
        var lower = fileName.ToLowerInvariant();
        var fam = modelFamily.ToLowerInvariant();
        if (fam.Contains("sd1.5") || fam.Contains("sd15"))
            return !lower.Contains("xl") && !lower.Contains("pony") && !lower.Contains("flux");
        if (fam.Contains("sdxl"))
            return !lower.Contains("sd15") && !lower.Contains("sd1.5") && !lower.Contains("flux");
        if (fam.Contains("flux"))
            return lower.Contains("flux");
        return true;
    }

    private async Task<(string? url, string? error)> GenerateViaHavenDiffusionAsync(
        string prompt,
        string positiveEnhancers,
        string negativePrompt,
        int width,
        int height,
        string? explicitLoraFile = null,
        float explicitLoraWeight = 0.8f,
        bool hasStrongNegative = false)
    {
        var (loadedModel, modelFamily, serverLoras) = await ProbeHavenDiffusionStateAsync();

        var effectiveModel = !string.IsNullOrWhiteSpace(loadedModel) && !loadedModel.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? loadedModel
            : _sidecar.ActiveModelFileName;

        var isFastModel = !string.IsNullOrWhiteSpace(effectiveModel) &&
            (effectiveModel.Contains("lcm", StringComparison.OrdinalIgnoreCase) ||
             effectiveModel.Contains("lightning", StringComparison.OrdinalIgnoreCase) ||
             effectiveModel.Contains("turbo", StringComparison.OrdinalIgnoreCase) ||
             effectiveModel.Contains("sdxs", StringComparison.OrdinalIgnoreCase));

        var matchedLoras = new List<(string Name, string FileName, float Weight)>();
        var seenLoraFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Lock per-character bound LoRA first (if configured & compatible with active model family)
        if (!string.IsNullOrWhiteSpace(explicitLoraFile))
        {
            var safeLora = Path.GetFileName(explicitLoraFile.Trim());
            var clampedWeight = Math.Clamp(explicitLoraWeight <= 0f ? 0.8f : explicitLoraWeight, 0.1f, 1.5f);
            if ((serverLoras.Count == 0 || serverLoras.Contains(safeLora)) &&
                IsLoraCompatibleWithFamily(safeLora, modelFamily) &&
                seenLoraFiles.Add(safeLora))
            {
                matchedLoras.Add((Path.GetFileNameWithoutExtension(safeLora), safeLora, clampedWeight));
            }
        }

        foreach (var l in LoraRegistry.ResolveMatchingLoraDetails(prompt))
        {
            if ((serverLoras.Count == 0 || serverLoras.Contains(l.FileName)) &&
                IsLoraCompatibleWithFamily(l.FileName, modelFamily) &&
                seenLoraFiles.Add(l.FileName))
            {
                matchedLoras.Add(l);
            }
        }

        float? cfgOverride = (isFastModel && hasStrongNegative) ? 2.0f : null;
        var res = await PostHavenDiffusionAsync(prompt, positiveEnhancers, negativePrompt, width, height, isFastModel ? 6 : 12, effectiveModel, matchedLoras, cfgOverride);
        if (res.url != null || matchedLoras.Count == 0)
            return res;

        // If a LoRA failed to stack cleanly on the active checkpoint, retry once cleanly without LoRAs
        Console.Error.WriteLine($"[sanctuary-sd] Retrying haven-diff-server without LoRAs after error: {res.error}");
        return await PostHavenDiffusionAsync(prompt, positiveEnhancers, negativePrompt, width, height, isFastModel ? 6 : 12, effectiveModel, null, cfgOverride);
    }

    private async Task<(string? url, string? error)> PostHavenDiffusionAsync(
        string prompt,
        string positiveEnhancers,
        string negativePrompt,
        int width,
        int height,
        int steps,
        string? modelName,
        List<(string Name, string FileName, float Weight)>? loras,
        float? cfgScaleOverride = null)
    {
        try
        {
            var payload = new Dictionary<string, object>
            {
                ["prompt"] = $"{prompt}, {positiveEnhancers}",
                ["negative_prompt"] = negativePrompt,
                ["width"] = Math.Clamp(width, 256, 1536),
                ["height"] = Math.Clamp(height, 256, 1536),
                ["steps"] = steps,
                ["autocap"] = true
            };
            if (cfgScaleOverride.HasValue)
                payload["cfg_scale"] = cfgScaleOverride.Value;
            if (!string.IsNullOrWhiteSpace(modelName) && !modelName.Equals("none", StringComparison.OrdinalIgnoreCase))
                payload["model"] = modelName;
            if (loras is { Count: > 0 })
                payload["loras"] = loras.Select(l => new { name = l.FileName, strength = l.Weight }).ToArray();

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{HavenDiffusionUrl}/v1/images/generations", content);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync();
                return (null, $"haven-diff-server HTTP {(int)resp.StatusCode}: {err}");
            }

            var resStr = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(resStr);
            if (doc.RootElement.TryGetProperty("data", out var dataArr) &&
                dataArr.ValueKind == JsonValueKind.Array &&
                dataArr.GetArrayLength() > 0)
            {
                var item = dataArr[0];
                byte[]? imgBytes = null;

                if (item.TryGetProperty("b64_json", out var b64Prop) && !string.IsNullOrWhiteSpace(b64Prop.GetString()))
                {
                    imgBytes = Convert.FromBase64String(b64Prop.GetString()!);
                }
                else if (item.TryGetProperty("url", out var urlProp) && !string.IsNullOrWhiteSpace(urlProp.GetString()))
                {
                    var rel = urlProp.GetString()!;
                    var fetchUrl = rel.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? rel
                        : $"{HavenDiffusionUrl}{(rel.StartsWith('/') ? rel : "/" + rel)}";
                    imgBytes = await _http.GetByteArrayAsync(fetchUrl);
                }

                if (imgBytes != null && imgBytes.Length > 0)
                    return (await SaveUploadedImageAsync(imgBytes), null);
            }

            return (null, "haven-diff-server returned no image payload.");
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    private async Task<(string? url, string? error)> GenerateViaLegacySdAsync(
        string prompt,
        string positiveEnhancers,
        string negativePrompt,
        int width,
        int height)
    {
        var activeHost = await GetActiveLegacyHostAsync();
        var url = $"http://{activeHost}:{SdPort}/sdapi/v1/txt2img";
        var enrichedPrompt = LoraRegistry.AutoInjectLoras(prompt);

        var payload = new
        {
            prompt = $"{enrichedPrompt}, {positiveEnhancers}",
            negative_prompt = negativePrompt,
            steps = 6,
            width,
            height,
            cfg_scale = 2.0
        };

        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        try
        {
            using var resp = await _http.PostAsync(url, content);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync();
                return (null, $"sd-server returned HTTP {resp.StatusCode}: {errBody}");
            }

            var resStr = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(resStr);
            var images = doc.RootElement.GetProperty("images");
            if (images.GetArrayLength() > 0)
            {
                var base64Str = images[0].GetString();
                if (!string.IsNullOrEmpty(base64Str))
                {
                    var imgBytes = Convert.FromBase64String(base64Str);
                    return (await SaveUploadedImageAsync(imgBytes), null);
                }
            }
            return (null, "No image payload in response.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-sd] Failed to generate image: {ex.Message}");
            return (null, ex.Message);
        }
    }

    private async Task<string> GetActiveLegacyHostAsync()
    {
        var hosts = new[] { Host, "127.0.0.1" }.Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1500);
                using var resp = await _probeHttp.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode) return h;
            }
            catch { }
        }
        return Host;
    }

    private async Task<string> SaveUploadedImageAsync(byte[] imgBytes)
    {
        var fileName = $"sanctuary_gen_{Guid.NewGuid().ToString("N")[..8]}.png";
        var rootDir = !string.IsNullOrEmpty(_env.WebRootPath)
            ? _env.WebRootPath
            : Path.Combine(_env.ContentRootPath, "wwwroot");
        var uploadsDir1 = Path.Combine(rootDir, "uploads");
        var uploadsDir2 = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");

        Directory.CreateDirectory(uploadsDir1);
        Directory.CreateDirectory(uploadsDir2);

        var filePath1 = Path.Combine(uploadsDir1, fileName);
        var filePath2 = Path.Combine(uploadsDir2, fileName);

        await File.WriteAllBytesAsync(filePath1, imgBytes);
        if (!string.Equals(Path.GetFullPath(filePath1), Path.GetFullPath(filePath2), StringComparison.OrdinalIgnoreCase))
            await File.WriteAllBytesAsync(filePath2, imgBytes);

        return $"/uploads/{fileName}";
    }
}
