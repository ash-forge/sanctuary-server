using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace SanctuaryServer.AI;

public sealed record VoiceDiagnostics(bool OfflineOnly, string ActiveEngine, bool Available, string Endpoint);
public sealed record SovereignVoiceInfo(string Id, string Name, string Engine);

public class NeuralVoiceService
{
    private static readonly Regex SafeCustomVoiceIdRegex = new(@"^[a-zA-Z0-9][a-zA-Z0-9._\-]{0,63}$", RegexOptions.Compiled);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly string _uploadsDir;
    private readonly string _vocalForgeUrl;
    private readonly string? _vocalForgeApiKey;
    private readonly string _havenServerUrl;
    private readonly string? _havenApiKey;
    private readonly string _localTtsUrl;

    public NeuralVoiceService(IConfiguration config, IWebHostEnvironment env)
    {
        var rootDir = !string.IsNullOrEmpty(env.WebRootPath)
            ? env.WebRootPath
            : Path.Combine(env.ContentRootPath, "wwwroot");
        _uploadsDir = Path.Combine(rootDir, "uploads");
        Directory.CreateDirectory(_uploadsDir);

        _vocalForgeUrl = (config.GetValue<string>("Sanctuary:VocalForgeUrl") ?? "http://127.0.0.1:18940").TrimEnd('/');
        _vocalForgeApiKey = config.GetValue<string>("Sanctuary:VocalForgeApiKey");
        _havenServerUrl = (config.GetValue<string>("Sanctuary:HavenServerUrl") ?? "http://127.0.0.1:18799").TrimEnd('/');
        _havenApiKey = config.GetValue<string>("Sanctuary:HavenApiKey");
        _localTtsUrl = (config.GetValue<string>("Sanctuary:LocalTtsUrl") ?? "http://127.0.0.1:8880").TrimEnd('/');
    }

    /// <summary>
    /// Resolves a companion voice ID strictly onto 100% local sovereign voice IDs.
    /// Preserves custom forged Vocal Forge voice IDs verbatim (e.g. 'daniel', 'ash', custom blends),
    /// while mapping descriptive persona aliases cleanly to default neural voices.
    /// </summary>
    public string MapCompanionVoice(string? voiceId, string? cardId)
    {
        if (!string.IsNullOrWhiteSpace(voiceId))
        {
            var trimmed = voiceId.Trim();
            var v = trimmed.ToLowerInvariant();

            // Descriptive aliases -> studio neural defaults
            if (v is "playful" or "tomboy") return "af_bella";
            if (v is "gentle" or "soft") return "af_nicole";
            if (v is "calm" or "mature") return "af_sarah";
            if (v is "seductive" or "succubus" or "vampire" or "sweet" or "heart") return "af_heart";
            if (v is "british" or "noble") return "bf_emma";
            if (v is "male" or "deep") return "am_adam";

            // Preserve any explicit Kokoro or custom Vocal Forge voice ID verbatim (zero flattening!)
            if (SafeCustomVoiceIdRegex.IsMatch(trimmed))
                return trimmed;

            if (v.Contains("bella")) return "af_bella";
            if (v.Contains("nicole")) return "af_nicole";
            if (v.Contains("sarah")) return "af_sarah";
            if (v.Contains("sonia") || v.Contains("emma")) return "bf_emma";
            if (v.Contains("adam") || v.Contains("michael")) return "am_adam";
            return "af_heart";
        }

        if (!string.IsNullOrWhiteSpace(cardId))
        {
            var cid = cardId.ToLowerInvariant();
            if (cid.Contains("twins") || cid.Contains("elysia") || cid.Contains("chloe")) return "af_heart";
            if (cid.Contains("riley") || cid.Contains("tomboy")) return "af_bella";
            if (cid.Contains("lilith") || cid.Contains("valeria") || cid.Contains("morrigan")) return "bf_isabella";
            if (cid.Contains("elena") || cid.Contains("cynthia") || cid.Contains("astraea")) return "af_sarah";
            if (cid.Contains("selena") || cid.Contains("yuki")) return "af_nicole";
        }

        return "af_bella";
    }

