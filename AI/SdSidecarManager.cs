using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public class SdSidecarManager
{
    private Process? _sdProcess;
    private readonly HttpClient _http = new();
    public int SdPort { get; } = 7860;

    public async Task StartAsync()
    {
        if (await IsHealthyAsync()) return;

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var sdDir = Path.Combine(userHome, "stable-diffusion-cpp");
        var execPath = Path.Combine(sdDir, "sd-server.exe");

        if (!File.Exists(execPath))
        {
            Console.WriteLine("[sanctuary-sd] Notice: sd-server.exe not found at " + execPath);
            return;
        }

        var modelPath = Path.Combine(sdDir, @"models\DreamShaper8_LCM_q8_0.gguf");
        var taesdPath = Path.Combine(sdDir, @"models\taesd.safetensors");
        var embdDir = Path.Combine(sdDir, @"models\embeddings");
        var loraDir = Path.Combine(sdDir, @"models\lora-models");

        var threads = HardwareProfiler.RecommendedCpuThreads;
        var args = $"--model \"{modelPath}\" --taesd \"{taesdPath}\" --embd-dir \"{embdDir}\" --lora-model-dir \"{loraDir}\" --listen-ip 127.0.0.1 --listen-port {SdPort} -t {threads} --steps 8 --sampling-method lcm --cfg-scale 2.0";

        var psi = new ProcessStartInfo
        {
            FileName = execPath,
            Arguments = args,
            WorkingDirectory = sdDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        try
        {
            _sdProcess = Process.Start(psi);
            Console.WriteLine($"[sanctuary-sd] Started sd-server.exe sidecar process (PID: {_sdProcess?.Id}) on port {SdPort}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-sd] Failed to launch sd-server: {ex.Message}");
        }
    }

    public async Task<bool> IsHealthyAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(1500);
            var resp = await _http.GetAsync($"http://127.0.0.1:{SdPort}/sdapi/v1/sd-models", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public void Stop()
    {
        try { _sdProcess?.Kill(true); } catch {}
    }
}
