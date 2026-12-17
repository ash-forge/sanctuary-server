using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace SanctuaryServer.AI;

public sealed record LlmDiagnostics(
    bool Healthy,
    string Engine,
    string Endpoint,
    string? ActiveModel,
    string? HardwareBackend = null,
    bool SupportsHotSwap = false,
    bool Installed = false,
    bool Managed = false,
    string? BinaryPath = null);

public sealed record SanctuaryEngineActionResult(
    bool Ok,
    bool Online,
    bool Installed,
    bool AlreadyRunning,
    bool Managed,
    string Engine,
    string Endpoint,
    string? BinaryPath,
    string Message);

public sealed record ModelSwitchResult(
    bool Ok,
    string Engine,
    string? ActiveModel,
    bool HotSwapped,
    string Message);

public sealed record BackendModelEntry(
    string Id,
    string FileName,
    long SizeBytes,
    bool IsActive,
    string Source);

public sealed record DepthInjection(string Content, int DepthFromEnd = 2);

public sealed record SamplingOptions(
    double Temperature = 0.85,
    double TopP = 0.95,
    double MinP = 0.05,
    double RepetitionPenalty = 1.08,
    double DryMultiplier = 0.8,
    double DryBase = 1.75,
    int DryAllowedLength = 2,
    int DryPenaltyLastN = 512,
    int MaxTokens = 768)
{
    public static SamplingOptions Default { get; } = new();
}

