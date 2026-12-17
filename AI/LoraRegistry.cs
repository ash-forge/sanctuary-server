using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace SanctuaryServer.AI;

public class LoraInfo
{
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public long FileSizeBytes { get; set; }
    public string BaseModel { get; set; } = "SD 1.5";
    public bool Compatible { get; set; } = true;
    public string TargetArchetype { get; set; } = "";
    public float DefaultWeight { get; set; } = 0.8f;
    public string SuggestedTriggerWords { get; set; } = "";
    public string Source { get; set; } = "Sanctuary";
}

public static class LoraRegistry
{
    private sealed record ParsedLoraMeta(string BaseModel, string Triggers, float? RecommendedWeight, bool IsIllustrationStyle);

    public static string[] GetLoraDirectories()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Path.Combine(userProfile, "HavenSuite", "models", "loras"),
            Path.Combine(userProfile, "HavenDiffusion", "loras"),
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

    public static bool IsBaseModelCompatibleWithFamily(string? loraBaseModel, string? fileName, string? activeModelFamily)
    {
        if (string.IsNullOrWhiteSpace(activeModelFamily)) return true;

        var fam = activeModelFamily.ToLowerInvariant();
        var bm = (loraBaseModel ?? "").ToLowerInvariant();
        var lower = (fileName ?? "").ToLowerInvariant();

        // Video LoRAs (LTX / Wan / Hunyuan) are never compatible with SD1.5/SDXL/Flux image checkpoints
        if (bm.Contains("ltx") || bm.Contains("wan") || bm.Contains("hunyuan") ||
            lower.Contains("ltx2") || lower.Contains("ltx_") || lower.Contains("wan2"))
            return false;

        if (fam.Contains("sd1.5") || fam.Contains("sd15"))
        {
            if (bm.Contains("sdxl") || bm.Contains("xl") || bm.Contains("pony") || bm.Contains("flux"))
                return false;
            if (bm.Contains("sd 1.5") || bm.Contains("sd1.5") || bm.Contains("sd_v1") || bm.Contains("stable-diffusion-v1"))
                return true;
            return !lower.Contains("xl") && !lower.Contains("pony") && !lower.Contains("flux");
        }

        if (fam.Contains("sdxl"))
        {
            if (bm.Contains("sd 1.5") || bm.Contains("sd1.5") || bm.Contains("sd_v1") || bm.Contains("flux"))
                return false;
            if (bm.Contains("sdxl") || bm.Contains("xl") || bm.Contains("pony"))
                return true;
            return !lower.Contains("sd15") && !lower.Contains("sd1.5") && !lower.Contains("flux");
        }

        if (fam.Contains("flux"))
            return bm.Contains("flux") || lower.Contains("flux");

        return true;
    }