    public async Task<VoiceDiagnostics> GetDiagnosticsAsync(CancellationToken ct = default)
    {
        if (await ProbeUrlAsync($"{_vocalForgeUrl}/api/health", _vocalForgeApiKey, ct))
            return new VoiceDiagnostics(true, "vocal-forge", true, _vocalForgeUrl);

        if (await ProbeUrlAsync($"{_havenServerUrl}/api/voice/status", _havenApiKey, ct))
            return new VoiceDiagnostics(true, "haven-voice", true, _havenServerUrl);

        if (await ProbeUrlAsync($"{_localTtsUrl}/health", null, ct) || await ProbeUrlAsync($"{_localTtsUrl}/v1/audio/voices", null, ct))
            return new VoiceDiagnostics(true, "local-openai-tts", true, _localTtsUrl);

        if (OperatingSystem.IsWindows())
            return new VoiceDiagnostics(true, "local-windows-sapi", true, "on-device");

        return new VoiceDiagnostics(true, "browser-offline-fallback", false, "none");
    }

    public async Task<List<SovereignVoiceInfo>> ListAvailableVoicesAsync(CancellationToken ct = default)
    {
        var voices = new List<SovereignVoiceInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Live custom & studio voices from Vocal Forge (:18940)
        await TryAppendVoicesFromEndpointAsync($"{_vocalForgeUrl}/v1/audio/voices", _vocalForgeApiKey, "vocal-forge", voices, seen, ct);

        // 2. Live voices from custom local OpenAI TTS (:8880)
        if (voices.Count == 0)
            await TryAppendVoicesFromEndpointAsync($"{_localTtsUrl}/v1/audio/voices", null, "local-openai-tts", voices, seen, ct);

        // 3. Built-in default studio roster so UI always has clean offline selections
        var defaults = new (string Id, string Name)[]
        {
            ("af_heart", "Heart (Warm Expressive)"),
            ("af_bella", "Bella (Playful / Bright)"),
            ("af_nicole", "Nicole (Soft / Intimate)"),
            ("af_sarah", "Sarah (Calm / Mature)"),
            ("af_sky", "Sky (Airy / Youthful)"),
            ("bf_emma", "Emma (British Noble)"),
            ("bf_isabella", "Isabella (British Sultry)"),
            ("am_adam", "Adam (Warm Male)"),
            ("am_michael", "Michael (Deep Male)"),
            ("bm_george", "George (British Male)")
        };

        foreach (var (id, name) in defaults)
        {
            if (seen.Add(id))
                voices.Add(new SovereignVoiceInfo(id, name, "studio-default"));
        }

        return voices;
    }

    public async Task<string?> SynthesizeSpeechAsync(string text, string? voiceId = null, string? cardId = null, CancellationToken ct = default)
    {
        var cleaned = CleanSpokenDialogue(text);
        if (string.IsNullOrWhiteSpace(cleaned)) return null;

        var selectedVoice = MapCompanionVoice(voiceId, cardId);

        // 1. Priority 1: Native Ash Forge Vocal Forge (:18940) — zero Python, supports custom forged voices + studio neural pack
        var vfUrl = await TryOpenAiTtsEndpointAsync(_vocalForgeUrl, _vocalForgeApiKey, "vocal-forge", cleaned, selectedVoice, ct);
        if (vfUrl != null) return vfUrl;

        // 2. Priority 2: Haven Server CS offline voice bridge (:18799)
        var havenUrl = await TryHavenVoiceTtsAsync(cleaned, selectedVoice, ct);
        if (havenUrl != null) return havenUrl;

        // 3. Priority 3: Local OpenAI-compatible HTTP TTS (:8880)
        var localHttpUrl = await TryOpenAiTtsEndpointAsync(_localTtsUrl, null, "kokoro", cleaned, selectedVoice, ct);
        if (localHttpUrl != null) return localHttpUrl;

        // 4. Priority 4: Local offline Windows SAPI fallback (100% on-device, zero Python)
        if (OperatingSystem.IsWindows())
            return await TryLocalWindowsSapiAsync(cleaned, ct);

        return null;
    }

