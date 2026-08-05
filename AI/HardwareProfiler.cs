using System;

namespace SanctuaryServer.AI;

public static class HardwareProfiler
{
    public static int RecommendedCpuThreads
    {
        get
        {
            var cores = Environment.ProcessorCount;
            // Use optimal physical/logical core allocation (max 16)
            return Math.Max(2, Math.Min(cores, 16));
        }
    }

    public static string GetSystemSummary()
    {
        var cores = Environment.ProcessorCount;
        var os = Environment.OSVersion.ToString();
        return $"OS: {os} | CPU Cores: {cores} | Recommended Sidecar Threads: {RecommendedCpuThreads}";
    }
}
