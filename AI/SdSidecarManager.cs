using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace SanctuaryServer.AI;

public class SdBaseModelInfo
{
    public string FileName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public string ModelType { get; set; } = "SD 1.5";
    public string Source { get; set; } = "Local";
    public bool IsActive { get; set; }
}

public class SdSidecarManager
{
    private Process? _sdProcess;
    private Process? _onDemandHavenDiffProcess;
    private readonly SemaphoreSlim _launchGate = new(1, 1);
    private readonly IConfiguration _config;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(2) };
    public string Host { get; }
    public int SdPort { get; }
    public int HavenDiffusionPort { get; }
    public string HavenDiffusionUrl { get; }
    public string ActiveModelFileName { get; private set; }
    public string ActiveEngine { get; private set; } = "standby";
    public bool IsManagedProcessRunning => IsProcessAlive(_onDemandHavenDiffProcess) || IsProcessAlive(_sdProcess);

    private static bool IsProcessAlive(Process? p)
    {
        if (p == null) return false;
        try { return !p.HasExited; } catch { return false; }
    }

    public SdSidecarManager(IConfiguration config)
    {
        _config = config;
        Host = config.GetValue<string>("Sanctuary:SdServerHost")
            ?? config.GetValue<string>("Sanctuary:ServerHost")
            ?? "127.0.0.1";
        SdPort = config.GetValue<int>("Sanctuary:SdServerPort", 7860);
        HavenDiffusionPort = config.GetValue<int>("Sanctuary:HavenDiffusionPort", 1235);
        HavenDiffusionUrl = (config.GetValue<string>("Sanctuary:HavenDiffusionUrl") ?? $"http://127.0.0.1:{HavenDiffusionPort}").TrimEnd('/');
        var modelSetting = config.GetValue<string>("Sanctuary:SdModelPath");
        ActiveModelFileName = !string.IsNullOrEmpty(modelSetting) ? Path.GetFileName(modelSetting) : "DreamShaper8_LCM_q8_0.gguf";
    }

    private static string[] GetDiffusionModelDirectories()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Path.Combine(userProfile, "HavenSuite", "models", "diffusion"),
            Path.Combine(userProfile, "stable-diffusion-cpp", "models"),
            Path.GetFullPath(Path.Combine(".", "models", "diffusion"))
        };
    }

    private string SdDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "stable-diffusion-cpp"
    );

    public List<SdBaseModelInfo> GetAvailableBaseModels()
    {
        var list = new List<SdBaseModelInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var modelsDir in GetDiffusionModelDirectories())
        {
            if (!Directory.Exists(modelsDir)) continue;
            var source = modelsDir.Contains("HavenSuite", StringComparison.OrdinalIgnoreCase)
                ? "Ash Forge / HavenSuite"
                : "Local SD";

            try
            {
                var files = Directory.GetFiles(modelsDir, "*.gguf", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.GetFiles(modelsDir, "*.safetensors", SearchOption.TopDirectoryOnly));

                foreach (var f in files)
                {
                    var fi = new FileInfo(f);
                    if (fi.Name.StartsWith("taesd", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Add(fi.Name)) continue;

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
                        Source = source,
                        IsActive = fi.Name.Equals(ActiveModelFileName, StringComparison.OrdinalIgnoreCase)
                    });
                }
            }
            catch { }
        }

        return list;
    }

    public async Task<bool> IsHavenDiffusionHealthyAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(1200);
            using var resp = await _http.GetAsync($"{HavenDiffusionUrl}/health", cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                ActiveEngine = "haven-diff-server";
                return true;
            }
        }
        catch { }
        return false;
    }

    public async Task StartAsync(string? modelFileName = null)
    {
        if (modelFileName != null) ActiveModelFileName = Path.GetFileName(modelFileName);

        // Prefer already-running bare-metal ISO C++20 haven-diff-server (:1235)
        if (await IsHavenDiffusionHealthyAsync())
        {
            Console.WriteLine($"[sanctuary-sd] Connected to active sovereign haven-diff-server ({HavenDiffusionUrl}).");
            return;
        }

        if (await IsLegacySdHealthyAsync())
        {
            ActiveEngine = "sd-server";
            return;
        }

        var execPath = Path.Combine(SdDirectory, "sd-server.exe");
        if (!File.Exists(execPath))
        {
            Console.WriteLine("[sanctuary-sd] Notice: neither haven-diff-server (:1235) nor legacy sd-server.exe detected. Image engine in standby.");
            return;
        }

        var modelPath = ResolveModelFilePath(ActiveModelFileName);
        if (modelPath == null)
        {
            var fallback = GetAvailableBaseModels().FirstOrDefault()?.FileName;
            if (fallback != null)
            {
                ActiveModelFileName = fallback;
                modelPath = ResolveModelFilePath(fallback);
            }
        }
        if (modelPath == null) return;

        var taesdPath = Path.Combine(SdDirectory, "models", "taesd.safetensors");
        var embdDir = Path.Combine(SdDirectory, "models", "embeddings");
        var loraDir = LoraRegistry.GetPrimaryLoraDirectory();

        var isPonyOrSdxl = ActiveModelFileName.Contains("pony", StringComparison.OrdinalIgnoreCase)
                        || ActiveModelFileName.Contains("xl", StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            FileName = execPath,
            WorkingDirectory = SdDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--model");
        psi.ArgumentList.Add(modelPath);
        if (File.Exists(taesdPath))
        {
            psi.ArgumentList.Add("--taesd");
            psi.ArgumentList.Add(taesdPath);
        }
        if (Directory.Exists(embdDir))
        {
            psi.ArgumentList.Add("--embd-dir");
            psi.ArgumentList.Add(embdDir);
        }
        if (Directory.Exists(loraDir))
        {
            psi.ArgumentList.Add("--lora-model-dir");
            psi.ArgumentList.Add(loraDir);
        }
        psi.ArgumentList.Add("--listen-ip");
        psi.ArgumentList.Add(Host);
        psi.ArgumentList.Add("--listen-port");
        psi.ArgumentList.Add(SdPort.ToString());
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add(HardwareProfiler.RecommendedCpuThreads.ToString());
        psi.ArgumentList.Add("--steps");
        psi.ArgumentList.Add(isPonyOrSdxl ? "20" : "8");
        psi.ArgumentList.Add("--sampling-method");
        psi.ArgumentList.Add(isPonyOrSdxl ? "euler_a" : "lcm");
        psi.ArgumentList.Add("--cfg-scale");
        psi.ArgumentList.Add(isPonyOrSdxl ? "7.0" : "2.0");

        try
        {
            _sdProcess = Process.Start(psi);
            ActiveEngine = "sd-server";
            Console.WriteLine($"[sanctuary-sd] Started sd-server.exe (PID: {_sdProcess?.Id}) on {Host}:{SdPort} with '{ActiveModelFileName}'");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-sd] Failed to launch sd-server: {ex.Message}");
        }
    }

    public async Task<bool> SwitchBaseModelAsync(string modelFileName)
    {
        var safeName = Path.GetFileName(modelFileName);
        if (string.IsNullOrWhiteSpace(safeName)) return false;

        ActiveModelFileName = safeName;

        // If haven-diff-server is active, model selection is passed per-request (zero restart!)
        if (await IsHavenDiffusionHealthyAsync())
        {
            Console.WriteLine($"[sanctuary-sd] Selected checkpoint '{safeName}' for haven-diff-server (zero-downtime).");
            return true;
        }

        Console.WriteLine($"[sanctuary-sd] Hot-swapping legacy sd-server to '{safeName}'...");
        Stop();
        await Task.Delay(800);
        await StartAsync(safeName);

        for (int i = 0; i < 20; i++)
        {
            if (await IsLegacySdHealthyAsync())
            {
                Console.WriteLine($"[sanctuary-sd] Base model '{safeName}' is now active and ready!");
                return true;
            }
            await Task.Delay(500);
        }

        return false;
    }

    public async Task<bool> IsHealthyAsync()
    {
        if (await IsHavenDiffusionHealthyAsync()) return true;
        return await IsLegacySdHealthyAsync();
    }

    private async Task<bool> IsLegacySdHealthyAsync()
    {
        var hosts = new[] { Host, "127.0.0.1" }.Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new CancellationTokenSource(1200);
                using var resp = await _http.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    ActiveEngine = "sd-server";
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static string? ResolveModelFilePath(string fileName)
    {
        var safe = Path.GetFileName(fileName);
        foreach (var dir in GetDiffusionModelDirectories())
        {
            var candidate = Path.Combine(dir, safe);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public string? FindHavenDiffusionBinary()
    {
        var configured = _config.GetValue<string>("Sanctuary:DiffusionBinaryPath");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var binNames = OperatingSystem.IsWindows()
            ? new[] { "haven-diff-server.exe", "haven-diffusion.exe" }
            : new[] { "haven-diff-server", "haven-diffusion" };

        var searchDirs = new[]
        {
            Path.Combine(userProfile, "HavenSuite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Suite", "bin"),
            Path.Combine(localAppData, "Programs", "Haven Diffusion"),
            Path.Combine(userProfile, "source", "haven-diffusion-cpp", "build", "Release"),
            Path.Combine(userProfile, "source", "haven-diffusion-cpp", "build"),
            Path.Combine(userProfile, "source", "haven-diffusion-cpp"),
            Path.Combine(userProfile, "source", "haven-diffusion", "build", "Release"),
            Path.Combine(userProfile, "source", "haven-diffusion", "build"),
            Path.Combine(userProfile, "HavenDiffusion"),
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

    public async Task<SanctuaryEngineActionResult> StartHavenDiffusionOnDemandAsync(CancellationToken ct = default)
    {
        await _launchGate.WaitAsync(ct);
        try
        {
            var binPath = FindHavenDiffusionBinary();
            if (await IsHavenDiffusionHealthyAsync())
            {
                return new SanctuaryEngineActionResult(
                    true, true, binPath != null, true, IsManagedProcessRunning,
                    "haven-diff-server", HavenDiffusionUrl, binPath,
                    $"Diffusion runtime 'haven-diff-server' is already online at {HavenDiffusionUrl}.");
            }

            if (string.IsNullOrEmpty(binPath))
            {
                return new SanctuaryEngineActionResult(
                    false, false, false, false, false,
                    "haven-diff-server", HavenDiffusionUrl, null,
                    "haven-diff-server binary was not found in HavenSuite/bin, PATH, or build folders.");
            }

            var modelsDir = GetDiffusionModelDirectories().FirstOrDefault(Directory.Exists);
            var lorasDir = LoraRegistry.GetPrimaryLoraDirectory();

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
            psi.ArgumentList.Add(HavenDiffusionPort.ToString());
            if (!string.IsNullOrWhiteSpace(modelsDir))
            {
                psi.ArgumentList.Add("--models-dir");
                psi.ArgumentList.Add(modelsDir);
            }
            if (!string.IsNullOrWhiteSpace(lorasDir) && Directory.Exists(lorasDir))
            {
                psi.ArgumentList.Add("--loras-dir");
                psi.ArgumentList.Add(lorasDir);
            }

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
                    "haven-diff-server", HavenDiffusionUrl, binPath,
                    $"Failed to spawn haven-diff-server: {ex.Message}");
            }

            if (proc == null)
            {
                return new SanctuaryEngineActionResult(
                    false, false, true, false, false,
                    "haven-diff-server", HavenDiffusionUrl, binPath,
                    "Process.Start returned null for haven-diff-server.");
            }

            _onDemandHavenDiffProcess = proc;
            ActiveEngine = "haven-diff-server";
            Console.WriteLine($"[sanctuary-sd] On-demand launch of haven-diff-server (PID {proc.Id}) on {HavenDiffusionUrl}");

            for (int i = 0; i < 30; i++)
            {
                if (proc.HasExited)
                {
                    var code = proc.ExitCode;
                    _onDemandHavenDiffProcess = null;
                    return new SanctuaryEngineActionResult(
                        false, false, true, false, false,
                        "haven-diff-server", HavenDiffusionUrl, binPath,
                        $"haven-diff-server exited immediately with code {code}.");
                }
                if (await IsHavenDiffusionHealthyAsync())
                {
                    return new SanctuaryEngineActionResult(
                        true, true, true, false, true,
                        "haven-diff-server", HavenDiffusionUrl, binPath,
                        $"Started haven-diff-server on {HavenDiffusionUrl}.");
                }
                await Task.Delay(400, ct);
            }

            return new SanctuaryEngineActionResult(
                true, false, true, false, true,
                "haven-diff-server", HavenDiffusionUrl, binPath,
                $"Launched haven-diff-server (PID {proc.Id}) — still initializing on {HavenDiffusionUrl}. Refresh in a moment.");
        }
        finally
        {
            _launchGate.Release();
        }
    }

    public SanctuaryEngineActionResult StopManagedHavenDiffusion()
    {
        var binPath = FindHavenDiffusionBinary();
        if (!IsManagedProcessRunning)
        {
            return new SanctuaryEngineActionResult(
                false, false, binPath != null, false, false,
                ActiveEngine, HavenDiffusionUrl, binPath,
                "haven-diff-server is not managed by this Sanctuary instance (externally running or already stopped).");
        }

        void KillProc(ref Process? p)
        {
            var cur = p;
            p = null;
            if (cur == null) return;
            try { if (!cur.HasExited) cur.Kill(entireProcessTree: true); } catch { }
            try { cur.Dispose(); } catch { }
        }

        KillProc(ref _onDemandHavenDiffProcess);
        KillProc(ref _sdProcess);
        ActiveEngine = "standby";
        return new SanctuaryEngineActionResult(
            true, false, binPath != null, false, false,
            "haven-diff-server", HavenDiffusionUrl, binPath,
            "Stopped Sanctuary-managed haven-diff-server runtime.");
    }

    public void Stop()
    {
        // Only terminate the legacy sidecar we spawned — leave shared on-demand haven-diff-server alive for Haven Server
        try
        {
            if (_sdProcess != null && !_sdProcess.HasExited)
            {
                _sdProcess.Kill(entireProcessTree: true);
                _sdProcess.Dispose();
            }
            _sdProcess = null;
        }
        catch { }
    }
}
