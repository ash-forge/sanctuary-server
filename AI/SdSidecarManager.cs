using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public class SdBaseModelInfo
{
    public string FileName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public string ModelType { get; set; } = "SD 1.5"; // SD 1.5, SDXL, Pony, etc.
    public bool IsActive { get; set; }
}

public class SdSidecarManager
{
    private Process? _sdProcess;
    private readonly HttpClient _http = new();
    public string Host { get; }
    public int SdPort { get; }
    public string ActiveModelFileName { get; private set; }

    public SdSidecarManager(Microsoft.Extensions.Configuration.IConfiguration config)
    {
        Host = config.GetValue<string>("Sanctuary:SdServerHost") 
            ?? config.GetValue<string>("Sanctuary:ServerHost") 
            ?? "127.0.0.1";
        SdPort = config.GetValue<int>("Sanctuary:SdServerPort", 7860);
        var modelSetting = config.GetValue<string>("Sanctuary:SdModelPath");
        ActiveModelFileName = !string.IsNullOrEmpty(modelSetting) ? Path.GetFileName(modelSetting) : "DreamShaper8_LCM_q8_0.gguf";
    }

    private string SdDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "stable-diffusion-cpp"
    );

    public List<SdBaseModelInfo> GetAvailableBaseModels()
    {
        var modelsDir = Path.Combine(SdDirectory, "models");
        var list = new List<SdBaseModelInfo>();
        if (!Directory.Exists(modelsDir)) return list;

        try
        {
            var files = Directory.GetFiles(modelsDir, "*.gguf", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(modelsDir, "*.safetensors", SearchOption.TopDirectoryOnly));

            foreach (var f in files)
            {
                var fi = new FileInfo(f);
                if (fi.Name.StartsWith("taesd", StringComparison.OrdinalIgnoreCase)) continue;

                var type = "SD 1.5 LCM";
                if (fi.Name.Contains("pony", StringComparison.OrdinalIgnoreCase)) type = "Pony Diffusion XL";
                else if (fi.Name.Contains("xl", StringComparison.OrdinalIgnoreCase)) type = "SDXL";
                else if (fi.Name.Contains("flux", StringComparison.OrdinalIgnoreCase)) type = "FLUX";

                list.Add(new SdBaseModelInfo
                {
                    FileName = fi.Name,
                    DisplayName = Path.GetFileNameWithoutExtension(fi.Name),
                    FileSizeBytes = fi.Length,
                    ModelType = type,
                    IsActive = fi.Name.Equals(ActiveModelFileName, StringComparison.OrdinalIgnoreCase)
                });
            }
        }
        catch { }

        return list;
    }

    public async Task StartAsync(string? modelFileName = null)
    {
        if (modelFileName != null) ActiveModelFileName = modelFileName;

        if (await IsHealthyAsync()) return;

        var execPath = Path.Combine(SdDirectory, "sd-server.exe");
        if (!File.Exists(execPath))
        {
            Console.WriteLine("[sanctuary-sd] Notice: sd-server.exe not found at " + execPath);
            return;
        }

        var modelPath = Path.Combine(SdDirectory, "models", ActiveModelFileName);
        if (!File.Exists(modelPath))
        {
            var fallback = GetAvailableBaseModels().FirstOrDefault()?.FileName ?? "DreamShaper8_LCM_q8_0.gguf";
            modelPath = Path.Combine(SdDirectory, "models", fallback);
            ActiveModelFileName = fallback;
        }

        var taesdPath = Path.Combine(SdDirectory, @"models\taesd.safetensors");
        var embdDir = Path.Combine(SdDirectory, @"models\embeddings");
        var loraDir = Path.Combine(SdDirectory, @"models\lora-models");

        var isPonyOrSdxl = ActiveModelFileName.Contains("pony", StringComparison.OrdinalIgnoreCase) || ActiveModelFileName.Contains("xl", StringComparison.OrdinalIgnoreCase);
        var samplerArgs = isPonyOrSdxl ? "--steps 20 --sampling-method euler_a --cfg-scale 7.0" : "--steps 8 --sampling-method lcm --cfg-scale 2.0";

        var threads = HardwareProfiler.RecommendedCpuThreads;
        var args = $"--model \"{modelPath}\" --taesd \"{taesdPath}\" --embd-dir \"{embdDir}\" --lora-model-dir \"{loraDir}\" --listen-ip {Host} --listen-port {SdPort} -t {threads} {samplerArgs}";

        var psi = new ProcessStartInfo
        {
            FileName = execPath,
            Arguments = args,
            WorkingDirectory = SdDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        try
        {
            _sdProcess = Process.Start(psi);
            Console.WriteLine($"[sanctuary-sd] Started sd-server.exe (PID: {_sdProcess?.Id}) on {Host}:{SdPort} with model '{ActiveModelFileName}'");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-sd] Failed to launch sd-server: {ex.Message}");
        }
    }

    public async Task<bool> SwitchBaseModelAsync(string modelFileName)
    {
        Console.WriteLine($"[sanctuary-sd] Hot-swapping base model to '{modelFileName}'...");
        Stop();
        await Task.Delay(1000);
        await StartAsync(modelFileName);

        for (int i = 0; i < 20; i++)
        {
            if (await IsHealthyAsync())
            {
                Console.WriteLine($"[sanctuary-sd] Base model '{modelFileName}' is now active and ready!");
                return true;
            }
            await Task.Delay(500);
        }

        return false;
    }

    public async Task<bool> IsHealthyAsync()
    {
        var hosts = new[] { Host, "127.0.0.1" };
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1500);
                var resp = await _http.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch { }
        }
        return false;
    }

    public void Stop()
    {
        try
        {
            if (_sdProcess != null && !_sdProcess.HasExited)
            {
                _sdProcess.Kill(true);
                _sdProcess.Dispose();
                _sdProcess = null;
            }
        }
        catch { }

        // Also clean up any lingering sd-server.exe instances
        try
        {
            foreach (var p in Process.GetProcessesByName("sd-server"))
            {
                try { p.Kill(); } catch { }
            }
        }
        catch { }
    }
}

