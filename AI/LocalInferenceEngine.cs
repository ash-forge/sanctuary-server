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
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(90) };
    public int Port { get; } = 11438;
    public int FallbackPort { get; } = 11436;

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

        var psi = new ProcessStartInfo
        {
            FileName = llamaExe,
            Arguments = $"--model \"{modelPath}\" --port {Port} --host 127.0.0.1 --threads 8 -c 4096 -ngl 99",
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
            Console.WriteLine($"[sanctuary-ai] Started llama-server process (PID: {_llamaProcess.Id}) on port {Port}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-ai] Failed to launch llama-server: {ex.Message}");
        }
    }

    public async Task<bool> IsHealthyAsync(int targetPort = 11438)
    {
        try
        {
            using var cts = new CancellationTokenSource(1500);
            var resp = await _http.GetAsync($"http://127.0.0.1:{targetPort}/health", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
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

    public async Task<string> GenerateResponseAsync(string systemPrompt, string userPrompt)
    {
        // 1. Wait for server readiness if currently starting up
        if (!await IsHealthyAsync(Port) && !await IsHealthyAsync(FallbackPort))
        {
            Console.WriteLine("[sanctuary-ai] Waiting for local LLM server endpoint to become healthy...");
            await WaitForHealthyEndpointAsync(8);
        }

        // 2. Try primary port (11438), then fallback port (11436)
        int[] targetPorts = new[] { Port, FallbackPort };

        foreach (var p in targetPorts)
        {
            if (!await IsHealthyAsync(p)) continue;

            try
            {
                var url = $"http://127.0.0.1:{p}/v1/chat/completions";
                var payload = new
                {
                    model = "sanctuary-model",
                    messages = new[]
                    {
                        new { role = "system", content = systemPrompt },
                        new { role = "user", content = userPrompt }
                    },
                    temperature = 0.7,
                    max_tokens = 400
                };

                var json = JsonSerializer.Serialize(payload);
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var resp = await _http.PostAsync(url, content);
                if (resp.IsSuccessStatusCode)
                {
                    var resStr = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(resStr);
                    var reply = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
                    if (!string.IsNullOrWhiteSpace(reply))
                    {
                        return CleanSanctuaryReply(reply);
                    }
                }

                // Fallback to raw /completion endpoint for custom Gemma format
                var compUrl = $"http://127.0.0.1:{p}/completion";
                var compPayload = new
                {
                    prompt = $"<start_of_turn>system\n{systemPrompt}<end_of_turn>\n<start_of_turn>user\n{userPrompt}<end_of_turn>\n<start_of_turn>model\n",
                    n_predict = 400,
                    temperature = 0.7,
                    stop = new[] { "<end_of_turn>", "<eos>", "<start_of_turn>" }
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
                Console.WriteLine($"[sanctuary-ai] Local inference attempt on port {p} failed: {ex.Message}");
            }
        }

        // 3. Resilient Fallback (Prevents Kestrel HTTP 500 crash)
        Console.WriteLine("[sanctuary-ai] Standby mode: returning local sovereign fallback response.");
        return "I'm right here with you, John. My local neural brain is warming up on the Deep Horizon node.";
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
        return result.Trim();
    }

    private string? FindLlamaExe()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = new[]
        {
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

        foreach (var dir in searchDirs)
        {
            if (!Directory.Exists(dir)) continue;
            var target = Path.Combine(dir, "haven-chat-v3.0.3.gguf");
            if (File.Exists(target)) return target;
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
