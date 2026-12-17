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
        float explicitLoraWeight = 0.8f,
        string? explicitLoraTriggers = null,
        string? secondaryLoraFile = null,
        float secondaryLoraWeight = 0.6f,
        bool allowAutoMatchLoras = true)
    {
        var isRevealing = ClothingStateEngine.IsRevealingOrUndressedState(prompt) || !string.IsNullOrWhiteSpace(negativePrompt);
        var isIllustLora = LoraRegistry.IsIllustrationStyleLora(explicitLoraFile) || LoraRegistry.IsIllustrationStyleLora(secondaryLoraFile);
        var positiveEnhancers = isIllustLora
            ? "highly detailed, sharp focus, soft shadows, expressive lighting, masterpiece"
            : (isRevealing
                ? "raw photo, natural lighting, realistic skin texture, soft shadows, sharp focus, masterpiece"
                : "raw photo, 8k uhd, dslr, high quality, film grain, candid selfie, natural lighting, realistic skin texture, sharp focus, masterpiece");
        var defaultNegatives = isIllustLora
            ? "(deformed, distorted, disfigured:1.3), poorly drawn, bad anatomy, extra limb, missing limb, floating limbs, (mutated hands and fingers:1.4), disconnected limbs, ugly, blurry, watermark, signature, text, 3d, cgi"
            : "(deformed, distorted, disfigured:1.3), poorly drawn, bad anatomy, wrong anatomy, extra limb, missing limb, floating limbs, (mutated hands and fingers:1.4), disconnected limbs, mutation, mutated, ugly, blurry, watermark, signature, text, cartoon, 3d, cgi, render, illustration";
        var effectiveNeg = string.IsNullOrEmpty(negativePrompt) ? defaultNegatives : $"{negativePrompt}, {defaultNegatives}";

        // Priority 1: Bare-metal ISO C++20 haven-diff-server (:1235)
        if (await _sidecar.IsHavenDiffusionHealthyAsync())
        {
            var res = await GenerateViaHavenDiffusionAsync(
                prompt,
                positiveEnhancers,
                effectiveNeg,
                width,
                height,
                explicitLoraFile,
                explicitLoraWeight,
                hasStrongNegative: !string.IsNullOrWhiteSpace(negativePrompt),
                explicitLoraTriggers: explicitLoraTriggers,
                secondaryLoraFile: secondaryLoraFile,
                secondaryLoraWeight: secondaryLoraWeight,
                allowAutoMatchLoras: allowAutoMatchLoras);
            if (res.url != null) return res;
            Console.Error.WriteLine($"[sanctuary-sd] haven-diff-server attempt returned error: {res.error}");
        }

        // Priority 2: Legacy sd-server (:7860)
        return await GenerateViaLegacySdAsync(prompt, positiveEnhancers, effectiveNeg, width, height);
    }

    public async Task<(string? ModelName, string? ModelFamily, HashSet<string> ServerLoras)> ProbeHavenDiffusionStateAsync()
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
        var info = LoraRegistry.FindLoraByNameOrFile(fileName, modelFamily);
        return LoraRegistry.IsBaseModelCompatibleWithFamily(info?.BaseModel, fileName, modelFamily);
    }

    private static string FrontLoadLoraTriggers(string prompt, IEnumerable<string> triggerSnippets)
    {
        var missing = new List<string>();
        foreach (var raw in triggerSnippets)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            foreach (var tok in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (string.IsNullOrWhiteSpace(tok)) continue;
                if (!prompt.Contains(tok, StringComparison.OrdinalIgnoreCase) &&
                    !missing.Any(m => m.Equals(tok, StringComparison.OrdinalIgnoreCase)))
                {
                    missing.Add(tok);
                }
            }
        }
        if (missing.Count == 0) return prompt;

        var prefix = string.Join(", ", missing);
        // Place LoRA triggers right after leading "1girl, solo" so they sit in high-attention CLIP tokens #3-#15
        var m = System.Text.RegularExpressions.Regex.Match(prompt, @"^((?:1girl|2girls|1boy|solo)(?:\s*,\s*(?:1girl|2girls|1boy|solo))*\s*,\s*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            return m.Groups[1].Value + prefix + ", " + prompt[m.Length..];
        }
        return prefix + ", " + prompt;
    }

    private async Task<(string? url, string? error)> GenerateViaHavenDiffusionAsync(
        string prompt,
        string positiveEnhancers,
        string negativePrompt,
        int width,
        int height,
        string? explicitLoraFile = null,
        float explicitLoraWeight = 0.8f,
        bool hasStrongNegative = false,
        string? explicitLoraTriggers = null,
        string? secondaryLoraFile = null,
        float secondaryLoraWeight = 0.6f,
        bool allowAutoMatchLoras = true)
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

        void TryAddExplicitLora(string? loraSpec, float weight)
        {
            if (string.IsNullOrWhiteSpace(loraSpec)) return;
            var safeLora = Path.GetFileName(loraSpec.Trim());
            // Resolve stem -> full filename with .safetensors if user saved a stem name
            if (serverLoras.Count > 0 && !serverLoras.Contains(safeLora))
            {
                var matchedServerFile = serverLoras.FirstOrDefault(s =>
                    s.Equals(safeLora + ".safetensors", StringComparison.OrdinalIgnoreCase) ||
                    s.Equals(safeLora + ".gguf", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileNameWithoutExtension(s).Equals(safeLora, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(matchedServerFile))
                    safeLora = matchedServerFile;
            }
            var clampedWeight = Math.Clamp(weight <= 0f ? 0.8f : weight, 0.1f, 1.5f);
            if (!IsLoraCompatibleWithFamily(safeLora, modelFamily))
            {
                Console.Error.WriteLine($"[sanctuary-sd] Skipping incompatible LoRA '{safeLora}' for active {modelFamily} checkpoint '{effectiveModel}'.");
                return;
            }
            if ((serverLoras.Count == 0 || serverLoras.Contains(safeLora)) && seenLoraFiles.Add(safeLora))
            {
                matchedLoras.Add((Path.GetFileNameWithoutExtension(safeLora), safeLora, clampedWeight));
            }
            else
            {
                Console.Error.WriteLine($"[sanctuary-sd] Locked LoRA '{safeLora}' not found in haven-diff-server /api/loras.");
            }
        }

        // 1. Primary & secondary per-character locked LoRAs
        TryAddExplicitLora(explicitLoraFile, explicitLoraWeight);
        TryAddExplicitLora(secondaryLoraFile, secondaryLoraWeight);

        // 2. Optional prompt auto-match LoRAs (respects per-companion AutoMatchLoras toggle!)
        if (allowAutoMatchLoras)
        {
            foreach (var l in LoraRegistry.ResolveMatchingLoraDetails(prompt, activeModelFamily: modelFamily))
            {
                // Avoid stacking a second conflicting concept LoRA if user already locked a primary LoRA and only detail_slider matched
                if (matchedLoras.Count > 0 && l.Name.Contains("detail_slider", StringComparison.OrdinalIgnoreCase))
                    continue;
                if ((serverLoras.Count == 0 || serverLoras.Contains(l.FileName)) &&
                    IsLoraCompatibleWithFamily(l.FileName, modelFamily) &&
                    seenLoraFiles.Add(l.FileName))
                {
                    matchedLoras.Add(l);
                }
            }
        }

        // 3. Front-load LoRA trigger words (explicit user triggers + auto-discovered safetensors triggers like 'rebiv1')
        var triggerPool = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitLoraTriggers))
            triggerPool.Add(explicitLoraTriggers);
        foreach (var l in matchedLoras)
        {
            var autoTrig = LoraRegistry.GetTriggersForLora(l.FileName);
            if (!string.IsNullOrWhiteSpace(autoTrig))
                triggerPool.Add(autoTrig);
        }
        var effectivePrompt = triggerPool.Count > 0 ? FrontLoadLoraTriggers(prompt, triggerPool) : prompt;

        // Give LCM slightly more steps & CFG headroom when a concept/character LoRA or strong negative prompt is active
        var hasActiveLora = matchedLoras.Count > 0;
        var steps = isFastModel ? (hasActiveLora ? 8 : 6) : 14;
        float? cfgOverride = isFastModel && (hasStrongNegative || hasActiveLora) ? 2.0f : null;

        var res = await PostHavenDiffusionAsync(effectivePrompt, positiveEnhancers, negativePrompt, width, height, steps, effectiveModel, matchedLoras, cfgOverride);
        if (res.url != null || matchedLoras.Count == 0)
            return res;

        // If a multi-LoRA stack failed, isolate and keep the primary locked LoRA before ever falling back to zero LoRAs!
        if (matchedLoras.Count > 1)
        {
            var primaryOnly = new List<(string Name, string FileName, float Weight)> { matchedLoras[0] };
            Console.Error.WriteLine($"[sanctuary-sd] Multi-LoRA stack failed ({res.error}); retrying with primary LoRA '{matchedLoras[0].FileName}' only...");
            var singleRes = await PostHavenDiffusionAsync(effectivePrompt, positiveEnhancers, negativePrompt, width, height, steps, effectiveModel, primaryOnly, cfgOverride);
            if (singleRes.url != null) return singleRes;
        }

        // Final safety fallback if even the primary LoRA failed on the active checkpoint
        Console.Error.WriteLine($"[sanctuary-sd] Retrying haven-diff-server without LoRAs after error: {res.error}");
        return await PostHavenDiffusionAsync(effectivePrompt, positiveEnhancers, negativePrompt, width, height, isFastModel ? 6 : 12, effectiveModel, null, cfgOverride);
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
            if (loras is { Count: > 0 })
            {
                var applied = doc.RootElement.TryGetProperty("loras_applied", out var la) ? la.GetInt32() : 0;
                var deltas = doc.RootElement.TryGetProperty("lora_deltas", out var ld) ? ld.GetInt32() : 0;
                var names = string.Join(", ", loras.Select(x => $"{x.FileName}@{x.Weight:0.00}"));
                Console.WriteLine($"[sanctuary-sd] Rendered with {applied} LoRA(s) ({deltas} layer deltas): {names}");
            }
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
