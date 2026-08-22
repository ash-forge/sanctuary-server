using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public class LocalInferenceEngine
{
    private Process? _llamaProcess;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(300) };
    public string Host { get; }
    public int Port { get; }
    public int FallbackPort { get; } = 11436;

    public LocalInferenceEngine(Microsoft.Extensions.Configuration.IConfiguration config)
    {
        Host = config.GetValue<string>("Sanctuary:LlamaServerHost") 
            ?? config.GetValue<string>("Sanctuary:ServerHost") 
            ?? "127.0.0.1";
        Port = config.GetValue<int>("Sanctuary:LlamaServerPort", 11438);
    }

    public async Task StartAsync()
    {
        if (await IsHealthyAsync(Port) || await IsHealthyAsync(FallbackPort))
        {
            Console.WriteLine($"[sanctuary-ai] Active llama-server detected on port {Port} or {FallbackPort}.");
            return;
        }

        var llamaExe = FindLlamaExe();
        var modelPath = FindGgufModel();

        if (llamaExe == null || modelPath == null)
        {
            Console.WriteLine("[sanctuary-ai] Notice: llama-server binary or model GGUF not found. Standby mode.");
            return;
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var webPublicDir = Path.Combine(userProfile, @"source\llama.cpp\tools\server\public");
        var staticPathArg = Directory.Exists(webPublicDir) ? $"--path \"{webPublicDir}\"" : "";

        var psi = new ProcessStartInfo
        {
            FileName = llamaExe,
            Arguments = $"--model \"{modelPath}\" {staticPathArg} --port {Port} --host {Host} --threads 10 -c 0 -n -1 -ngl 99",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        _llamaProcess = new Process { StartInfo = psi };
        _llamaProcess.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine($"[llama-sanctuary] {e.Data}"); };
        _llamaProcess.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.Error.WriteLine($"[llama-sanctuary] {e.Data}"); };

        try
        {
            _llamaProcess.Start();
            _llamaProcess.BeginOutputReadLine();
            _llamaProcess.BeginErrorReadLine();
            Console.WriteLine($"[sanctuary-ai] Started llama-server process (PID: {_llamaProcess.Id}) on {Host}:{Port}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-ai] Failed to launch llama-server: {ex.Message}");
        }
    }

    public async Task<bool> IsHealthyAsync(int targetPort = 11438)
    {
        var hosts = new[] { Host, "127.0.0.1" };
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1500);
                var resp = await _http.GetAsync($"http://{h}:{targetPort}/health", cts.Token);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch { }
        }
        return false;
    }

    private async Task<string> GetActiveHostAsync(int port)
    {
        var hosts = new[] { Host, "127.0.0.1" };
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1000);
                var resp = await _http.GetAsync($"http://{h}:{port}/health", cts.Token);
                if (resp.IsSuccessStatusCode) return h;
            }
            catch { }
        }
        return Host;
    }

    public async Task<bool> WaitForHealthyEndpointAsync(int maxWaitSeconds = 12)
    {
        var startTime = DateTime.UtcNow;
        while ((DateTime.UtcNow - startTime).TotalSeconds < maxWaitSeconds)
        {
            if (await IsHealthyAsync(Port) || await IsHealthyAsync(FallbackPort)) return true;
            await Task.Delay(500);
        }
        return false;
    }

    public async Task<string> GenerateResponseAsync(string systemPrompt, string userPrompt, List<Models.ChatMessageRecord>? history = null)
    {
        // 1. Wait for server readiness if currently starting up
        if (!await IsHealthyAsync(Port) && !await IsHealthyAsync(FallbackPort))
        {
            Console.WriteLine("[sanctuary-ai] Waiting for local LLM server endpoint to become healthy...");
            await WaitForHealthyEndpointAsync(6);
        }

        // 2. Try primary port (11438), then fallback port (11436)
        int[] targetPorts = new[] { Port, FallbackPort };

        foreach (var p in targetPorts)
        {
            if (!await IsHealthyAsync(p)) continue;
            var activeHost = await GetActiveHostAsync(p);

            try
            {
                // Primary: Fast native /completion endpoint with ChatML/Gemma formatting
                var compUrl = $"http://{activeHost}:{p}/completion";
                var promptSb = new StringBuilder();
                promptSb.Append($"<start_of_turn>system\n{systemPrompt}<end_of_turn>\n");
                if (history != null && history.Count > 0)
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
                    n_predict = -1, // Unlimited token generation (generates naturally until EOS)
                    temperature = 0.85,
                    top_p = 0.95,
                    min_p = 0.05,
                    presence_penalty = 0.25,
                    frequency_penalty = 0.20,
                    repeat_penalty = 1.12,
                    stop = new[] { "<end_of_turn>", "<eos>", "<start_of_turn>", "<|im_end|>", "User:", "Human:" }
                };

                var compJson = JsonSerializer.Serialize(compPayload);
                using var compContent = new StringContent(compJson, Encoding.UTF8, "application/json");
                using var compResp = await _http.PostAsync(compUrl, compContent);
                if (compResp.IsSuccessStatusCode)
                {
                    var compResStr = await compResp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(compResStr);
                    if (doc.RootElement.TryGetProperty("content", out var cProp))
                    {
                        var compReply = cProp.GetString();
                        if (!string.IsNullOrWhiteSpace(compReply))
                        {
                            return CleanSanctuaryReply(compReply);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[sanctuary-ai] Error querying llama-server on port {p}: {ex.Message}");
            }
        }

        return "I'm right here with you. (Offline standby)";
    }

    private static string CleanSanctuaryReply(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        string result = text;
        if (result.Contains("<channel|>"))
        {
            result = result.Substring(result.IndexOf("<channel|>") + "<channel|>".Length);
        }
        if (result.Contains("<|channel>thought"))
        {
            var idx = result.IndexOf("<channel|>");
            if (idx >= 0) result = result.Substring(idx + 10);
        }
        result = result.Trim();

        // Safety: If the generation was cut off mid-sentence, trim back to the last complete sentence/action
        if (!string.IsNullOrWhiteSpace(result))
        {
            var lastPunct = result.LastIndexOfAny(new[] { '.', '!', '?', '"', '*', '”', '…', ')' });
            if (lastPunct > 0 && lastPunct < result.Length - 1)
            {
                var trailing = result.Substring(lastPunct + 1).Trim();
                if (!trailing.EndsWith('.') && !trailing.EndsWith('!') && !trailing.EndsWith('?'))
                {
                    result = result.Substring(0, lastPunct + 1).Trim();
                }
            }
        }

        return result;
    }

    private string? FindLlamaExe()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
            Path.Combine(userProfile, @"gemma4-turbo-family\llama-cpp\llama-server.exe"),
            Path.Combine(localAppData, @"Programs\Ollama\lib\ollama\llama-server.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "llama-server.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "llama-server.exe"),
            "./llama-server.exe",
            "./bin/llama-server.exe"
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private string? FindGgufModel()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var searchDirs = new[]
        {
            Path.Combine(userProfile, "gemma4-turbo-family"),
            Path.Combine(userProfile, "models"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models"),
            "./models",
            "."
        };

        var priorityModels = new[]
        {
            "haven-chat-v5.0.gguf",
            "haven-chat-v4.0.gguf",
            "haven-chat-v3.0.3.gguf",
            "haven-chat-v3.0.gguf",
            "universal-gemma-v4.0.gguf"
        };

        foreach (var dir in searchDirs)
        {
            if (!Directory.Exists(dir)) continue;

            foreach (var pri in priorityModels)
            {
                var target = Path.Combine(dir, pri);
                if (File.Exists(target)) return target;
            }

            var files = Directory.GetFiles(dir, "*.gguf");
            if (files.Length > 0) return files[0];
        }

        return null;
    }

    public void Stop()
    {
        try { _llamaProcess?.Kill(); } catch {}
    }
}