    private static ParsedLoraMeta ReadLoraMetadata(string filePath)
    {
        string baseModel = "";
        var triggers = new List<string>();
        float? recWeight = null;
        bool isIllust = false;

        var lowerName = Path.GetFileNameWithoutExtension(filePath).ToLowerInvariant();
        if (lowerName.Contains("illustration") || lowerName.Contains("anime") || lowerName.Contains("ghibli") || lowerName.Contains("2d"))
            isIllust = true;

        // 1. Optional sidecar JSON (e.g. LoRA Forge / Civitai Helper <name>.json)
        try
        {
            var sidecar = Path.ChangeExtension(filePath, ".json");
            if (File.Exists(sidecar))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(sidecar));
                var root = doc.RootElement;
                if (root.TryGetProperty("baseModel", out var bmEl) && bmEl.ValueKind == JsonValueKind.String)
                    baseModel = bmEl.GetString() ?? "";
                if (root.TryGetProperty("recommended_weight", out var rwEl) && rwEl.ValueKind == JsonValueKind.Number)
                    recWeight = (float)rwEl.GetDouble();
                if (root.TryGetProperty("activation text", out var atEl) && atEl.ValueKind == JsonValueKind.String)
                {
                    var s = atEl.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(s)) triggers.Add(s);
                }
                if (triggers.Count == 0 && root.TryGetProperty("trainedWords", out var twEl) && twEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in twEl.EnumerateArray())
                    {
                        var s = el.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(s)) triggers.Add(s);
                    }
                }
            }
        }
        catch { }

        // 2. Fast safetensors header-only inspection (reads ONLY the JSON header, never loads tensor payload)
        if (filePath.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length > 16)
                {
                    var lenBuf = new byte[8];
                    if (fs.Read(lenBuf, 0, 8) == 8)
                    {
                        var hdrLen = BitConverter.ToUInt64(lenBuf, 0);
                        if (hdrLen > 2 && hdrLen <= 4 * 1024 * 1024 && (long)(8 + hdrLen) <= fs.Length)
                        {
                            var hdrBytes = new byte[hdrLen];
                            var read = fs.Read(hdrBytes, 0, (int)hdrLen);
                            if (read == (int)hdrLen)
                            {
                                using var doc = JsonDocument.Parse(hdrBytes);
                                var root = doc.RootElement;
                                if (root.TryGetProperty("__metadata__", out var meta) && meta.ValueKind == JsonValueKind.Object)
                                {
                                    if (string.IsNullOrWhiteSpace(baseModel))
                                    {
                                        var arch = meta.TryGetProperty("modelspec.architecture", out var aEl) ? (aEl.GetString() ?? "") : "";
                                        var bmv = meta.TryGetProperty("ss_base_model_version", out var bEl) ? (bEl.GetString() ?? "") : "";
                                        var combined = (arch + " " + bmv).ToLowerInvariant();
                                        if (combined.Contains("ltx")) baseModel = "LTX2";
                                        else if (combined.Contains("flux")) baseModel = "Flux";
                                        else if (combined.Contains("xl") || combined.Contains("pony")) baseModel = "SDXL";
                                        else if (combined.Contains("v1") || combined.Contains("sd_v1") || combined.Contains("sd 1.5") || combined.Contains("sd1.5")) baseModel = "SD 1.5";
                                    }

                                    if (triggers.Count == 0 && meta.TryGetProperty("modelspec.trigger_phrase", out var tpEl) && tpEl.ValueKind == JsonValueKind.String)
                                    {
                                        var tp = tpEl.GetString()?.Trim();
                                        if (!string.IsNullOrWhiteSpace(tp)) triggers.Add(tp);
                                    }

                                    if (triggers.Count == 0 && meta.TryGetProperty("ss_tag_frequency", out var tfEl) && tfEl.ValueKind == JsonValueKind.String)
                                    {
                                        ExtractTopTriggersFromTagFrequency(tfEl.GetString() ?? "", triggers);
                                    }
                                }

                                // Fallback base model inference from tensor key count & prefixes if metadata absent
                                if (string.IsNullOrWhiteSpace(baseModel))
                                {
                                    int te2Count = 0;
                                    int ltxCount = 0;
                                    int teCount = 0;
                                    int unetCount = 0;
                                    foreach (var prop in root.EnumerateObject())
                                    {
                                        if (prop.Name == "__metadata__") continue;
                                        if (prop.Name.StartsWith("lora_te2_", StringComparison.Ordinal) || prop.Name.StartsWith("text_encoder_2", StringComparison.Ordinal))
                                            te2Count++;
                                        else if (prop.Name.Contains("transformer_blocks", StringComparison.Ordinal) && prop.Name.Contains("lora_A", StringComparison.Ordinal))
                                            ltxCount++;
                                        else if (prop.Name.StartsWith("lora_te_", StringComparison.Ordinal) || prop.Name.StartsWith("text_encoder.", StringComparison.Ordinal))
                                            teCount++;
                                        else if (prop.Name.StartsWith("lora_unet_", StringComparison.Ordinal) || prop.Name.StartsWith("unet.", StringComparison.Ordinal))
                                            unetCount++;
                                    }
                                    if (ltxCount > 100 && unetCount == 0) baseModel = "LTX2";
                                    else if (te2Count > 0) baseModel = "SDXL";
                                    else if (teCount > 0 || unetCount > 0) baseModel = "SD 1.5";
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(baseModel))
        {
            if (lowerName.Contains("ltx2") || lowerName.Contains("ltx_")) baseModel = "LTX2";
            else if (lowerName.Contains("flux")) baseModel = "Flux";
            else if (lowerName.Contains("xl") || lowerName.Contains("pony")) baseModel = "SDXL";
            else baseModel = "SD 1.5";
        }

        return new ParsedLoraMeta(
            baseModel,
            string.Join(", ", triggers.Distinct(StringComparer.OrdinalIgnoreCase)),
            recWeight,
            isIllust);
    }

    private static void ExtractTopTriggersFromTagFrequency(string rawJson, List<string> outTriggers)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            var tagCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var dirConceptTags = new List<string>();
            foreach (var ds in doc.RootElement.EnumerateObject())
            {
                // Kohya folder naming like "5_futanari" -> concept token "futanari"
                var dsName = ds.Name;
                var us = dsName.IndexOf('_');
                if (us > 0 && int.TryParse(dsName[..us], out _) && us + 1 < dsName.Length)
                {
                    var concept = dsName[(us + 1)..].Replace('_', ' ').Trim();
                    if (!string.IsNullOrWhiteSpace(concept) &&
                        !concept.Equals("dataset", StringComparison.OrdinalIgnoreCase) &&
                        !concept.Equals("images", StringComparison.OrdinalIgnoreCase))
                    {
                        dirConceptTags.Add(concept);
                    }
                }

                if (ds.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (var tag in ds.Value.EnumerateObject())
                    {
                        var t = tag.Name.Trim();
                        if (string.IsNullOrWhiteSpace(t)) continue;
                        var cnt = tag.Value.ValueKind == JsonValueKind.Number ? tag.Value.GetInt32() : 1;
                        tagCounts[t] = tagCounts.GetValueOrDefault(t) + cnt;
                    }
                }
            }

            // If dataset uses 1-3 dedicated unique trigger tokens (e.g., "rebiv1"), take them directly!
            if (tagCounts.Count > 0 && tagCounts.Count <= 3)
            {
                foreach (var kv in tagCounts.OrderByDescending(k => k.Value))
                    outTriggers.Add(kv.Key);
            }

            foreach (var c in dirConceptTags)
                outTriggers.Add(c);
        }
        catch { }
    }

    public static List<LoraInfo> GetInstalledLoras(string? activeModelFamily = null)
    {
        var list = new List<LoraInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in GetLoraDirectories())
        {
            if (!Directory.Exists(dir)) continue;

            var source = dir.Contains("HavenSuite", StringComparison.OrdinalIgnoreCase) ||
                         dir.Contains("HavenDiffusion", StringComparison.OrdinalIgnoreCase)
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
                    var meta = ReadLoraMetadata(f);

                    var arch = "General / Detail";
                    var triggers = meta.Triggers;
                    var weight = meta.RecommendedWeight ?? 0.8f;

                    if (lower.Contains("futa"))
                    {
                        arch = "Futanari / Intersex Anatomy";
                        if (string.IsNullOrWhiteSpace(triggers))
                            triggers = "futanari, intersex";
                        else if (!triggers.Contains("futanari", StringComparison.OrdinalIgnoreCase))
                            triggers = triggers + ", futanari";
                        weight = meta.RecommendedWeight ?? 0.9f;
                    }
                    else if (lower.Contains("wing"))
                    {
                        arch = "Draconic / Demonic Wings";
                        if (string.IsNullOrWhiteSpace(triggers)) triggers = "dragon wings, bat wings";
                        weight = meta.RecommendedWeight ?? 0.75f;
                    }
                    else if (lower.Contains("armor"))
                    {
                        arch = "Fantasy Armor & Draconic Plate";
                        if (string.IsNullOrWhiteSpace(triggers)) triggers = "fantasy armor, ornate plate armor";
                        weight = meta.RecommendedWeight ?? 0.75f;
                    }
                    else if (lower.Contains("detail"))
                    {
                        arch = "Photorealistic Skin & Micro-Detail";
                        weight = meta.RecommendedWeight ?? 0.6f;
                    }
                    else if (lower.Contains("landscape"))
                    {
                        arch = "Fantasy Environment & Scenery";
                        if (string.IsNullOrWhiteSpace(triggers)) triggers = "fantasy landscape, ambient lighting";
                        weight = meta.RecommendedWeight ?? 0.7f;
                    }
                    else if (lower.Contains("ghibli"))
                    {
                        arch = "Painterly / Anime Illustration";
                        weight = meta.RecommendedWeight ?? 0.75f;
                    }

                    list.Add(new LoraInfo
                    {
                        Name = name,
                        FileName = fi.Name,
                        FileSizeBytes = fi.Length,
                        BaseModel = meta.BaseModel,
                        Compatible = IsBaseModelCompatibleWithFamily(meta.BaseModel, fi.Name, activeModelFamily),
                        TargetArchetype = arch,
                        DefaultWeight = weight,
                        SuggestedTriggerWords = triggers,
                        Source = source
                    });
                }
            }
            catch { }
        }

        // Put compatible LoRAs first, hide intermediate numbered checkpoints behind primary LoRAs
        return list
            .OrderByDescending(l => l.Compatible)
            .ThenBy(l => System.Text.RegularExpressions.Regex.IsMatch(l.Name, @"-\d{6}$") ? 1 : 0)
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static LoraInfo? FindLoraByNameOrFile(string? loraNameOrFile, string? activeModelFamily = null)
    {
        if (string.IsNullOrWhiteSpace(loraNameOrFile)) return null;
        var clean = Path.GetFileName(loraNameOrFile.Trim());
        var stem = Path.GetFileNameWithoutExtension(clean);
        var installed = GetInstalledLoras(activeModelFamily);
        return installed.FirstOrDefault(l =>
            l.FileName.Equals(clean, StringComparison.OrdinalIgnoreCase) ||
            l.Name.Equals(stem, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetTriggersForLora(string? loraNameOrFile)
    {
        var info = FindLoraByNameOrFile(loraNameOrFile);
        return info?.SuggestedTriggerWords ?? "";
    }

    public static bool IsIllustrationStyleLora(string? loraNameOrFile)
    {
        if (string.IsNullOrWhiteSpace(loraNameOrFile)) return false;
        var lower = loraNameOrFile.ToLowerInvariant();
        return lower.Contains("illustration") || lower.Contains("anime") || lower.Contains("ghibli") || lower.Contains("2d");
    }

    public static List<(string Name, string FileName, float Weight)> ResolveMatchingLoraDetails(
        string prompt,
        string? companionContext = null,
        string? activeModelFamily = null)
    {
        var matches = new List<(string Name, string FileName, float Weight)>();
        var combined = (prompt + " " + (companionContext ?? "")).ToLowerInvariant();
        var installed = GetInstalledLoras(activeModelFamily).Where(l => l.Compatible).ToList();

        if (combined.Contains("futa") || combined.Contains("intersex") || combined.Contains("herm"))
        {
            var futaLora = installed.FirstOrDefault(l => l.Name.Contains("civitai_futanari_sd15", StringComparison.OrdinalIgnoreCase))
                        ?? installed.FirstOrDefault(l => l.Name.Contains("futanari", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(l.Name, @"-\d{6}$"))
                        ?? installed.FirstOrDefault(l => l.Name.Contains("futa", StringComparison.OrdinalIgnoreCase));
            if (futaLora != null) matches.Add((futaLora.Name, futaLora.FileName, futaLora.DefaultWeight));
        }

        if (combined.Contains("wings") || combined.Contains("dragon wings") || combined.Contains("bat wings"))
        {
            var wingLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_wings", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(l.Name, @"-\d{6}$"));
            if (wingLora != null) matches.Add((wingLora.Name, wingLora.FileName, 0.75f));
        }

        if (combined.Contains("armor") || combined.Contains("cuirass") || combined.Contains("pauldrons"))
        {
            var armorLora = installed.FirstOrDefault(l => l.Name.Contains("fantasy_armor", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(l.Name, @"-\d{6}$"));
            if (armorLora != null) matches.Add((armorLora.Name, armorLora.FileName, 0.75f));
        }

        // Only auto-attach detail_slider_v1 if no concept LoRA already took the primary slot (avoids diluting concept LoRAs on LCM!)
        if (matches.Count == 0)
        {
            var detailLora = installed.FirstOrDefault(l => l.Name.Contains("detail_slider_v1", StringComparison.OrdinalIgnoreCase));
            if (detailLora != null)
            {
                matches.Add((detailLora.Name, detailLora.FileName, 0.6f));
            }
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