public class LocalInferenceEngine
{
    private Process? _sidecarProcess;
    private Process? _onDemandHavenProcess;
    private readonly SemaphoreSlim _launchGate = new(1, 1);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(300) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromMilliseconds(3000) };
    private readonly IConfiguration _config;

    public bool IsManagedProcessRunning => IsProcessAlive(_onDemandHavenProcess) || IsProcessAlive(_sidecarProcess);

    private static bool IsProcessAlive(Process? p)
    {
        if (p == null) return false;
        try { return !p.HasExited; } catch { return false; }
    }

    public string Host { get; }
    public int SidecarPort { get; }
    public int HavenCppPort { get; }
    public string HavenCppUrl { get; }
    public string HavenServerUrl { get; }
    public string? HavenApiKey { get; }
    public string? OpenAiCompatibleUrl { get; }
    public string? OpenAiCompatibleApiKey { get; }
    public string? ActiveModelPath { get; private set; }
    public string ActiveEngineName { get; private set; } = "standby";

    public LocalInferenceEngine(IConfiguration config)
    {
        _config = config;
        Host = config.GetValue<string>("Sanctuary:InferenceHost")
            ?? config.GetValue<string>("Sanctuary:LlamaServerHost")
            ?? config.GetValue<string>("Sanctuary:ServerHost")
            ?? "127.0.0.1";
        SidecarPort = config.GetValue<int?>("Sanctuary:SidecarPort")
            ?? config.GetValue<int>("Sanctuary:LlamaServerPort", 11438);
        HavenCppPort = config.GetValue<int>("Sanctuary:HavenCppPort", 11436);
        HavenCppUrl = (config.GetValue<string>("Sanctuary:HavenCppUrl") ?? $"http://127.0.0.1:{HavenCppPort}").TrimEnd('/');
        HavenServerUrl = (config.GetValue<string>("Sanctuary:HavenServerUrl") ?? "http://127.0.0.1:18799").TrimEnd('/');
        HavenApiKey = config.GetValue<string>("Sanctuary:HavenApiKey");
        OpenAiCompatibleUrl = config.GetValue<string>("Sanctuary:OpenAiCompatibleUrl")?.Trim().TrimEnd('/');
        OpenAiCompatibleApiKey = config.GetValue<string>("Sanctuary:OpenAiCompatibleApiKey");
        ActiveModelPath = config.GetValue<string>("Sanctuary:ModelPath")
            ?? config.GetValue<string>("Sanctuary:LlamaModelPath");
    }

    public static string[] GetModelSearchDirectories()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Path.Combine(userProfile, "HavenSuite", "models", "llm"),
            Path.Combine(userProfile, "gemma4-turbo-family"),
            Path.Combine(userProfile, "models"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models"),
            Path.GetFullPath("./models")
        };
    }

    public async Task StartAsync(string? overrideModelPath = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideModelPath))
            ActiveModelPath = overrideModelPath;

        var existing = await ResolveActiveBackendAsync();
        if (existing != null && string.IsNullOrWhiteSpace(overrideModelPath))
        {
            ActiveEngineName = existing.Value.Engine;
            Console.WriteLine($"[sanctuary-ai] Connected to active sovereign LLM backend: {existing.Value.Engine} ({existing.Value.BaseUrl})");
            return;
        }

        // Only launch a standalone haven-cpp sidecar when no sovereign backend is already online
        var exePath = FindHavenCppBinary();
        var modelPath = !string.IsNullOrWhiteSpace(ActiveModelPath) && File.Exists(ActiveModelPath)
            ? ActiveModelPath
            : FindGgufModel();

        if (exePath == null || modelPath == null)
        {
            Console.WriteLine("[sanctuary-ai] Notice: No active haven-cpp endpoint or standalone haven-server binary found. Standby mode.");
            return;
        }

        await LaunchHavenCppSidecarAsync(exePath, modelPath);
    }

    private Task LaunchHavenCppSidecarAsync(string exePath, string modelPath)
    {
        ActiveModelPath = modelPath;
        // Always bind the Sanctuary-managed sidecar to loopback unless InferenceHost/LlamaServerHost is explicitly configured
        var explicitInferenceHost = _config.GetValue<string>("Sanctuary:InferenceHost")
            ?? _config.GetValue<string>("Sanctuary:LlamaServerHost");
        var bindHost = string.IsNullOrWhiteSpace(explicitInferenceHost) ? "127.0.0.1" : explicitInferenceHost.Trim();
        if (!System.Net.IPAddress.TryParse(bindHost, out _))
            bindHost = "127.0.0.1";

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppDomain.CurrentDomain.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        // Native haven-cpp / haven-server CLI arguments (zero llama.cpp / ollama crutches)
        psi.ArgumentList.Add("--host");
        psi.ArgumentList.Add(bindHost);
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(SidecarPort.ToString());
        psi.ArgumentList.Add("--model");
        psi.ArgumentList.Add(modelPath);
        psi.ArgumentList.Add("--persona");
        psi.ArgumentList.Add("none");
        if (!_config.GetValue<bool>("Sanctuary:AllowSidecarPlugins", false))
            psi.ArgumentList.Add("--no-plugins");
        if (!_config.GetValue<bool>("Sanctuary:AllowSidecarCluster", false))
            psi.ArgumentList.Add("--no-cluster");

        if (_config.GetValue<bool>("Sanctuary:EnableCudaSidecar", false))
            psi.ArgumentList.Add("--gpu");

        _sidecarProcess = new Process { StartInfo = psi };
        _sidecarProcess.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine($"[sanctuary-haven-cpp] {e.Data}"); };
        _sidecarProcess.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.Error.WriteLine($"[sanctuary-haven-cpp] {e.Data}"); };

        try
        {
            _sidecarProcess.Start();
            _sidecarProcess.BeginOutputReadLine();
            _sidecarProcess.BeginErrorReadLine();
            ActiveEngineName = "haven-cpp (sidecar)";
            Console.WriteLine($"[sanctuary-ai] Launched native haven-cpp sidecar (PID: {_sidecarProcess.Id}) on {bindHost}:{SidecarPort} with '{Path.GetFileName(modelPath)}'");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-ai] Failed to launch haven-cpp sidecar: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Hot-swaps the active GGUF/MLX model directly inside haven-cpp via POST /v1/models/load
    /// (registering the parent directory first if haven-cpp hasn't indexed it yet).
    /// Falls back to launching a standalone haven-cpp sidecar only when no haven-cpp instance is online.
    /// </summary>
    public async Task<ModelSwitchResult> SwitchModelAsync(string modelIdentifierOrPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(modelIdentifierOrPath))
            return new ModelSwitchResult(false, ActiveEngineName, null, false, "Model path or identifier is required.");

        var isFileOnDisk = false;
        string? parentDir = null;
        string modelToken;

        try
        {
            if (Path.IsPathRooted(modelIdentifierOrPath) && File.Exists(modelIdentifierOrPath))
            {
                isFileOnDisk = true;
                var full = Path.GetFullPath(modelIdentifierOrPath);
                parentDir = Path.GetDirectoryName(full);
                modelToken = Path.GetFileName(full);
                ActiveModelPath = full;
            }
            else
            {
                modelToken = Path.GetFileName(modelIdentifierOrPath.Trim());
            }
        }
        catch
        {
            return new ModelSwitchResult(false, ActiveEngineName, null, false, "Invalid model identifier.");
        }

        if (string.IsNullOrWhiteSpace(modelToken) || modelToken.Contains(".."))
            return new ModelSwitchResult(false, ActiveEngineName, null, false, "Invalid model filename.");

        // 1. Native zero-restart hot-swap on live haven-cpp (:11436 or managed sidecar)
        var backend = await ResolveActiveBackendAsync(ct);
        if (backend != null && backend.Value.SupportsHotSwap)
        {
            var swap = await TryHotSwapHavenCppAsync(backend.Value, modelToken, parentDir, ct);
            if (swap.Ok)
            {
                ActiveEngineName = backend.Value.Engine;
                return swap;
            }

            // Do not silently launch a shadowed sidecar when haven-cpp is primary — report exact error cleanly
            return swap;
        }

        // 2. No hot-swappable haven-cpp online: launch standalone haven-cpp sidecar if we have a local GGUF + binary
        if (!isFileOnDisk)
        {
            return new ModelSwitchResult(false, ActiveEngineName, null, false,
                "No live haven-cpp backend detected to hot-swap, and the requested model is not a local file path.");
        }

        var exePath = FindHavenCppBinary();
        if (exePath == null)
        {
            return new ModelSwitchResult(false, ActiveEngineName, null, false,
                "haven-cpp is not running on :11436 and no local haven-server.exe / haven-cpp.exe binary was found.");
        }

        Stop();
        await Task.Delay(500, ct);
        await LaunchHavenCppSidecarAsync(exePath, ActiveModelPath!);
        var healthy = await WaitForHealthyEndpointAsync(15);
        return new ModelSwitchResult(
            healthy,
            ActiveEngineName,
            modelToken,
            false,
            healthy
                ? $"Started native haven-cpp sidecar with {modelToken}."
                : $"Launched haven-cpp sidecar for {modelToken}; waiting for weights to finish loading.");
    }

    private async Task<ModelSwitchResult> TryHotSwapHavenCppAsync(
        ActiveBackend backend,
        string modelToken,
        string? parentDir,
        CancellationToken ct)
    {
        var first = await PostHavenModelLoadAsync(backend, modelToken, ct);
        if (first.Ok)
            return first;

        // If haven-cpp hasn't indexed the model's folder yet, register it via /v1/models/directory and retry once
        if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
        {
            var registered = await TryRegisterHavenModelDirectoryAsync(backend, parentDir, ct);
            if (registered)
            {
                var retry = await PostHavenModelLoadAsync(backend, modelToken, ct);
                if (retry.Ok)
                    return retry;
                return retry;
            }
        }

        return first;
    }

    private async Task<bool> TryRegisterHavenModelDirectoryAsync(ActiveBackend backend, string directory, CancellationToken ct)
    {
        try
        {
            using var req = CreateJsonPost($"{backend.BaseUrl}/v1/models/directory", new { directory }, backend.AuthKey);
            using var resp = await _http.SendAsync(req, ct);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private async Task<ModelSwitchResult> PostHavenModelLoadAsync(ActiveBackend backend, string modelToken, CancellationToken ct)
    {
        try
        {
            using var req = CreateJsonPost($"{backend.BaseUrl}/v1/models/load", new { model = modelToken }, backend.AuthKey);
            using var resp = await _http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);

            string? loadedModel = null;
            string? loadedPath = null;
            string? errMsg = null;
            var okFlag = resp.IsSuccessStatusCode;

            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("ok", out var okProp) && okProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    okFlag = okFlag && okProp.GetBoolean();
                if (doc.RootElement.TryGetProperty("model", out var mProp) && mProp.ValueKind == JsonValueKind.String)
                    loadedModel = mProp.GetString();
                if (doc.RootElement.TryGetProperty("path", out var pProp) && pProp.ValueKind == JsonValueKind.String)
                    loadedPath = pProp.GetString();
                if (doc.RootElement.TryGetProperty("error", out var eProp) && eProp.ValueKind == JsonValueKind.String)
                    errMsg = eProp.GetString();
            }
            catch { }

            if (okFlag)
            {
                if (!string.IsNullOrWhiteSpace(loadedPath))
                    ActiveModelPath = loadedPath;
                var display = loadedModel ?? modelToken;
                return new ModelSwitchResult(true, backend.Engine, display, true, $"Hot-swapped {backend.Engine} to {display}!");
            }

            return new ModelSwitchResult(false, backend.Engine, null, false,
                errMsg ?? $"{backend.Engine} returned HTTP {(int)resp.StatusCode} while loading {modelToken}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ModelSwitchResult(false, backend.Engine, null, false, $"Failed to contact {backend.Engine}: {ex.Message}");
        }
    }

    public async Task<bool> IsHealthyAsync(int? targetPort = null)
    {
        if (targetPort.HasValue)
            return await ProbeJsonHealthUrlAsync($"http://127.0.0.1:{targetPort.Value}/health")
                || (Host != "127.0.0.1" && await ProbeJsonHealthUrlAsync($"http://{Host}:{targetPort.Value}/health"));

        return await ResolveActiveBackendAsync() != null;
    }

    public async Task<LlmDiagnostics> GetDiagnosticsAsync(CancellationToken ct = default)
    {
        var binPath = FindHavenCppBinary();
        var installed = !string.IsNullOrEmpty(binPath);
        var managed = IsManagedProcessRunning;

        var active = await ResolveActiveBackendAsync(ct);
        if (active == null)
        {
            return new LlmDiagnostics(
                false,
                "offline_standby",
                HavenCppUrl,
                ActiveModelPath != null ? Path.GetFileName(ActiveModelPath) : null,
                null,
                false,
                installed,
                managed,
                binPath);
        }

        ActiveEngineName = active.Value.Engine;
        var (liveModels, activeModelName) = await FetchLiveBackendModelsAsync(active.Value, ct);
        var modelName = activeModelName
            ?? (ActiveModelPath != null ? Path.GetFileName(ActiveModelPath) : null);

        return new LlmDiagnostics(
            true,
            active.Value.Engine,
            active.Value.BaseUrl,
            modelName,
            active.Value.HardwareBackend,
            active.Value.SupportsHotSwap,
            installed,
            managed,
            binPath);
    }

    public async Task<SanctuaryEngineActionResult> StartHavenCppOnDemandAsync(CancellationToken ct = default)
    {
        await _launchGate.WaitAsync(ct);
        try
        {
            var binPath = FindHavenCppBinary();
            var existing = await ResolveActiveBackendAsync(ct);
            if (existing != null)
            {
                ActiveEngineName = existing.Value.Engine;
                return new SanctuaryEngineActionResult(
                    true, true, binPath != null, true, IsManagedProcessRunning,
                    existing.Value.Engine, existing.Value.BaseUrl, binPath,
                    $"LLM runtime '{existing.Value.Engine}' is already online at {existing.Value.BaseUrl}.");
            }

            if (string.IsNullOrEmpty(binPath))
            {
                return new SanctuaryEngineActionResult(
                    false, false, false, false, false,
                    "haven-cpp", HavenCppUrl, null,
                    "haven-cpp binary (haven-server) was not found in HavenSuite/bin, PATH, or build folders.");
            }

            var modelPath = !string.IsNullOrWhiteSpace(ActiveModelPath) && File.Exists(ActiveModelPath)
                ? ActiveModelPath
                : FindGgufModel();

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
            psi.ArgumentList.Add(HavenCppPort.ToString());
            psi.ArgumentList.Add("--persona");
            psi.ArgumentList.Add("none");
            if (!_config.GetValue<bool>("Sanctuary:AllowSidecarPlugins", false))
                psi.ArgumentList.Add("--no-plugins");
            if (!_config.GetValue<bool>("Sanctuary:AllowSidecarCluster", false))
                psi.ArgumentList.Add("--no-cluster");
            if (!string.IsNullOrWhiteSpace(modelPath))
            {
                psi.ArgumentList.Add("--model");
                psi.ArgumentList.Add(modelPath);
                ActiveModelPath = modelPath;
            }
            if (!string.IsNullOrWhiteSpace(HavenApiKey))
            {
                psi.ArgumentList.Add("--api-key");
                psi.ArgumentList.Add(HavenApiKey);
            }
            if (_config.GetValue<bool>("Sanctuary:EnableCudaSidecar", false))
                psi.ArgumentList.Add("--gpu");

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
                    "haven-cpp", HavenCppUrl, binPath,
                    $"Failed to spawn haven-cpp: {ex.Message}");
            }

            if (proc == null)
            {
                return new SanctuaryEngineActionResult(
                    false, false, true, false, false,
                    "haven-cpp", HavenCppUrl, binPath,
                    "Process.Start returned null for haven-cpp.");
            }

            _onDemandHavenProcess = proc;
            ActiveEngineName = "haven-cpp";
            Console.WriteLine($"[sanctuary-ai] On-demand launch of haven-cpp (PID {proc.Id}) on {HavenCppUrl}");

            for (int i = 0; i < 30; i++)
            {
                if (proc.HasExited)
                {
                    var code = proc.ExitCode;
                    _onDemandHavenProcess = null;
                    return new SanctuaryEngineActionResult(
                        false, false, true, false, false,
                        "haven-cpp", HavenCppUrl, binPath,
                        $"haven-cpp exited immediately with code {code}.");
                }
                var live = await ResolveActiveBackendAsync(ct);
                if (live != null)
                {
                    ActiveEngineName = live.Value.Engine;
                    var llmDir = GetModelSearchDirectories().FirstOrDefault(Directory.Exists);
                    if (!string.IsNullOrEmpty(llmDir) && live.Value.SupportsHotSwap)
                        await TryRegisterHavenModelDirectoryAsync(live.Value, llmDir, ct);
                    return new SanctuaryEngineActionResult(
                        true, true, true, false, true,
                        live.Value.Engine, live.Value.BaseUrl, binPath,
                        $"Started haven-cpp ({live.Value.Engine}) on {live.Value.BaseUrl}.");
                }
                await Task.Delay(400, ct);
            }

            return new SanctuaryEngineActionResult(
                true, false, true, false, true,
                "haven-cpp", HavenCppUrl, binPath,
                $"Launched haven-cpp (PID {proc.Id}) — still loading weights on {HavenCppUrl}. Refresh in a moment.");
        }
        finally
        {
            _launchGate.Release();
        }
    }

    public SanctuaryEngineActionResult StopManagedHavenCpp()
    {
        var binPath = FindHavenCppBinary();
        if (!IsManagedProcessRunning)
        {
            return new SanctuaryEngineActionResult(
                false, false, binPath != null, false, false,
                ActiveEngineName, HavenCppUrl, binPath,
                "haven-cpp is not managed by this Sanctuary instance (externally running or already stopped).");
        }

        void KillProc(ref Process? p)
        {
            var cur = p;
            p = null;
            if (cur == null) return;
            try { if (!cur.HasExited) cur.Kill(entireProcessTree: true); } catch { }
            try { cur.Dispose(); } catch { }
        }

        KillProc(ref _onDemandHavenProcess);
        KillProc(ref _sidecarProcess);
        ActiveEngineName = "standby";
        return new SanctuaryEngineActionResult(
            true, false, binPath != null, false, false,
            "haven-cpp", HavenCppUrl, binPath,
            "Stopped Sanctuary-managed haven-cpp runtime.");
    }

    public async Task<List<BackendModelEntry>> GetLiveBackendModelsAsync(CancellationToken ct = default)
    {
        var active = await ResolveActiveBackendAsync(ct);
        if (active == null) return new List<BackendModelEntry>();
        var (models, _) = await FetchLiveBackendModelsAsync(active.Value, ct);
        return models;
    }

    public async Task<bool> WaitForHealthyEndpointAsync(int maxWaitSeconds = 12)
    {
        var deadline = DateTime.UtcNow.AddSeconds(maxWaitSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await ResolveActiveBackendAsync() != null) return true;
            await Task.Delay(500);
        }
        return false;
    }

    public Task<string> GenerateResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history = null,
        double temperature = 0.85,
        double topP = 0.95,
        CancellationToken ct = default)
        => GenerateResponseAsync(systemPrompt, userPrompt, history, SamplingOptions.Default with { Temperature = temperature, TopP = topP }, ct);

    public async Task<string> GenerateResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        SamplingOptions sampling,
        CancellationToken ct = default,
        DepthInjection? depthInjection = null)
    {
        var backend = await ResolveActiveBackendAsync(ct);
        if (backend == null)
        {
            await WaitForHealthyEndpointAsync(4);
            backend = await ResolveActiveBackendAsync(ct);
        }
        if (backend == null)
            return "I'm right here with you. (Offline standby — start haven-cpp or load a local GGUF model.)";

        ActiveEngineName = backend.Value.Engine;

        var openAiReply = await TryOpenAiChatAsync(backend.Value, systemPrompt, userPrompt, history, sampling, depthInjection, ct);
        if (!string.IsNullOrWhiteSpace(openAiReply))
            return CleanSanctuaryReply(openAiReply);

        return "I'm right here with you. (Offline standby)";
    }

    public Task<string> StreamResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        Func<string, Task> onToken,
        double temperature = 0.85,
        double topP = 0.95,
        CancellationToken ct = default)
        => StreamResponseAsync(systemPrompt, userPrompt, history, onToken, SamplingOptions.Default with { Temperature = temperature, TopP = topP }, ct, null);

    public async Task<string> StreamResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        Func<string, Task> onToken,
        SamplingOptions sampling,
        CancellationToken ct = default,
        DepthInjection? depthInjection = null)
    {
        var backend = await ResolveActiveBackendAsync(ct);
        if (backend == null)
        {
            const string fallback = "I'm right here with you. (Offline standby — start haven-cpp or load a local GGUF model.)";
            await onToken(fallback);
            return fallback;
        }

        ActiveEngineName = backend.Value.Engine;

        try
        {
            var payload = BuildChatPayload(backend.Value, systemPrompt, userPrompt, history, sampling, stream: true, depthInjection);
            using var req = CreateJsonPost($"{backend.Value.BaseUrl}/v1/chat/completions", payload, backend.Value.AuthKey);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

            if (resp.IsSuccessStatusCode)
            {
                using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var full = new StringBuilder();
                var inThoughtBlock = false;

                while (!ct.IsCancellationRequested && await reader.ReadLineAsync(ct) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                        continue;

                    var data = line["data:".Length..].Trim();
                    if (data == "[DONE]") break;

                    string? delta = null;
                    try
                    {
                        using var doc = JsonDocument.Parse(data);
                        if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                            choices.ValueKind == JsonValueKind.Array &&
                            choices.GetArrayLength() > 0)
                        {
                            var first = choices[0];
                            if (first.TryGetProperty("delta", out var dObj) &&
                                dObj.TryGetProperty("content", out var cProp) &&
                                cProp.ValueKind == JsonValueKind.String)
                            {
                                delta = cProp.GetString();
                            }
                        }
                    }
                    catch { }

                    if (string.IsNullOrEmpty(delta)) continue;

                    // Suppress internal reasoning tags if emitted by thinking models
                    if (delta.Contains("<|channel>thought", StringComparison.Ordinal) || delta.Contains("<think>", StringComparison.Ordinal))
                    {
                        inThoughtBlock = true;
                        var endInlineChannel = delta.IndexOf("<channel|>", StringComparison.Ordinal);
                        var endInlineThink = delta.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
                        if (endInlineChannel >= 0)
                        {
                            inThoughtBlock = false;
                            delta = delta[(endInlineChannel + "<channel|>".Length)..];
                        }
                        else if (endInlineThink >= 0)
                        {
                            inThoughtBlock = false;
                            delta = delta[(endInlineThink + "</think>".Length)..];
                        }
                        else continue;
                    }
                    else if (inThoughtBlock)
                    {
                        var endChannel = delta.IndexOf("<channel|>", StringComparison.Ordinal);
                        var endThink = delta.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
                        if (endChannel >= 0)
                        {
                            inThoughtBlock = false;
                            delta = delta[(endChannel + "<channel|>".Length)..];
                        }
                        else if (endThink >= 0)
                        {
                            inThoughtBlock = false;
                            delta = delta[(endThink + "</think>".Length)..];
                        }
                        else continue;
                    }

                    if (delta.Length > 0)
                    {
                        full.Append(delta);
                        await onToken(delta);
                    }
                }

                if (full.Length > 0)
                    return CleanSanctuaryReply(full.ToString());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"[sanctuary-ai] Stream error on {backend.Value.Engine}, falling back to batch completion: {ex.Message}");
        }

        // Graceful non-streaming fallback
        var fullReply = await GenerateResponseAsync(systemPrompt, userPrompt, history, sampling, ct, depthInjection);
        await onToken(fullReply);
        return fullReply;
    }

    private readonly record struct ActiveBackend(
        string Engine,
        string BaseUrl,
        string ModelHint,
        string? AuthKey,
        string? HardwareBackend,
        bool SupportsHotSwap);

    private async Task<ActiveBackend?> ResolveActiveBackendAsync(CancellationToken ct = default)
    {
        // Priority 1: Live native haven-cpp (:11436) — fastest bare-metal ISO C++20 sovereign runtime with hot-swap
        var havenHealth = await ProbeHavenHealthAsync(HavenCppUrl, ct);
        if (havenHealth.Reachable)
            return new ActiveBackend(havenHealth.EngineName, HavenCppUrl, "default", HavenApiKey, havenHealth.HardwareBackend, havenHealth.IsHavenCpp);

        // Priority 2: Sanctuary-managed standalone haven-cpp sidecar (default :11438)
        var sidecarCandidates = new List<string> { $"http://127.0.0.1:{SidecarPort}" };
        if (!string.IsNullOrWhiteSpace(Host) &&
            !Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
            !Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            sidecarCandidates.Add($"http://{Host}:{SidecarPort}");
        }
        foreach (var sidecarUrl in sidecarCandidates)
        {
            if (string.Equals(sidecarUrl, HavenCppUrl, StringComparison.OrdinalIgnoreCase))
                continue;
            var sidecarHealth = await ProbeHavenHealthAsync(sidecarUrl, ct);
            if (sidecarHealth.Reachable)
                return new ActiveBackend(sidecarHealth.EngineName, sidecarUrl, "default", null, sidecarHealth.HardwareBackend, sidecarHealth.IsHavenCpp);
        }

        // Priority 3: Optional user-configured external OpenAI-compatible sovereign endpoint
        if (!string.IsNullOrWhiteSpace(OpenAiCompatibleUrl) &&
            (await ProbeJsonHealthUrlAsync($"{OpenAiCompatibleUrl}/health", ct) || await ProbeJsonHealthUrlAsync($"{OpenAiCompatibleUrl}/v1/models", ct)))
        {
            return new ActiveBackend("openai-compatible", OpenAiCompatibleUrl, "default", OpenAiCompatibleApiKey, null, false);
        }

        // Priority 4: Local Haven Server CS control plane (:18799) OpenAI gateway (real JSON endpoint is /health, not SPA HTML /api/health)
        if (await ProbeJsonHealthUrlAsync($"{HavenServerUrl}/health", ct))
            return new ActiveBackend("haven-server-cs", HavenServerUrl, "auto", HavenApiKey, "haven-gateway", false);

        return null;
    }

    private async Task<(bool Reachable, bool IsHavenCpp, string EngineName, string? HardwareBackend)> ProbeHavenHealthAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(2500);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/health");
            if (!string.IsNullOrWhiteSpace(HavenApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HavenApiKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                var body = (await resp.Content.ReadAsStringAsync(cts.Token)).TrimStart();
                if (!body.StartsWith('{'))
                    return (false, false, "standby", null);

                var isHaven = false;
                var engineName = "haven-cpp";
                string? hwBackend = null;

                try
                {
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("engine", out var eProp) && eProp.ValueKind == JsonValueKind.String)
                    {
                        var eng = eProp.GetString() ?? "";
                        if (eng.Contains("haven", StringComparison.OrdinalIgnoreCase))
                        {
                            isHaven = true;
                            engineName = eng;
                        }
                        else if (!string.IsNullOrWhiteSpace(eng))
                        {
                            engineName = eng;
                        }
                    }
                    if (doc.RootElement.TryGetProperty("status", out var sProp) && sProp.ValueKind == JsonValueKind.String &&
                        (sProp.GetString()?.Contains("sovereign", StringComparison.OrdinalIgnoreCase) ?? false))
                    {
                        isHaven = true;
                    }
                    if (doc.RootElement.TryGetProperty("backend", out var bProp) && bProp.ValueKind == JsonValueKind.String)
                        hwBackend = bProp.GetString();
                }
                catch
                {
                    return (false, false, "standby", null);
                }

                return (true, isHaven, engineName, hwBackend);
            }
        }
        catch { }

        // Fallback probe on /v1/models (must return valid JSON)
        if (await ProbeJsonHealthUrlAsync($"{baseUrl}/v1/models", ct))
            return (true, false, "openai-local", null);

        return (false, false, "standby", null);
    }

    private async Task<bool> ProbeJsonHealthUrlAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(2500);
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(HavenApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HavenApiKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return false;
            var body = (await resp.Content.ReadAsStringAsync(cts.Token)).TrimStart();
            return body.StartsWith('{') || body.StartsWith('[');
        }
        catch
        {
            return false;
        }
    }

    private async Task<(List<BackendModelEntry> Models, string? ActiveModelName)> FetchLiveBackendModelsAsync(ActiveBackend backend, CancellationToken ct)
    {
        var list = new List<BackendModelEntry>();
        string? activeModelName = null;
        string? firstModelFallback = null;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1800);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{backend.BaseUrl}/v1/models");
            if (!string.IsNullOrWhiteSpace(backend.AuthKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", backend.AuthKey);
            using var resp = await _probeHttp.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return (list, null);

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    var id = item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                        ? idProp.GetString() ?? ""
                        : "";
                    var filename = item.TryGetProperty("filename", out var fnProp) && fnProp.ValueKind == JsonValueKind.String
                        ? fnProp.GetString() ?? ""
                        : "";
                    if (string.IsNullOrWhiteSpace(filename) && !string.IsNullOrWhiteSpace(id))
                        filename = id.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? id : $"{id}.gguf";
                    if (string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(filename))
                        id = Path.GetFileNameWithoutExtension(filename);

                    long sizeBytes = 0;
                    if (item.TryGetProperty("size_bytes", out var szProp) && szProp.ValueKind == JsonValueKind.Number)
                        szProp.TryGetInt64(out sizeBytes);

                    var isActive = item.TryGetProperty("active", out var actProp) && actProp.ValueKind == JsonValueKind.True;

                    if (string.IsNullOrWhiteSpace(firstModelFallback) && !string.IsNullOrWhiteSpace(filename))
                        firstModelFallback = filename;

                    if (isActive && string.IsNullOrWhiteSpace(activeModelName))
                        activeModelName = !string.IsNullOrWhiteSpace(filename) ? filename : id;

                    if (!string.IsNullOrWhiteSpace(filename))
                    {
                        list.Add(new BackendModelEntry(id, filename, sizeBytes, isActive, $"Live ({backend.Engine})"));
                    }
                }
            }
        }
        catch { }

        return (list, activeModelName ?? firstModelFallback);
    }

    private static HttpRequestMessage CreateJsonPost(string url, object payload, string? authKey)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(authKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authKey);
        return req;
    }

    private static List<object> BuildMessages(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        DepthInjection? depthInjection = null)
    {
        var list = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            list.Add(new { role = "system", content = systemPrompt });

        var turns = new List<object>();
        if (history != null)
        {
            foreach (var h in history)
            {
                var role = string.Equals(h.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
                if (!string.IsNullOrWhiteSpace(h.Content))
                    turns.Add(new { role, content = h.Content });
            }
        }
        turns.Add(new { role = "user", content = userPrompt });

        // Splice Author's Note / Character Guidance at DepthFromEnd turns before the end so local GGUFs obey it strongly
        if (depthInjection != null && !string.IsNullOrWhiteSpace(depthInjection.Content))
        {
            int depth = Math.Clamp(depthInjection.DepthFromEnd, 0, turns.Count);
            int insertAt = Math.Clamp(turns.Count - depth, 0, turns.Count);
            turns.Insert(insertAt, new { role = "system", content = depthInjection.Content });
        }

        list.AddRange(turns);
        return list;
    }

    private static Dictionary<string, object> BuildChatPayload(
        ActiveBackend backend,
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        SamplingOptions sampling,
        bool stream,
        DepthInjection? depthInjection = null)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = backend.ModelHint,
            ["messages"] = BuildMessages(systemPrompt, userPrompt, history, depthInjection),
            ["temperature"] = Math.Clamp(sampling.Temperature, 0.0, 2.5),
            ["top_p"] = Math.Clamp(sampling.TopP, 0.01, 1.0),
            ["min_p"] = Math.Clamp(sampling.MinP, 0.0, 1.0),
            ["repetition_penalty"] = Math.Clamp(sampling.RepetitionPenalty, 0.8, 2.0),
            ["stream"] = stream
        };

        if (sampling.MaxTokens > 0)
            payload["max_tokens"] = Math.Clamp(sampling.MaxTokens, 32, 8192);

        if (sampling.DryMultiplier > 0.0)
        {
            payload["dry_multiplier"] = Math.Clamp(sampling.DryMultiplier, 0.0, 4.0);
            payload["dry_base"] = Math.Clamp(sampling.DryBase, 1.0, 4.0);
            payload["dry_allowed_length"] = Math.Clamp(sampling.DryAllowedLength, 1, 32);
            payload["dry_penalty_last_n"] = Math.Clamp(sampling.DryPenaltyLastN, 16, 4096);
        }

        return payload;
    }

    private async Task<string?> TryOpenAiChatAsync(
        ActiveBackend backend,
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        SamplingOptions sampling,
        DepthInjection? depthInjection,
        CancellationToken ct)
    {
        try
        {
            var payload = BuildChatPayload(backend, systemPrompt, userPrompt, history, sampling, stream: false, depthInjection);
            using var req = CreateJsonPost($"{backend.BaseUrl}/v1/chat/completions", payload, backend.AuthKey);
            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            var body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var contentProp))
            {
                return contentProp.GetString();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"[sanctuary-ai] /v1/chat/completions error ({backend.Engine}): {ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// Cleans internal reasoning blocks and stray control tokens without ever clipping valid prose,
    /// [SELFIE: ...] / [REMEMBER: ...] tags, markdown, or expressive endings.
    /// </summary>
    public static string CleanSanctuaryReply(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        string result = text;

        var channelIdx = result.IndexOf("<channel|>", StringComparison.Ordinal);
        if (channelIdx >= 0)
            result = result[(channelIdx + "<channel|>".Length)..];

        var thinkEnd = result.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (thinkEnd >= 0)
            result = result[(thinkEnd + "</think>".Length)..];

        foreach (var stopTok in new[] { "<end_of_turn>", "<|im_end|>", "<|eot_id|>", "<eos>", "</s>" })
        {
            var idx = result.IndexOf(stopTok, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                result = result[..idx];
        }

        return result.Trim();
    }

    public string? FindHavenCppBinary()
    {
        var configured = _config.GetValue<string>("Sanctuary:InferenceBinaryPath");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var binNames = OperatingSystem.IsWindows()
            ? new[] { "haven-server.exe", "haven-cpp.exe" }
            : new[] { "haven-server", "haven-cpp" };

        var searchDirs = new[]
        {
            Path.Combine(userProfile, "HavenSuite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Suite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Server", "bin"),
            Path.Combine(localAppData, "Programs", "haven-cpp"),
            Path.Combine(userProfile, "source", "haven-cpp", "build", "Release"),
            Path.Combine(userProfile, "source", "haven-cpp", "build"),
            Path.Combine(userProfile, "source", "haven-cpp"),
            Path.Combine(userProfile, "haven-cpp"),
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

    private string? FindGgufModel()
    {
        var priorityModels = new[]
        {
            "haven-chat-v5.5-g45-turbo.gguf",
            "haven-chat-v5.0.gguf",
            "gemma4.5-e4b-iq4xs-mmproj.gguf",
            "gemma-4.5-turbo.gguf",
            "haven-chat-v4.0.gguf"
        };

        foreach (var dir in GetModelSearchDirectories())
        {
            if (!Directory.Exists(dir)) continue;

            foreach (var pri in priorityModels)
            {
                var target = Path.Combine(dir, pri);
                if (File.Exists(target)) return target;
            }

            try
            {
                var files = Directory.GetFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly)
                    .Where(f => !Path.GetFileName(f).StartsWith("mmproj-", StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (files.Length > 0) return files[0];
            }
            catch { }
        }

        return null;
    }

    public void Stop()
    {
        try
        {
            if (_sidecarProcess != null && !_sidecarProcess.HasExited)
            {
                _sidecarProcess.Kill(entireProcessTree: true);
                _sidecarProcess.Dispose();
            }
            _sidecarProcess = null;
        }
        catch { }
    }
}