    private static string CleanSpokenDialogue(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var cleaned = Regex.Replace(text, @"\[(?:SELFIE|REMEMBER):[^\]]*\]", " ", RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\*.*?\*", " ", RegexOptions.Singleline);
        cleaned = Regex.Replace(cleaned, @"\(.*?\)", " ", RegexOptions.Singleline);
        cleaned = cleaned.Replace("<pause>", " ").Replace("<br>", " ").Replace("\r", " ").Replace("\n", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        return cleaned.Length > 1200 ? cleaned[..1200] : cleaned;
    }

    private async Task<bool> ProbeUrlAsync(string url, string? bearerKey, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1000);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(bearerKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    private async Task TryAppendVoicesFromEndpointAsync(
        string url,
        string? bearerKey,
        string engineTag,
        List<SovereignVoiceInfo> output,
        HashSet<string> seen,
        CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1500);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(bearerKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            JsonElement arr;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                arr = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("voices", out var vProp) && vProp.ValueKind == JsonValueKind.Array)
                arr = vProp;
            else if (doc.RootElement.TryGetProperty("data", out var dProp) && dProp.ValueKind == JsonValueKind.Array)
                arr = dProp;
            else
                return;

            foreach (var item in arr.EnumerateArray())
            {
                string? id = null;
                string? name = null;
                if (item.ValueKind == JsonValueKind.String)
                {
                    id = item.GetString();
                    name = id;
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    if (item.TryGetProperty("id", out var idP) && idP.ValueKind == JsonValueKind.String) id = idP.GetString();
                    else if (item.TryGetProperty("name", out var nP) && nP.ValueKind == JsonValueKind.String) id = nP.GetString();
                    if (item.TryGetProperty("name", out var nmP) && nmP.ValueKind == JsonValueKind.String) name = nmP.GetString();
                }

                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                    output.Add(new SovereignVoiceInfo(id, string.IsNullOrWhiteSpace(name) ? id : name, engineTag));
            }
        }
        catch { }
    }

    private async Task<string?> TryOpenAiTtsEndpointAsync(
        string baseUrl,
        string? bearerKey,
        string model,
        string text,
        string voice,
        CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/audio/speech")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { model, input = text, voice, response_format = "wav" }),
                    Encoding.UTF8,
                    "application/json")
            };
            if (!string.IsNullOrWhiteSpace(bearerKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerKey);

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 100) return null;

            return await SaveAudioAsync(bytes, "wav");
        }
        catch { return null; }
    }

    private async Task<string?> TryHavenVoiceTtsAsync(string text, string voice, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{_havenServerUrl}/api/voice/speak")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { text, format = "wav", voice }), Encoding.UTF8, "application/json")
            };
            if (!string.IsNullOrWhiteSpace(_havenApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _havenApiKey);

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 100) return null;

            return await SaveAudioAsync(bytes, "wav");
        }
        catch { return null; }
    }

    private async Task<string?> TryLocalWindowsSapiAsync(string text, CancellationToken ct)
    {
        var fileName = $"voice_{Guid.NewGuid():N}.wav";
        var outputPath = Path.Combine(_uploadsDir, fileName);

        var psi = new ProcessStartInfo
        {
            FileName = "powershell",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(
            "Add-Type -AssemblyName System.Speech; " +
            "$s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
            "$s.SetOutputToWaveFile($env:SANCTUARY_TTS_OUT); " +
            "$txt = [Console]::In.ReadToEnd(); " +
            "$s.Speak($txt); $s.Dispose()");
        psi.Environment["SANCTUARY_TTS_OUT"] = outputPath;

        try
        {
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            await proc.StandardInput.WriteAsync(text);
            proc.StandardInput.Close();
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            await Task.WhenAll(stdoutTask, stderrTask);
            if (proc.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 100)
                return $"/uploads/{fileName}";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[neural-voice] Local SAPI error: {ex.Message}");
        }
        return null;
    }

    private async Task<string> SaveAudioAsync(byte[] bytes, string ext)
    {
        var fileName = $"voice_{Guid.NewGuid():N}.{ext}";
        var outputPath = Path.Combine(_uploadsDir, fileName);
        await File.WriteAllBytesAsync(outputPath, bytes);
        return $"/uploads/{fileName}";
    }
}
