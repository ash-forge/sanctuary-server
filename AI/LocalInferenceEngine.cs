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
    string? ActiveModel);

public class LocalInferenceEngine
{
    private Process? _llamaProcess;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(300) };
    private readonly HttpClient _probeHttp = new() { Timeout = TimeSpan.FromMilliseconds(1500) };
    private readonly IConfiguration _config;

    public string Host { get; }
    public int Port { get; }
    public int HavenCppPort { get; }
    public string HavenCppUrl { get; }
    public string HavenServerUrl { get; }
    public string? HavenApiKey { get; }
    public string? ActiveModelPath { get; private set; }
    public string ActiveEngineName { get; private set; } = "standby";

    public LocalInferenceEngine(IConfiguration config)
    {
        _config = config;
        Host = config.GetValue<string>("Sanctuary:LlamaServerHost")
            ?? config.GetValue<string>("Sanctuary:ServerHost")
            ?? "127.0.0.1";
        Port = config.GetValue<int>("Sanctuary:LlamaServerPort", 11438);
        HavenCppPort = config.GetValue<int>("Sanctuary:HavenCppPort", 11436);
        HavenCppUrl = (config.GetValue<string>("Sanctuary:HavenCppUrl") ?? $"http://127.0.0.1:{HavenCppPort}").TrimEnd('/');
        HavenServerUrl = (config.GetValue<string>("Sanctuary:HavenServerUrl") ?? "http://127.0.0.1:18799").TrimEnd('/');
        HavenApiKey = config.GetValue<string>("Sanctuary:HavenApiKey");
        ActiveModelPath = config.GetValue<string>("Sanctuary:LlamaModelPath");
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

        var exePath = FindInferenceBinary();
        var modelPath = !string.IsNullOrWhiteSpace(ActiveModelPath) && File.Exists(ActiveModelPath)
            ? ActiveModelPath
            : FindGgufModel();

        if (exePath == null || modelPath == null)
        {
            Console.WriteLine("[sanctuary-ai] Notice: No active haven-cpp/llama-server endpoint or local GGUF found. Standby mode.");
            return;
        }

        ActiveModelPath = modelPath;
        var bindHost = string.IsNullOrWhiteSpace(Host) ? "127.0.0.1" : Host;

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("--model");
        psi.ArgumentList.Add(modelPath);
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(Port.ToString());
        psi.ArgumentList.Add("--host");
        psi.ArgumentList.Add(bindHost);
        psi.ArgumentList.Add("--threads");
        psi.ArgumentList.Add(Math.Max(2, HardwareProfiler.RecommendedCpuThreads).ToString());
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("0");
        psi.ArgumentList.Add("-n");
        psi.ArgumentList.Add("-1");
        psi.ArgumentList.Add("-ngl");
        psi.ArgumentList.Add("99");

        _llamaProcess = new Process { StartInfo = psi };
        _llamaProcess.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine($"[sanctuary-llm] {e.Data}"); };
        _llamaProcess.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.Error.WriteLine($"[sanctuary-llm] {e.Data}"); };

        try
        {
            _llamaProcess.Start();
            _llamaProcess.BeginOutputReadLine();
            _llamaProcess.BeginErrorReadLine();
            ActiveEngineName = Path.GetFileNameWithoutExtension(exePath);
            Console.WriteLine($"[sanctuary-ai] Launched {ActiveEngineName} (PID: {_llamaProcess.Id}) on {bindHost}:{Port} with '{Path.GetFileName(modelPath)}'");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-ai] Failed to launch local LLM runtime: {ex.Message}");
        }
    }

    public async Task<bool> SwitchModelAsync(string modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            return false;

        Stop();
        await Task.Delay(600);
        await StartAsync(modelPath);
        return await WaitForHealthyEndpointAsync(12);
    }

    public async Task<bool> IsHealthyAsync(int? targetPort = null)
    {
        if (targetPort.HasValue)
            return await ProbeHealthUrlAsync($"http://127.0.0.1:{targetPort.Value}/health")
                || (Host != "127.0.0.1" && await ProbeHealthUrlAsync($"http://{Host}:{targetPort.Value}/health"));

        return await ResolveActiveBackendAsync() != null;
    }

    public async Task<LlmDiagnostics> GetDiagnosticsAsync()
    {
        var active = await ResolveActiveBackendAsync();
        if (active == null)
        {
            return new LlmDiagnostics(false, "offline_standby", "none", ActiveModelPath != null ? Path.GetFileName(ActiveModelPath) : null);
        }

        ActiveEngineName = active.Value.Engine;
        var modelName = await TryFetchActiveModelNameAsync(active.Value.BaseUrl)
            ?? (ActiveModelPath != null ? Path.GetFileName(ActiveModelPath) : null);

        return new LlmDiagnostics(true, active.Value.Engine, active.Value.BaseUrl, modelName);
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

    public async Task<string> GenerateResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history = null,
        double temperature = 0.85,
        double topP = 0.95,
        CancellationToken ct = default)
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

        // 1. Primary: Modern OpenAI-compatible /v1/chat/completions (works with haven-cpp, haven-server-cs, llama-server)
        var openAiReply = await TryOpenAiChatAsync(backend.Value, systemPrompt, userPrompt, history, temperature, topP, ct);
        if (!string.IsNullOrWhiteSpace(openAiReply))
            return CleanSanctuaryReply(openAiReply);

        // 2. Fallback: Legacy llama.cpp /completion endpoint
        var legacyReply = await TryLegacyCompletionAsync(backend.Value.BaseUrl, systemPrompt, userPrompt, history, temperature, topP, ct);
        if (!string.IsNullOrWhiteSpace(legacyReply))
            return CleanSanctuaryReply(legacyReply);

        return "I'm right here with you. (Offline standby)";
    }

    public async Task<string> StreamResponseAsync(
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        Func<string, Task> onToken,
        double temperature = 0.85,
        double topP = 0.95,
        CancellationToken ct = default)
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
            var messages = BuildMessages(systemPrompt, userPrompt, history);
            var payload = new
            {
                model = backend.Value.ModelHint,
                messages,
                temperature,
                top_p = topP,
                stream = true
            };

            using var req = CreateJsonPost($"{backend.Value.BaseUrl}/v1/chat/completions", payload, backend.Value.NeedsHavenAuth);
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
                        continue;
                    }
                    if (inThoughtBlock)
                    {
                        var endChannel = delta.IndexOf("<channel|>", StringComparison.Ordinal);
                        var endThink = delta.IndexOf("</think>", StringComparison.Ordinal);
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
        var fullReply = await GenerateResponseAsync(systemPrompt, userPrompt, history, temperature, topP, ct);
        await onToken(fullReply);
        return fullReply;
    }

    private readonly record struct ActiveBackend(string Engine, string BaseUrl, string ModelHint, bool NeedsHavenAuth);

    private async Task<ActiveBackend?> ResolveActiveBackendAsync(CancellationToken ct = default)
    {
        // Priority 1: Local haven-cpp (default :11436) — fastest bare-metal sovereign runtime
        if (await ProbeHealthUrlAsync($"{HavenCppUrl}/health", ct) || await ProbeHealthUrlAsync($"{HavenCppUrl}/v1/models", ct))
            return new ActiveBackend("haven-cpp", HavenCppUrl, "default", false);

        // Priority 2: Dedicated Sanctuary llama-server sidecar (default :11438)
        var localSidecar = $"http://127.0.0.1:{Port}";
        if (await ProbeHealthUrlAsync($"{localSidecar}/health", ct))
            return new ActiveBackend("llama-server", localSidecar, "default", false);

        if (!string.Equals(Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            var hostSidecar = $"http://{Host}:{Port}";
            if (await ProbeHealthUrlAsync($"{hostSidecar}/health", ct))
                return new ActiveBackend("llama-server", hostSidecar, "default", false);
        }

        // Priority 3: Local Haven Server CS control plane (:18799) OpenAI gateway
        if (await ProbeHealthUrlAsync($"{HavenServerUrl}/api/health", ct))
            return new ActiveBackend("haven-server-cs", HavenServerUrl, "auto", true);

        return null;
    }

    private async Task<bool> ProbeHealthUrlAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1200);
            using var resp = await _probeHttp.GetAsync(url, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private async Task<string?> TryFetchActiveModelNameAsync(string baseUrl)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/v1/models");
            if (!string.IsNullOrWhiteSpace(HavenApiKey))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HavenApiKey);
            using var resp = await _probeHttp.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("data", out var data) &&
                data.ValueKind == JsonValueKind.Array &&
                data.GetArrayLength() > 0 &&
                data[0].TryGetProperty("id", out var idProp))
            {
                return idProp.GetString();
            }
        }
        catch { }
        return null;
    }

    private HttpRequestMessage CreateJsonPost(string url, object payload, bool includeHavenAuth)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        if (includeHavenAuth && !string.IsNullOrWhiteSpace(HavenApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HavenApiKey);
        return req;
    }

    private static List<object> BuildMessages(string systemPrompt, string userPrompt, List<Models.ChatMessageRecord>? history)
    {
        var list = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };
        if (history != null)
        {
            foreach (var h in history)
            {
                var role = string.Equals(h.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user";
                if (!string.IsNullOrWhiteSpace(h.Content))
                    list.Add(new { role, content = h.Content });
            }
        }
        list.Add(new { role = "user", content = userPrompt });
        return list;
    }

    private async Task<string?> TryOpenAiChatAsync(
        ActiveBackend backend,
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        double temperature,
        double topP,
        CancellationToken ct)
    {
        try
        {
            var payload = new
            {
                model = backend.ModelHint,
                messages = BuildMessages(systemPrompt, userPrompt, history),
                temperature,
                top_p = topP,
                stream = false
            };

            using var req = CreateJsonPost($"{backend.BaseUrl}/v1/chat/completions", payload, backend.NeedsHavenAuth);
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

    private async Task<string?> TryLegacyCompletionAsync(
        string baseUrl,
        string systemPrompt,
        string userPrompt,
        List<Models.ChatMessageRecord>? history,
        double temperature,
        double topP,
        CancellationToken ct)
    {
        try
        {
            var promptSb = new StringBuilder();
            promptSb.Append($"<start_of_turn>system\n{systemPrompt}<end_of_turn>\n");
            if (history != null)
            {
                foreach (var h in history)
                {
                    var tag = h.Role == "assistant" ? "model" : "user";
                    promptSb.Append($"<start_of_turn>{tag}\n{h.Content}<end_of_turn>\n");
                }
            }
            promptSb.Append($"<start_of_turn>user\n{userPrompt}<end_of_turn>\n<start_of_turn>model\n");

            var compPayload = new
            {
                prompt = promptSb.ToString(),
                n_predict = -1,
                temperature,
                top_p = topP,
                min_p = 0.05,
                presence_penalty = 0.25,
                frequency_penalty = 0.20,
                repeat_penalty = 1.12,
                stop = new[] { "<end_of_turn>", "<eos>", "<start_of_turn>", "<|im_end|>", "User:", "Human:" }
            };

            using var content = new StringContent(JsonSerializer.Serialize(compPayload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{baseUrl}/completion", content, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.TryGetProperty("content", out var cProp))
                return cProp.GetString();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"[sanctuary-ai] /completion error ({baseUrl}): {ex.Message}");
        }
        return null;
    }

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

        result = result.Trim();

        // If generation cut off mid-sentence, trim cleanly back to the last complete punctuation
        if (!string.IsNullOrWhiteSpace(result))
        {
            var lastPunct = result.LastIndexOfAny(new[] { '.', '!', '?', '"', '*', '”', '…', ')' });
            if (lastPunct > 0 && lastPunct < result.Length - 1)
            {
                var trailing = result[(lastPunct + 1)..].Trim();
                if (!trailing.EndsWith('.') && !trailing.EndsWith('!') && !trailing.EndsWith('?'))
                    result = result[..(lastPunct + 1)].Trim();
            }
        }

        return result;
    }

    private string? FindInferenceBinary()
    {
        var configured = _config.GetValue<string>("Sanctuary:InferenceBinaryPath");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
            Path.Combine(userProfile, "HavenSuite", "bin", "haven-cpp.exe"),
            Path.Combine(userProfile, "HavenSuite", "bin", "llama-server.exe"),
            Path.Combine(userProfile, "gemma4-turbo-family", "llama-cpp", "llama-server.exe"),
            Path.Combine(localAppData, "Programs", "Ollama", "lib", "ollama", "llama-server.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "haven-cpp.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "llama-server.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "llama-server.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private string? FindGgufModel()
    {
        var priorityModels = new[]
        {
            "haven-chat-v5.0.gguf",
            "gemma-4.5-turbo.gguf",
            "haven-chat-v4.0.gguf",
            "haven-chat-v3.0.3.gguf",
            "universal-gemma-v4.0.gguf"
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
                var files = Directory.GetFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly);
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
            if (_llamaProcess != null && !_llamaProcess.HasExited)
            {
                _llamaProcess.Kill(entireProcessTree: true);
                _llamaProcess.Dispose();
            }
            _llamaProcess = null;
        }
        catch { }
    }
}
