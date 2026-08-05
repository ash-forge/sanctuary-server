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
    private readonly HttpClient _http = new();
    public int Port { get; } = 11438;

    public async Task StartAsync()
    {
        if (await IsHealthyAsync()) return;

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
            Arguments = $"--model \"{modelPath}\" --port {Port} --host 127.0.0.1 -ngl 0 --threads 4 -c 4096 --reasoning off --reasoning-budget 0",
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

    public async Task<bool> IsHealthyAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(1500);
            var resp = await _http.GetAsync($"http://127.0.0.1:{Port}/health", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<string> GenerateResponseAsync(string systemPrompt, string userPrompt)
    {
        var url = $"http://127.0.0.1:{Port}/v1/chat/completions";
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
        resp.EnsureSuccessStatusCode();

        var resStr = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(resStr);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private string? FindLlamaExe()
    {
        var defaultPath = @"C:\Users\admin\AppData\Local\Programs\Ollama\lib\ollama\llama-server.exe";
        return File.Exists(defaultPath) ? defaultPath : null;
    }

    private string? FindGgufModel()
    {
        var dir = @"C:\Users\admin\gemma4-turbo-family";
        if (!Directory.Exists(dir)) return null;
        var p = Path.Combine(dir, "haven-chat-v3.0.3.gguf");
        if (File.Exists(p)) return p;
        var files = Directory.GetFiles(dir, "*.gguf");
        return files.Length > 0 ? files[0] : null;
    }

    public void Stop()
    {
        try { _llamaProcess?.Kill(); } catch {}
    }
}
