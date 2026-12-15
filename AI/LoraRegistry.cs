using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SanctuaryServer.AI;

public class LoraInfo
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public string TargetArchetype { get; set; } = "";
    public float DefaultWeight { get; set; } = 0.8f;
    public string SuggestedTriggerWords { get; set; } = "";
    public string Source { get; set; } = "Sanctuary";
}

public static class LoraRegistry
{
    public static string[] GetLoraDirectories()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Path.Combine(userProfile, "HavenSuite", "models", "loras"),
            Path.Combine(userProfile, "stable-diffusion-cpp", "models", "lora-models"),
            Path.GetFullPath(Path.Combine(".", "models", "loras"))
        };
    }

    public static string GetPrimaryLoraDirectory()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var havenLoras = Path.Combine(userProfile, "HavenSuite", "models", "loras");
        if (Directory.Exists(Path.Combine(userProfile, "HavenSuite")))
        {
            Directory.CreateDirectory(havenLoras);
            return havenLoras;
        }
        var legacy = Path.Combine(userProfile, "stable-diffusion-cpp", "models", "lora-models");
        Directory.CreateDirectory(legacy);
        return legacy;
    }

    public static List<LoraInfo> GetInstalledLoras()
    {
        var list = new List<LoraInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in GetLoraDirectories())
        {
            if (!Directory.Exists(dir)) continue;

            var source = dir.Contains("HavenSuite", StringComparison.OrdinalIgnoreCase)
                ? "Ash Forge / HavenSuite"
                : "Local SD";

            try
            {
                var files = Directory.GetFiles(dir, "*.safetensors", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.GetFiles(dir, "*.gguf", SearchOption.TopDirectoryOnly));

                foreach (var f in files)
                {
                    var fi = new FileInfo(f);
                    if (!seen.Add(fi.Name)) continue;

                    var name = Path.GetFileNameWithoutExtension(f);
                    var lower = name.ToLowerInvariant();

                    var arch = "General / Detail";
                    var triggers = "";
                    var weight = 0.75f;

                    if (lower.Contains("futa"))
                    {
                        arch = "Futanari / Intersex Anatomy";
                        triggers = "futanari, intersex, female upper body";
                        weight = 0.85f;
                    }
                    else if (lower.Contains("wing"))
                    {
                        arch = "Draconic / Demonic Wings";
                        triggers = "dragon wings, bat wings, feathered wings";
                        weight = 0.75f;
                    }
                    else if (lower.Contains("armor"))
                    {
                        arch = "Fantasy Armor & Draconic Plate";
                        triggers = "fantasy armor, ornate plate armor, pauldrons";
                        weight = 0.75f;
                    }
                    else if (lower.Contains("detail"))
                    {
                        arch = "Photorealistic Skin & Micro-Detail";
                        triggers = "masterpiece, 8k uhd, micro detail";
                        weight = 0.6f;
                    }
                    else if (lower.Contains("landscape"))
                    {
                        arch = "Fantasy Environment & Scenery";
                        triggers = "fantasy landscape, ambient lighting";
                        weight = 0.7f;
                    }

                    list.Add(new LoraInfo
                    {
                        Name = name,
                        FileName = fi.Name,
                        FileSizeBytes = fi.Length,
                        TargetArchetype = arch,
                        DefaultWeight = weight,
                        SuggestedTriggerWords = triggers,
                        Source = source
                    });
                }
            }
            catch { }
        }

        return list;
    }

    public static List<(string Name, string FileName, float Weight)> ResolveMatchingLoraDetails(string prompt, string? companionContext = null)
    {
        var matches = new List<(string Name, string FileName, float Weight)>();
        var combined = (prompt + " " + (companionContext ?? "")).ToLowerInvariant();
        var installed = GetInstalledLoras();

        if (combined.Contains("futa") || combined.Contains("intersex") || combined.Contains("herm"))
        {
            var futaLora = installed.FirstOrDefault(l => l.Name.Contains("civitai_futanari_sd15", StringComparison.OrdinalIgnoreCase))
                        ?? installed.FirstOrDefault(l => l.Name.Contains("futanari", StringComparison.OrdinalIgnoreCase));
            if (futaLora != null) matches.Add((futaLora.Name, futaLora.FileName, 0.85f));
        }

        if (combined.Contains("wings") || combined.Contains("dragon wings") || combined.Contains("bat wings"))
        {
            var wingLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_wings", StringComparison.OrdinalIgnoreCase));
            if (wingLora != null) matches.Add((wingLora.Name, wingLora.FileName, 0.75f));
        }

        if (combined.Contains("armor") || combined.Contains("cuirass") || combined.Contains("pauldrons"))
        {
            var armorLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_armor", StringComparison.OrdinalIgnoreCase));
            if (armorLora != null) matches.Add((armorLora.Name, armorLora.FileName, 0.75f));
        }

        var detailLora = installed.FirstOrDefault(l => l.Name.Contains("detail_slider_v1", StringComparison.OrdinalIgnoreCase));
        if (detailLora != null && !matches.Any(m => m.Name.Contains("detail_slider", StringComparison.OrdinalIgnoreCase)))
        {
            matches.Add((detailLora.Name, detailLora.FileName, 0.6f));
        }

        return matches;
    }

    public static List<(string Name, float Weight)> ResolveMatchingLoras(string prompt, string? companionContext = null) =>
        ResolveMatchingLoraDetails(prompt, companionContext).Select(m => (m.Name, m.Weight)).ToList();

    public static string AutoInjectLoras(string prompt, string? companionContext = null)
    {
        if (prompt.Contains("<lora:", StringComparison.OrdinalIgnoreCase))
            return prompt;

        var matched = ResolveMatchingLoras(prompt, companionContext);
        if (matched.Count == 0) return prompt;

        var tags = matched.Select(m => $"<lora:{m.Name}:{m.Weight:0.##}>");
        return string.Join(", ", tags) + ", " + prompt;
    }
}
