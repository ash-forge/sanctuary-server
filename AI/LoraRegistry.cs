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
}

public static class LoraRegistry
{
    private static readonly string LoraDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "stable-diffusion-cpp", "models", "lora-models"
    );

    public static List<LoraInfo> GetInstalledLoras()
    {
        var list = new List<LoraInfo>();
        if (!Directory.Exists(LoraDirectory)) return list;

        try
        {
            var files = Directory.GetFiles(LoraDirectory, "*.safetensors", SearchOption.TopDirectoryOnly)
                .Concat(Directory.GetFiles(LoraDirectory, "*.gguf", SearchOption.TopDirectoryOnly));

            foreach (var f in files)
            {
                var fi = new FileInfo(f);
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
                    SuggestedTriggerWords = triggers
                });
            }
        }
        catch { }

        return list;
    }

    /// <summary>
    /// Intelligently matches companion traits and prompt keywords to the right installed LoRA models
    /// and formats them as <lora:filename:weight> tags for sd-server.
    /// </summary>
    public static string AutoInjectLoras(string prompt, string? companionContext = null)
    {
        if (prompt.Contains("<lora:", StringComparison.OrdinalIgnoreCase))
        {
            // Already has explicit LoRA tags specified by user
            return prompt;
        }

        var combined = (prompt + " " + (companionContext ?? "")).ToLowerInvariant();
        var lorasToApply = new List<string>();

        var installed = GetInstalledLoras();

        // 1. Futanari / Intersex Anatomy Match
        if (combined.Contains("futa") || combined.Contains("intersex") || combined.Contains("herm"))
        {
            var futaLora = installed.FirstOrDefault(l => l.Name.Contains("civitai_futanari_sd15", StringComparison.OrdinalIgnoreCase))
                        ?? installed.FirstOrDefault(l => l.Name.Contains("futanari", StringComparison.OrdinalIgnoreCase));

            if (futaLora != null)
            {
                lorasToApply.Add($"<lora:{futaLora.Name}:0.85>");
            }
        }

        // 2. Draconic / Demon / Bat Wings Match
        if (combined.Contains("wings") || combined.Contains("dragon wings") || combined.Contains("bat wings"))
        {
            var wingLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_wings", StringComparison.OrdinalIgnoreCase));
            if (wingLora != null)
            {
                lorasToApply.Add($"<lora:{wingLora.Name}:0.75>");
            }
        }

        // 3. Fantasy Armor Match
        if (combined.Contains("armor") || combined.Contains("cuirass") || combined.Contains("pauldrons"))
        {
            var armorLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_armor", StringComparison.OrdinalIgnoreCase));
            if (armorLora != null)
            {
                lorasToApply.Add($"<lora:{armorLora.Name}:0.75>");
            }
        }

        // 4. Detail Enhancer (Detail Slider)
        var detailLora = installed.FirstOrDefault(l => l.Name.Contains("detail_slider_v1", StringComparison.OrdinalIgnoreCase));
        if (detailLora != null && !lorasToApply.Any(l => l.Contains("detail_slider")))
        {
            lorasToApply.Add($"<lora:{detailLora.Name}:0.6>");
        }

        if (lorasToApply.Count > 0)
        {
            return string.Join(", ", lorasToApply) + ", " + prompt;
        }

        return prompt;
    }
}
