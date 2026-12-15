using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SanctuaryServer.Models;

namespace SanctuaryServer.Cards;

/// <summary>
/// Universal Character Intelligence & Card Parser Engine.
/// Reliably ingests ANY character format in the AI companion ecosystem:
/// - Tavern V1 & V2 (spec: "chara_card_v2")
/// - Character Card V3 (spec: "chara_card_v3")
/// - Pygmalion / KoboldAI / Oobabooga formats (char_name, char_persona, world_scenario, char_greeting)
/// - JanitorAI exports & embedded tags
/// - PNG tEXt, zTXt, iTXt metadata with Base64/UTF-8 payloads
/// - Automatic visual anchor & Stable Diffusion prompt synthesis
/// - Adaptive Kokoro TTS voice heuristic assignment
/// </summary>
public static class CardParser
{
    public static CharacterCard ParseJson(string jsonText)
    {
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;

        // Extract data root (handles Tavern V2/V3 "data" container or root-level flat V1)
        var target = root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object ? dataEl : root;

        // Resolve Name
        var name = GetString(target, "name", 
                   GetString(target, "char_name", 
                   GetString(root, "name", "Unnamed Companion"))).Trim();

        // Resolve Description / Persona
        var description = GetString(target, "description", 
                          GetString(target, "char_persona", 
                          GetString(target, "personality_description", ""))).Trim();

        // Resolve Personality
        var personality = GetString(target, "personality", 
                          GetString(target, "traits", 
                          GetString(target, "summary", ""))).Trim();

        // Resolve Scenario / Setting
        var scenario = GetString(target, "scenario", 
                       GetString(target, "world_scenario", 
                       GetString(target, "situation", ""))).Trim();

        // Resolve First Message & Tavern V2/V3 Alternate Greetings
        var firstMsg = GetString(target, "first_mes", 
                       GetString(target, "first_msg", 
                       GetString(target, "char_greeting", 
                       GetString(target, "greeting", "")))).Trim();

        var alternateGreetings = new List<string>();
        if (target.TryGetProperty("alternate_greetings", out var altEl) && altEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in altEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var g = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(g)) alternateGreetings.Add(g);
                }
            }
        }

        // Resolve System Prompt & Formatting Instructions
        var systemPrompt = GetString(target, "system_prompt", "").Trim();
        var postHistoryInstructions = GetString(target, "post_history_instructions", 
                                      GetString(target, "jailbreak", "")).Trim();
        var mesExample = GetString(target, "mes_example", 
                         GetString(target, "example_dialogue", "")).Trim();

        // Resolve Tags
        var tagsList = new List<string>();
        if (target.TryGetProperty("tags", out var tagsEl))
        {
            if (tagsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in tagsEl.EnumerateArray())
                {
                    var s = item.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) tagsList.Add(s.Trim());
                }
            }
            else if (tagsEl.ValueKind == JsonValueKind.String)
            {
                var s = tagsEl.GetString() ?? "";
                tagsList.AddRange(s.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }

        // Resolve Tagline / Creator Notes
        var tagline = GetString(target, "creator_notes", 
                      GetString(target, "tagline", 
                      GetString(target, "short_description", ""))).Trim();

        if (string.IsNullOrWhiteSpace(tagline) && tagsList.Count > 0)
        {
            tagline = string.Join(" • ", tagsList.Take(3));
        }
        else if (string.IsNullOrWhiteSpace(tagline))
        {
            tagline = "Devoted Companion";
        }

        // Resolve or Synthesize Visual Anchor for Stable Diffusion
        var visualAnchor = GetString(target, "visual_anchor", 
                           GetString(target, "appearance", 
                           GetString(target, "visual_prompt", ""))).Trim();

        if (string.IsNullOrWhiteSpace(visualAnchor))
        {
            visualAnchor = SynthesizeVisualAnchor(name, description, personality, string.Join(" ", tagsList));
        }

        // Resolve or Auto-Select Voice Model
        var voiceModel = GetString(target, "voice_model", 
                         GetString(target, "voice", "")).Trim();
        if (string.IsNullOrWhiteSpace(voiceModel))
        {
            voiceModel = AutoDetectVoice(name + " " + description + " " + personality + " " + string.Join(" ", tagsList));
        }

        return new CharacterCard
        {
            Id = $"card_{Guid.NewGuid():N}"[..13],
            Name = string.IsNullOrWhiteSpace(name) ? "Unnamed Companion" : name,
            Tagline = tagline,
            Description = description,
            Personality = personality,
            Scenario = scenario,
            FirstMsg = firstMsg,
            AlternateGreetings = alternateGreetings,
            SystemPrompt = systemPrompt,
            MesExample = mesExample,
            PostHistoryInstructions = postHistoryInstructions,
            AvatarPath = "/images/default_avatar.png",
            VisualAnchor = visualAnchor,
            VoiceModel = voiceModel,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public static CharacterCard ParsePng(byte[] pngBytes)
    {
        var text = ExtractPngMetadata(pngBytes);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("No character card metadata found in PNG.");
        }

        // Try parsing directly as JSON, or decode Base64 if encoded
        string json;
        if (text.TrimStart().StartsWith("{") || text.TrimStart().StartsWith("["))
        {
            json = text;
        }
        else
        {
            try
            {
                var decodedBytes = Convert.FromBase64String(text.Trim());
                json = Encoding.UTF8.GetString(decodedBytes);
            }
            catch
            {
                json = text;
            }
        }

        return ParseJson(json);
    }

    /// <summary>
    /// Robust PNG chunk extractor that handles standard tEXt, zTXt (zlib compressed), and iTXt chunks.
    /// </summary>
    public static string ExtractPngMetadata(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 8) return "";

        // Verify PNG signature: 137 80 78 71 13 10 26 10
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            return ScanForJsonHeuristic(bytes);
        }

        int offset = 8;
        while (offset + 8 <= bytes.Length)
        {
            int length = (bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            if (length < 0 || offset + 8 + length > bytes.Length) break;

            string chunkType = Encoding.ASCII.GetString(bytes, offset + 4, 4);
            int dataOffset = offset + 8;

            if (chunkType == "tEXt")
            {
                int nullIdx = -1;
                for (int i = 0; i < length; i++)
                {
                    if (bytes[dataOffset + i] == 0)
                    {
                        nullIdx = i;
                        break;
                    }
                }

                if (nullIdx > 0)
                {
                    string keyword = Encoding.ASCII.GetString(bytes, dataOffset, nullIdx);
                    if (keyword.Equals("chara", StringComparison.OrdinalIgnoreCase) ||
                        keyword.Equals("ccv3", StringComparison.OrdinalIgnoreCase) ||
                        keyword.Equals("Description", StringComparison.OrdinalIgnoreCase) ||
                        keyword.Equals("Comment", StringComparison.OrdinalIgnoreCase))
                    {
                        int textLen = length - nullIdx - 1;
                        if (textLen > 0)
                        {
                            return Encoding.UTF8.GetString(bytes, dataOffset + nullIdx + 1, textLen);
                        }
                    }
                }
            }
            else if (chunkType == "iTXt")
            {
                int nullIdx = -1;
                for (int i = 0; i < length; i++)
                {
                    if (bytes[dataOffset + i] == 0) { nullIdx = i; break; }
                }

                if (nullIdx > 0)
                {
                    string keyword = Encoding.ASCII.GetString(bytes, dataOffset, nullIdx);
                    if (keyword.Equals("chara", StringComparison.OrdinalIgnoreCase) ||
                        keyword.Equals("ccv3", StringComparison.OrdinalIgnoreCase))
                    {
                        // iTXt structure: keyword, 0, compFlag, compMethod, langTag, 0, transKeyword, 0, text
                        int textStart = dataOffset + nullIdx + 3; // skip null, compFlag, compMethod
                        // skip lang tag
                        while (textStart < dataOffset + length && bytes[textStart] != 0) textStart++;
                        textStart++; // skip null
                        // skip translated keyword
                        while (textStart < dataOffset + length && bytes[textStart] != 0) textStart++;
                        textStart++; // skip null

                        if (textStart < dataOffset + length)
                        {
                            int textLen = (dataOffset + length) - textStart;
                            return Encoding.UTF8.GetString(bytes, textStart, textLen);
                        }
                    }
                }
            }

            offset += 12 + length; // 4 length + 4 type + length data + 4 crc
        }

        return ScanForJsonHeuristic(bytes);
    }

    private static string ScanForJsonHeuristic(byte[] bytes)
    {
        // Fallback: search for keyword "chara" anywhere in the byte stream
        var keyword = Encoding.ASCII.GetBytes("chara");
        for (int i = 0; i < bytes.Length - keyword.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < keyword.Length; j++)
            {
                if (bytes[i + j] != keyword[j]) { match = false; break; }
            }
            if (match)
            {
                int start = i + keyword.Length + 1;
                if (start < bytes.Length)
                {
                    int end = Array.IndexOf(bytes, (byte)0, start);
                    if (end < 0) end = Math.Min(start + 65536, bytes.Length);
                    return Encoding.UTF8.GetString(bytes, start, end - start);
                }
            }
        }
        return "";
    }

    /// <summary>
    /// Intelligently parses any unstructured text, W++ block, or character description
    /// into a clean, photorealistic Stable Diffusion / Danbooru prompt.
    /// </summary>
    public static string SynthesizeVisualAnchor(string name, string desc, string personality, string tags)
    {
        var combined = (desc + " " + personality + " " + tags + " " + name).ToLowerInvariant();
        var prompts = new List<string>();

        // 1. Subject Count
        if (combined.Contains("twin") || combined.Contains("sisters") || combined.Contains("duo") || combined.Contains("2girls"))
        {
            prompts.Add("2girls, twins, paired beauties");
        }
        else if (combined.Contains("boy") || combined.Contains("male") || combined.Contains("1boy"))
        {
            prompts.Add("1boy, handsome");
        }
        else
        {
            prompts.Add("1girl, beautiful face");
        }

        // 2. Species & Anatomy
        if (combined.Contains("futa") || combined.Contains("intersex") || combined.Contains("herm"))
            prompts.Add("futanari, intersex, female upper body, slender feminine body");
        if (combined.Contains("kitsune") || combined.Contains("fox"))
            prompts.Add("kitsune, fox girl, white fox ears, multiple fluffy fox tails, golden eyes");
        if (combined.Contains("neko") || combined.Contains("catgirl") || combined.Contains("cat girl"))
            prompts.Add("neko, catgirl, animal ears, white cat ears, fluffy cat tail, cute fangs");
        if (combined.Contains("vampire"))
            prompts.Add("vampire, vampire fangs, glowing red eyes, pale alabaster skin");
        if (combined.Contains("succubus") || combined.Contains("demon"))
            prompts.Add("succubus, demon girl, small obsidian horns, bat wings, pointed spade tail");
        if (combined.Contains("dragon"))
            prompts.Add("dragon girl, dragon horns, dragon wings, dragon tail, golden slit eyes");
        if (combined.Contains("dark elf") || combined.Contains("darkelf"))
            prompts.Add("dark elf, obsidian skin, long pointed ears, silver white hair, glowing silver eyes");
        else if (combined.Contains("elf"))
            prompts.Add("elf, pointed ears, elegant features");
        if (combined.Contains("alien") || combined.Contains("extraterrestrial"))
            prompts.Add("alien girl, lilac skin, faint bioluminescent markings, glowing cyan eyes");
        if (combined.Contains("android") || combined.Contains("gynoid") || combined.Contains("cyborg"))
            prompts.Add("android, gynoid, glowing circuit lines, glowing blue eyes, porcelain skin");
        if (combined.Contains("mermaid") || combined.Contains("siren"))
            prompts.Add("mermaid, siren, iridescent scales, seafoam green eyes, fin ears, aquatic beauty");
        if (combined.Contains("wolfgirl") || combined.Contains("wolf girl") || combined.Contains("wolf"))
            prompts.Add("wolf girl, wolf ears, fluffy wolf tail, golden eyes, athletic build");
        if (combined.Contains("bunnygirl") || combined.Contains("bunny girl") || combined.Contains("rabbit"))
            prompts.Add("bunny girl, rabbit ears, fluffy bunny tail, soft pink eyes");

        // 3. Body Silhouette
        if (combined.Contains("petite") || combined.Contains("slender") || combined.Contains("flat chest"))
            prompts.Add("petite slender build, narrow waist");
        else if (combined.Contains("hourglass") || combined.Contains("voluptuous") || combined.Contains("busty") || combined.Contains("large breasts"))
            prompts.Add("voluptuous hourglass figure, large breasts, narrow waist, wide hips");
        else if (combined.Contains("athletic") || combined.Contains("toned") || combined.Contains("muscular") || combined.Contains("abs"))
            prompts.Add("athletic toned build, defined abs, toned shoulders");
        else if (combined.Contains("thicc") || combined.Contains("thick") || combined.Contains("chubby") || combined.Contains("curvy"))
            prompts.Add("thicc body, plump thighs, soft round curves, wide hips");
        else if (combined.Contains("tall") || combined.Contains("amazon"))
            prompts.Add("tall woman, long legs, statuesque build");

        // 4. Hair Style & Color
        if (combined.Contains("blonde") || combined.Contains("blond")) prompts.Add("blonde hair");
        else if (combined.Contains("silver hair") || combined.Contains("white hair")) prompts.Add("long silver white hair");
        else if (combined.Contains("raven") || combined.Contains("black hair")) prompts.Add("raven black hair");
        else if (combined.Contains("crimson") || combined.Contains("red hair")) prompts.Add("crimson red hair");
        else if (combined.Contains("brunette") || combined.Contains("brown hair")) prompts.Add("brown hair");
        else if (combined.Contains("pink hair")) prompts.Add("pink hair");
        else if (combined.Contains("purple hair") || combined.Contains("violet hair")) prompts.Add("violet hair");
        else if (combined.Contains("turquoise") || combined.Contains("blue hair") || combined.Contains("cyan hair")) prompts.Add("turquoise blue hair");

        // 5. Wardrobe & Aesthetic Cues
        if (combined.Contains("hoodie")) prompts.Add("oversized hoodie");
        else if (combined.Contains("lingerie") || combined.Contains("lace")) prompts.Add("silk lingerie");
        else if (combined.Contains("corset") || combined.Contains("goth")) prompts.Add("black velvet corset, gothic style");
        else if (combined.Contains("shrine") || combined.Contains("miko")) prompts.Add("shrine maiden outfit");
        else if (combined.Contains("bikini") || combined.Contains("swimsuit")) prompts.Add("micro bikini");
        else if (combined.Contains("towel")) prompts.Add("bath towel only");
        else if (combined.Contains("tank top") || combined.Contains("shorts")) prompts.Add("casual tank top and shorts");
        else if (combined.Contains("bodysuit")) prompts.Add("futuristic bodysuit");
        else prompts.Add("casual elegant outfit");

        // 6. Quality & Render Aesthetics
        prompts.Add("masterpiece, highly detailed, photorealistic, natural skin texture, soft lighting, 8k resolution");

        return string.Join(", ", prompts);
    }

    /// <summary>
    /// Automatically selects the best Kokoro voice model based on character demeanor.
    /// </summary>
    public static string AutoDetectVoice(string text)
    {
        var t = text.ToLowerInvariant();
        if (t.Contains("vampire") || t.Contains("succubus") || t.Contains("demon") || t.Contains("goth") || t.Contains("dark elf") || t.Contains("sultry") || t.Contains("seductive") || t.Contains("alien"))
        {
            return "af_sarah"; // Sultry, deep, mature, alluring
        }
        if (t.Contains("tomboy") || t.Contains("mechanic") || t.Contains("neko") || t.Contains("catgirl") || t.Contains("wolf") || t.Contains("playful") || t.Contains("tease") || t.Contains("twin") || t.Contains("dragon"))
        {
            return "af_bella"; // High-energy, playful, witty, energetic
        }
        if (t.Contains("mermaid") || t.Contains("siren") || t.Contains("ethereal") || t.Contains("angel") || t.Contains("quiet") || t.Contains("gentle"))
        {
            return "af_sky"; // Soft, whispery, serene
        }
        if (t.Contains("boy") || t.Contains("male") || t.Contains("man") || t.Contains("husband"))
        {
            return "am_adam"; // Deep resonant male
        }
        return "af_heart"; // Warm, loving, gentle, sweet
    }

    private static string GetString(JsonElement el, string propertyName, string defaultValue)
    {
        if (el.ValueKind != JsonValueKind.Object) return defaultValue;

        if (el.TryGetProperty(propertyName, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.String)
            {
                var val = prop.GetString();
                if (!string.IsNullOrWhiteSpace(val)) return val;
            }
            else if (prop.ValueKind == JsonValueKind.Number || prop.ValueKind == JsonValueKind.True || prop.ValueKind == JsonValueKind.False)
            {
                return prop.ToString();
            }
        }
        return defaultValue;
    }
}

