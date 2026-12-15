using System;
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

public sealed record VoiceDiagnostics(bool OfflineOnly, string ActiveEngine, bool Available);

public class NeuralVoiceService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromSeconds(2) };
    private readonly string _uploadsDir;
    private readonly string _synthScript;
    private readonly string? _configuredPythonExe;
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

        _synthScript = Path.Combine(env.ContentRootPath, "AI", "synth_voice.py");
        _configuredPythonExe = config.GetValue<string>("Sanctuary:PythonExe");
        _havenServerUrl = (config.GetValue<string>("Sanctuary:HavenServerUrl") ?? "http://127.0.0.1:18799").TrimEnd('/');
        _havenApiKey = config.GetValue<string>("Sanctuary:HavenApiKey");
        _localTtsUrl = (config.GetValue<string>("Sanctuary:LocalTtsUrl") ?? "http://127.0.0.1:8880").TrimEnd('/');
    }

    /// <summary>
    /// Maps any companion or legacy cloud voice name strictly onto 100% local offline voice IDs
    /// so user dialogue is NEVER transmitted to Microsoft/cloud TTS APIs.
    /// </summary>
    public string MapCompanionVoice(string? voiceId, string? cardId)
    {
        if (!string.IsNullOrWhiteSpace(voiceId))
        {
            var v = voiceId.Trim().ToLowerInvariant();
            if (v is "af_heart" or "af_bella" or "af_nicole" or "af_sarah" or "af_sky"
                or "am_adam" or "am_michael" or "bf_emma" or "bf_isabella" or "bm_george" or "bm_lewis")
                return v;

            if (v.Contains("bella") || v.Contains("playful") || v.Contains("tomboy")) return "af_bella";
            if (v.Contains("nicole") || v.Contains("gentle") || v.Contains("soft")) return "af_nicole";
            if (v.Contains("sarah") || v.Contains("calm") || v.Contains("mature")) return "af_sarah";
            if (v.Contains("ava") || v.Contains("seductive") || v.Contains("succubus") || v.Contains("vampire")) return "af_heart";
            if (v.Contains("emma") || v.Contains("sweet") || v.Contains("heart")) return "af_heart";
            if (v.Contains("sonia") || v.Contains("british") || v.Contains("noble")) return "bf_emma";
            if (v.Contains("adam") || v.Contains("michael") || v.Contains("male")) return "am_adam";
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

    public async Task<VoiceDiagnostics> GetDiagnosticsAsync()
    {
        if (await ProbeUrlAsync($"{_havenServerUrl}/api/voice/status"))
            return new VoiceDiagnostics(true, "haven-vocal-forge", true);

        if (await ProbeUrlAsync($"{_localTtsUrl}/health") || await ProbeUrlAsync($"{_localTtsUrl}/v1/audio/voices"))
            return new VoiceDiagnostics(true, "local-kokoro-http", true);

        if (HasLocalKokoroOnnx())
            return new VoiceDiagnostics(true, "local-kokoro-onnx", true);

        if (OperatingSystem.IsWindows())
            return new VoiceDiagnostics(true, "local-windows-sapi", true);

        return new VoiceDiagnostics(true, "browser-offline-fallback", false);
    }

    public async Task<string?> SynthesizeSpeechAsync(string text, string? voiceId = null, string? cardId = null, CancellationToken ct = default)
    {
        var cleaned = CleanSpokenDialogue(text);
        if (string.IsNullOrWhiteSpace(cleaned)) return null;

        var selectedVoice = MapCompanionVoice(voiceId, cardId);

        // 1. Local Vocal Forge / Haven Server offline TTS
        var havenUrl = await TryHavenVoiceTtsAsync(cleaned, selectedVoice, ct);
        if (havenUrl != null) return havenUrl;

        // 2. Local OpenAI-compatible Kokoro / Vocal Forge HTTP TTS (:8880)
        var localHttpUrl = await TryLocalOpenAiTtsAsync(cleaned, selectedVoice, ct);
        if (localHttpUrl != null) return localHttpUrl;

        // 3. Local Kokoro-ONNX via Python with safe ArgumentList (zero shell injection, zero cloud calls)
        var kokoroUrl = await TryLocalKokoroPythonAsync(cleaned, selectedVoice, ct);
        if (kokoroUrl != null) return kokoroUrl;

        // 4. Local offline Windows SAPI fallback (100% on-device)
        if (OperatingSystem.IsWindows())
            return await TryLocalWindowsSapiAsync(cleaned, ct);

        return null;
    }

    private static string CleanSpokenDialogue(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var cleaned = Regex.Replace(text, @"\*.*?\*", " ", RegexOptions.Singleline);
        cleaned = Regex.Replace(cleaned, @"\(.*?\)", " ", RegexOptions.Singleline);
        cleaned = cleaned.Replace("<pause>", " ").Replace("<br>", " ").Replace("\r", " ").Replace("\n", " ");
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
        return cleaned.Length > 1200 ? cleaned[..1200] : cleaned;
    }

    private async Task<bool> ProbeUrlAsync(string url)
    {
        try
        {
            using var cts = new CancellationTokenSource(1000);
            using var resp = await _probeHttp.GetAsync(url, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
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

    private async Task<string?> TryLocalOpenAiTtsAsync(string text, string voice, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(
                JsonSerializer.Serialize(new { model = "kokoro", input = text, voice, response_format = "wav" }),
                Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_localTtsUrl}/v1/audio/speech", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 100) return null;

            return await SaveAudioAsync(bytes, "wav");
        }
        catch { return null; }
    }

    private async Task<string?> TryLocalKokoroPythonAsync(string text, string voice, CancellationToken ct)
    {
        if (!File.Exists(_synthScript) || !HasLocalKokoroOnnx()) return null;

        var pythonExe = FindPythonExecutable();
        if (pythonExe == null) return null;

        var fileName = $"voice_{Guid.NewGuid():N}.wav";
        var outputPath = Path.Combine(_uploadsDir, fileName);

        var psi = new ProcessStartInfo
        {
            FileName = pythonExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // Safe ArgumentList — prevents command/argument injection from arbitrary chat text
        psi.ArgumentList.Add(_synthScript);
        psi.ArgumentList.Add("--voice");
        psi.ArgumentList.Add(voice);
        psi.ArgumentList.Add("--text");
        psi.ArgumentList.Add(text);
        psi.ArgumentList.Add("--output");
        psi.ArgumentList.Add(outputPath);

        try
        {
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode == 0 && File.Exists(outputPath))
                return $"/uploads/{fileName}";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[neural-voice] Local Kokoro error: {ex.Message}");
        }
        return null;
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
            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode == 0 && File.Exists(outputPath))
                return $"/uploads/{fileName}";
        }
        catch { }
        return null;
    }

    private async Task<string> SaveAudioAsync(byte[] bytes, string ext)
    {
        var fileName = $"voice_{Guid.NewGuid():N}.{ext}";
        var outputPath = Path.Combine(_uploadsDir, fileName);
        await File.WriteAllBytesAsync(outputPath, bytes);
        return $"/uploads/{fileName}";
    }

    private static bool HasLocalKokoroOnnx()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(userProfile, "HavenSuite", "models", "voices", "kokoro-v0_19.onnx"),
            Path.Combine(userProfile, "HavenSuite", "models", "voices", "kokoro-v1.0.onnx"),
            Path.Combine(userProfile, "kokoro", "kokoro-v0_19.onnx")
        };
        return candidates.Any(File.Exists);
    }

    private string? FindPythonExecutable()
    {
        if (!string.IsNullOrWhiteSpace(_configuredPythonExe) && File.Exists(_configuredPythonExe))
            return _configuredPythonExe;

        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
            Path.Combine(localApp, "Python", "bin", "python.exe"),
            "python",
            "python3"
        };
        foreach (var c in candidates)
        {
            if (Path.IsPathRooted(c))
            {
                if (File.Exists(c)) return c;
            }
            else
            {
                return c;
            }
        }
        return null;
    }
}
