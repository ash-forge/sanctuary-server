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

public sealed record VoiceDiagnostics(
    bool OfflineOnly,
    string ActiveEngine,
    bool Available,
    string Endpoint,
    bool Installed = false,
    bool Managed = false,
    bool IsNeural = false,
    string? BinaryPath = null);
public sealed record SovereignVoiceInfo(string Id, string Name, string Engine);
public sealed record VoiceSynthesizeResult(string AudioUrl, string Engine, bool IsNeural);

public class NeuralVoiceService
{
    private static readonly Regex SafeCustomVoiceIdRegex = new(@"^[a-zA-Z0-9][a-zA-Z0-9._\-:]{0,95}$", RegexOptions.Compiled);

    private readonly IConfiguration _config;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(180) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromSeconds(3) };
    private readonly SemaphoreSlim _voiceLaunchGate = new(1, 1);
    private Process? _onDemandVoiceProcess;
    private DateTime _lastAutoLaunchAttemptUtc = DateTime.MinValue;
    private volatile bool _userStoppedVoice;

    private readonly string _uploadsDir;
    private readonly int _havenVoicePort;
    private readonly string _havenVoiceUrl;
    private readonly string? _havenVoiceApiKey;
    private readonly string _vocalForgeUrl;
    private readonly string? _vocalForgeApiKey;
    private readonly string _havenServerUrl;
    private readonly string? _havenApiKey;
    private readonly string _localTtsUrl;

    public bool IsManagedVoiceRunning => IsProcessAlive(_onDemandVoiceProcess);

    private static bool IsProcessAlive(Process? p)
    {
        if (p == null) return false;
        try { return !p.HasExited; } catch { return false; }
    }

    public NeuralVoiceService(IConfiguration config, IWebHostEnvironment env)
    {
        _config = config;
        var rootDir = !string.IsNullOrEmpty(env.WebRootPath)
            ? env.WebRootPath
            : Path.Combine(env.ContentRootPath, "wwwroot");
        _uploadsDir = Path.Combine(rootDir, "uploads");
        Directory.CreateDirectory(_uploadsDir);

        _havenVoicePort = config.GetValue<int>("Sanctuary:HavenVoicePort", 11440);
        _havenVoiceUrl = (config.GetValue<string>("Sanctuary:HavenVoiceUrl") ?? $"http://127.0.0.1:{_havenVoicePort}").TrimEnd('/');
        _havenVoiceApiKey = config.GetValue<string>("Sanctuary:HavenVoiceApiKey");
        _vocalForgeUrl = (config.GetValue<string>("Sanctuary:VocalForgeUrl") ?? "http://127.0.0.1:18940").TrimEnd('/');
        _vocalForgeApiKey = config.GetValue<string>("Sanctuary:VocalForgeApiKey");
        _havenServerUrl = (config.GetValue<string>("Sanctuary:HavenServerUrl") ?? "http://127.0.0.1:18799").TrimEnd('/');
        _havenApiKey = config.GetValue<string>("Sanctuary:HavenApiKey");
        _localTtsUrl = (config.GetValue<string>("Sanctuary:LocalTtsUrl") ?? "http://127.0.0.1:8880").TrimEnd('/');
    }

    public string? FindHavenVoiceBinary()
    {
        var configured = _config.GetValue<string>("Sanctuary:VoiceBinaryPath");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var binNames = OperatingSystem.IsWindows()
            ? new[] { "haven-voice-server.exe", "haven-voice.exe" }
            : new[] { "haven-voice-server", "haven-voice" };

        var searchDirs = new[]
        {
            Path.Combine(userProfile, "HavenSuite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Suite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Voice"),
            Path.Combine(userProfile, "source", "haven-voice-cpp", "build", "Release"),
            Path.Combine(userProfile, "source", "haven-voice-cpp", "build"),
            Path.Combine(userProfile, "source", "haven-voice-cpp"),
            AppDomain.CurrentDomain.BaseDirectory,
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin")
        };

        foreach (var dir in searchDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            foreach (var name in binNames)
            {
                var cand = Path.Combine(dir, name);
                if (File.Exists(cand)) return cand;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                foreach (var name in binNames)
                {
                    var cand = Path.Combine(dir.Trim(), name);
                    if (File.Exists(cand)) return cand;
                }
            }
            catch { }
        }

        return null;
    }

    public async Task<bool> IsHavenVoiceHealthyAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_havenVoiceUrl)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1800);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_havenVoiceUrl}/health");
            if (!string.IsNullOrWhiteSpace(_havenVoiceApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _havenVoiceApiKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return false;
            var body = await resp.Content.ReadAsStringAsync(cts.Token);
            return body.Contains("\"ok\":true", StringComparison.OrdinalIgnoreCase)
                || body.Contains("\"model_loaded\":true", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        var autoStart = _config.GetValue<bool>("Sanctuary:AutoStartVoice", true);
        if (!autoStart) return;
        if (await IsHavenVoiceHealthyAsync(ct)) return;

        var binPath = FindHavenVoiceBinary();
        if (string.IsNullOrEmpty(binPath)) return;

        Console.WriteLine($"[neural-voice] Auto-starting bare-metal haven-voice-server ({binPath}) on {_havenVoiceUrl}...");
        var res = await StartHavenVoiceOnDemandAsync(ct);
        Console.WriteLine($"[neural-voice] Startup result: {res.Message}");
    }

    public async Task<SanctuaryEngineActionResult> StartHavenVoiceOnDemandAsync(CancellationToken ct = default)
    {
        await _voiceLaunchGate.WaitAsync(ct);
        try
        {
            _userStoppedVoice = false;
            var binPath = FindHavenVoiceBinary();
            if (await IsHavenVoiceHealthyAsync(ct))
            {
                return new SanctuaryEngineActionResult(
                    true, true, binPath != null, true, IsManagedVoiceRunning,
                    "haven-voice", _havenVoiceUrl, binPath,
                    $"Neural voice engine 'haven-voice' is already online at {_havenVoiceUrl}.");
            }

            if (string.IsNullOrEmpty(binPath))
            {
                return new SanctuaryEngineActionResult(
                    false, false, false, false, false,
                    "haven-voice", _havenVoiceUrl, null,
                    "haven-voice-server binary was not found in HavenSuite/bin, PATH, or build folders.");
            }

            var psi = new ProcessStartInfo
            {
                FileName = binPath,
                WorkingDirectory = Path.GetDirectoryName(binPath) ?? AppDomain.CurrentDomain.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };
            psi.ArgumentList.Add("--host");
            psi.ArgumentList.Add("127.0.0.1");
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(_havenVoicePort.ToString());

            if (!OperatingSystem.IsWindows())
            {
                var workDir = psi.WorkingDirectory;
                var existingLd = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH");
                psi.Environment["LD_LIBRARY_PATH"] = string.IsNullOrEmpty(existingLd)
                    ? workDir
                    : $"{workDir}{Path.PathSeparator}{existingLd}";
            }

            Process? proc;
            try
            {
                proc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                return new SanctuaryEngineActionResult(
                    false, false, true, false, false,
                    "haven-voice", _havenVoiceUrl, binPath,
                    $"Failed to spawn haven-voice-server: {ex.Message}");
            }

            if (proc == null)
            {
                return new SanctuaryEngineActionResult(
                    false, false, true, false, false,
                    "haven-voice", _havenVoiceUrl, binPath,
                    "Process.Start returned null for haven-voice-server.");
            }

            _onDemandVoiceProcess = proc;
            Console.WriteLine($"[neural-voice] On-demand launch of haven-voice-server (PID {proc.Id}) on {_havenVoiceUrl}");

            for (int i = 0; i < 30; i++)
            {
                if (proc.HasExited)
                {
                    var code = proc.ExitCode;
                    _onDemandVoiceProcess = null;
                    return new SanctuaryEngineActionResult(
                        false, false, true, false, false,
                        "haven-voice", _havenVoiceUrl, binPath,
                        $"haven-voice-server exited immediately with code {code}.");
                }
                if (await IsHavenVoiceHealthyAsync(ct))
                {
                    return new SanctuaryEngineActionResult(
                        true, true, true, false, true,
                        "haven-voice", _havenVoiceUrl, binPath,
                        $"Started bare-metal haven-voice neural speech engine on {_havenVoiceUrl}.");
                }
                await Task.Delay(350, ct);
            }

            return new SanctuaryEngineActionResult(
                true, false, true, false, true,
                "haven-voice", _havenVoiceUrl, binPath,
                $"Launched haven-voice-server (PID {proc.Id}) — still loading neural voice weights (Phonon / Kokoro / Piper) on {_havenVoiceUrl}. Refresh in a moment.");
        }
        finally
        {
            _voiceLaunchGate.Release();
        }
    }

    public SanctuaryEngineActionResult StopManagedHavenVoice()
    {
        _userStoppedVoice = true;
        var binPath = FindHavenVoiceBinary();
        if (!IsManagedVoiceRunning)
        {
            return new SanctuaryEngineActionResult(
                false, false, binPath != null, false, false,
                "haven-voice", _havenVoiceUrl, binPath,
                "haven-voice-server is not managed by this Sanctuary instance (externally running or already stopped).");
        }

        var cur = _onDemandVoiceProcess;
        _onDemandVoiceProcess = null;
        if (cur != null)
        {
            try { if (!cur.HasExited) cur.Kill(entireProcessTree: true); } catch { }
            try { cur.Dispose(); } catch { }
        }

        return new SanctuaryEngineActionResult(
            true, false, binPath != null, false, false,
            "haven-voice", _havenVoiceUrl, binPath,
            "Stopped Sanctuary-managed haven-voice-server runtime.");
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
        var binPath = FindHavenVoiceBinary();
        var installed = binPath != null;
        var managed = IsManagedVoiceRunning;

        // Fast-path: probe Priority 1 (haven-voice :11440) first; if offline, probe fallbacks in parallel so /api/health never stalls.
        if (await IsHavenVoiceHealthyAsync(ct))
            return new VoiceDiagnostics(true, "haven-voice", true, _havenVoiceUrl, installed, managed, IsNeural: true, BinaryPath: binPath);

        var vfTask = ProbeUrlAsync($"{_vocalForgeUrl}/api/health", _vocalForgeApiKey, ct);
        var havenNeuralTask = ProbeHavenServerNeuralAsync(ct);
        var localHealthTask = ProbeUrlAsync($"{_localTtsUrl}/health", null, ct);
        var localVoicesTask = ProbeUrlAsync($"{_localTtsUrl}/v1/audio/voices", null, ct);
        await Task.WhenAll(vfTask, havenNeuralTask, localHealthTask, localVoicesTask);

        if (vfTask.Result)
            return new VoiceDiagnostics(true, "vocal-forge", true, _vocalForgeUrl, installed, managed, IsNeural: true, BinaryPath: binPath);

        if (havenNeuralTask.Result)
            return new VoiceDiagnostics(true, "haven-server-voice", true, _havenServerUrl, installed, managed, IsNeural: true, BinaryPath: binPath);

        if (localHealthTask.Result || localVoicesTask.Result)
            return new VoiceDiagnostics(true, "local-openai-tts", true, _localTtsUrl, installed, managed, IsNeural: true, BinaryPath: binPath);

        if (OperatingSystem.IsWindows())
            return new VoiceDiagnostics(true, "local-windows-sapi", true, "on-device", installed, managed, IsNeural: false, BinaryPath: binPath);

        return new VoiceDiagnostics(true, "browser-offline-fallback", false, "none", installed, managed, IsNeural: false, BinaryPath: binPath);
    }

    public async Task<List<SovereignVoiceInfo>> ListAvailableVoicesAsync(CancellationToken ct = default)
    {
        var voices = new List<SovereignVoiceInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Bare-metal ISO C++20 haven-voice (:11440) — Kokoro-82M + Vocal Forge custom presets
        await TryAppendVoicesFromEndpointAsync($"{_havenVoiceUrl}/v1/audio/voices", _havenVoiceApiKey, "haven-voice", voices, seen, ct);

        // 2. Live custom & studio voices from Vocal Forge (:18940) if haven-voice is offline
        if (voices.Count == 0)
            await TryAppendVoicesFromEndpointAsync($"{_vocalForgeUrl}/v1/audio/voices", _vocalForgeApiKey, "vocal-forge", voices, seen, ct);

        // 3. Live voices from custom local OpenAI TTS (:8880)
        if (voices.Count == 0)
            await TryAppendVoicesFromEndpointAsync($"{_localTtsUrl}/v1/audio/voices", null, "local-openai-tts", voices, seen, ct);

        // 4. Built-in default studio roster so UI always has clean offline selections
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
        var detailed = await SynthesizeSpeechDetailedAsync(text, voiceId, cardId, ct);
        return detailed?.AudioUrl;
    }

    public async Task<VoiceSynthesizeResult?> SynthesizeSpeechDetailedAsync(string text, string? voiceId = null, string? cardId = null, CancellationToken ct = default)
    {
        var cleaned = CleanSpokenDialogue(text);
        if (string.IsNullOrWhiteSpace(cleaned)) return null;

        var selectedVoice = MapCompanionVoice(voiceId, cardId);

        // 1. Priority 1: Bare-metal ISO C++20 haven-voice (:11440) — Phonon C++20 + Kokoro-82M + Piper VITS (auto-routed)
        var hvUrl = await TryOpenAiTtsEndpointAsync(_havenVoiceUrl, _havenVoiceApiKey, "auto", cleaned, selectedVoice, ct);
        if (hvUrl != null) return new VoiceSynthesizeResult(hvUrl, "haven-voice", IsNeural: true);
        if (ct.IsCancellationRequested) return null;

        // If haven-voice IS healthy right now, retry once with the canonical fallback neural voice instead of downgrading to robotic SAPI
        if (await IsHavenVoiceHealthyAsync(ct))
        {
            if (!string.Equals(selectedVoice, "af_heart", StringComparison.OrdinalIgnoreCase))
            {
                var retryUrl = await TryOpenAiTtsEndpointAsync(_havenVoiceUrl, _havenVoiceApiKey, "auto", cleaned, "af_heart", ct);
                if (retryUrl != null) return new VoiceSynthesizeResult(retryUrl, "haven-voice", IsNeural: true);
            }
            if (ct.IsCancellationRequested) return null;
        }

        // 1b. If haven-voice binary is installed locally and wasn't manually stopped, wake it up on demand instead of falling back to robotic SAPI!
        if (!_userStoppedVoice &&
            !string.IsNullOrEmpty(FindHavenVoiceBinary()) &&
            (DateTime.UtcNow - _lastAutoLaunchAttemptUtc) > TimeSpan.FromSeconds(60))
        {
            _lastAutoLaunchAttemptUtc = DateTime.UtcNow;
            var launch = await StartHavenVoiceOnDemandAsync(ct);
            if (launch.Online)
            {
                var wokenUrl = await TryOpenAiTtsEndpointAsync(_havenVoiceUrl, _havenVoiceApiKey, "auto", cleaned, selectedVoice, ct);
                if (wokenUrl != null) return new VoiceSynthesizeResult(wokenUrl, "haven-voice", IsNeural: true);
            }
        }
        if (ct.IsCancellationRequested) return null;

        // 2. Priority 2: Native Ash Forge Vocal Forge (:18940)
        var vfUrl = await TryOpenAiTtsEndpointAsync(_vocalForgeUrl, _vocalForgeApiKey, "vocal-forge", cleaned, selectedVoice, ct);
        if (vfUrl != null) return new VoiceSynthesizeResult(vfUrl, "vocal-forge", IsNeural: true);

        // 3. Priority 3: Haven Server CS offline neural voice bridge (:18799) — ONLY when it is actually running a neural TTS engine (not SAPI)
        if (await ProbeHavenServerNeuralAsync(ct))
        {
            var havenUrl = await TryHavenVoiceTtsAsync(cleaned, selectedVoice, ct);
            if (havenUrl != null) return new VoiceSynthesizeResult(havenUrl, "haven-server-voice", IsNeural: true);
        }

        // 4. Priority 4: Local OpenAI-compatible HTTP TTS (:8880)
        var localHttpUrl = await TryOpenAiTtsEndpointAsync(_localTtsUrl, null, "kokoro", cleaned, selectedVoice, ct);
        if (localHttpUrl != null) return new VoiceSynthesizeResult(localHttpUrl, "local-openai-tts", IsNeural: true);

        // 5. Priority 5: Local offline Windows SAPI fallback (100% on-device, zero Python)
        if (OperatingSystem.IsWindows())
        {
            var sapiUrl = await TryLocalWindowsSapiAsync(cleaned, ct);
            if (sapiUrl != null) return new VoiceSynthesizeResult(sapiUrl, "local-windows-sapi", IsNeural: false);
        }

        return null;
    }

    private async Task<bool> ProbeHavenServerNeuralAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_havenServerUrl)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1800);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{_havenServerUrl}/api/voice/status");
            if (!string.IsNullOrWhiteSpace(_havenApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _havenApiKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (doc.RootElement.TryGetProperty("tts_engine", out var engEl) && engEl.ValueKind == JsonValueKind.String)
            {
                var eng = (engEl.GetString() ?? "").Trim().ToLowerInvariant();
                return eng is "haven_voice" or "vocal_forge" or "piper" or "http_tts";
            }
            return false;
        }
        catch { return false; }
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
            cts.CancelAfter(1800);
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
            else if (doc.RootElement.TryGetProperty("data", out var dProp) && dProp.ValueKind == JsonValueKind.Array)
                arr = dProp;
            else if (doc.RootElement.TryGetProperty("voices", out var vProp) && vProp.ValueKind == JsonValueKind.Array)
                arr = vProp;
            else
                return;

            foreach (var item in arr.EnumerateArray())
            {
                string? id = null;
                string? name = null;
                string? itemEngine = null;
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
                    if (item.TryGetProperty("engine", out var engP) && engP.ValueKind == JsonValueKind.String) itemEngine = engP.GetString();
                }

                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                    output.Add(new SovereignVoiceInfo(id, string.IsNullOrWhiteSpace(name) ? id : name, string.IsNullOrWhiteSpace(itemEngine) ? engineTag : itemEngine));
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
            if (!resp.IsSuccessStatusCode)
            {
                var errTxt = await resp.Content.ReadAsStringAsync(ct);
                Console.Error.WriteLine($"[neural-voice] TTS HTTP {(int)resp.StatusCode} from {baseUrl} (voice='{voice}'): {(errTxt.Length > 200 ? errTxt[..200] : errTxt)}");
                return null;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 100) return null;

            return await SaveAudioAsync(bytes, "wav");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[neural-voice] TTS request failed ({baseUrl}, voice='{voice}', len={text.Length}): {ex.Message}");
            return null;
        }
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
            if (!resp.IsSuccessStatusCode)
            {
                var errTxt = await resp.Content.ReadAsStringAsync(ct);
                Console.Error.WriteLine($"[neural-voice] TTS HTTP {(int)resp.StatusCode} from {_havenServerUrl} (voice='{voice}'): {(errTxt.Length > 200 ? errTxt[..200] : errTxt)}");
                return null;
            }
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 100) return null;

            return await SaveAudioAsync(bytes, "wav");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[neural-voice] TTS request failed ({_havenServerUrl}, voice='{voice}', len={text.Length}): {ex.Message}");
            return null;
        }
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
        try
        {
            var binUploads = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");
            var altPath = Path.Combine(binUploads, fileName);
            if (!string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(altPath), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(binUploads);
                await File.WriteAllBytesAsync(altPath, bytes);
            }
        }
        catch { }
        return $"/uploads/{fileName}";
    }
}
