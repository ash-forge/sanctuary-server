using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public static class TavernImportEngine
{
    public static async Task<CharacterCard?> ImportFromJsonAsync(string jsonContent, Database db)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonContent);
            var root = doc.RootElement;

            JsonElement dataElem = root;
            if (root.TryGetProperty("data", out var dProp))
            {
                dataElem = dProp;
            }

            var name = dataElem.TryGetProperty("name", out var n) ? n.GetString() ?? "Unknown Companion" : "Unknown Companion";
            var description = dataElem.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
            var personality = dataElem.TryGetProperty("personality", out var pers) ? pers.GetString() ?? "" : "";
            var scenario = dataElem.TryGetProperty("scenario", out var sc) ? sc.GetString() ?? "" : "";
            var firstMsg = dataElem.TryGetProperty("first_mes", out var fm) ? fm.GetString() ?? "" : "";
            if (string.IsNullOrEmpty(firstMsg) && dataElem.TryGetProperty("first_msg", out var fm2))
            {
                firstMsg = fm2.GetString() ?? "";
            }
            var mesExample = dataElem.TryGetProperty("mes_example", out var me) ? me.GetString() ?? "" : "";
            var systemPrompt = dataElem.TryGetProperty("system_prompt", out var sp) ? sp.GetString() ?? "" : "";
            var postHistory = dataElem.TryGetProperty("post_history_instructions", out var phi) ? phi.GetString() ?? "" : "";
            var creatorNotes = dataElem.TryGetProperty("creator_notes", out var cn) ? cn.GetString()?.Trim() ?? "" : "";

            var alternateGreetings = new List<string>();
            if (dataElem.TryGetProperty("alternate_greetings", out var altProp) && altProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in altProp.EnumerateArray())
                {
                    if (g.ValueKind == JsonValueKind.String)
                    {
                        var gs = g.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(gs)) alternateGreetings.Add(gs);
                    }
                }
            }
            var visualAnchor = dataElem.TryGetProperty("visual_anchor", out var va) ? va.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(visualAnchor) && dataElem.TryGetProperty("appearance", out var app))
            {
                visualAnchor = app.GetString() ?? "";
            }
            if (string.IsNullOrWhiteSpace(visualAnchor) && !string.IsNullOrWhiteSpace(description))
            {
                visualAnchor = ExtractVisualAnchorFromDescription(description, name);
            }
            var voiceModel = dataElem.TryGetProperty("voice_model", out var vm) ? vm.GetString() ?? "af_heart" : "af_heart";

            var cardId = $"card_{Guid.NewGuid().ToString("N")[..8]}";
            var card = new CharacterCard
            {
                Id = cardId,
                Name = name,
                Tagline = !string.IsNullOrWhiteSpace(creatorNotes) ? (creatorNotes.Length > 120 ? creatorNotes[..120] : creatorNotes) : "Imported Virtual Companion",
                Description = description,
                Personality = personality,
                Scenario = scenario,
                FirstMsg = firstMsg,
                AlternateGreetings = alternateGreetings,
                SystemPrompt = systemPrompt,
                PostHistoryInstructions = postHistory,
                MesExample = mesExample,
                AvatarPath = "/images/default_avatar.png",
                VisualAnchor = visualAnchor,
                VoiceModel = voiceModel,
                UpdatedAt = DateTime.UtcNow
            };

            await db.SaveCard(card);

            // Import embedded character_book / lorebook entries (including title, secondary_keys, constant, priority)
            if (dataElem.TryGetProperty("character_book", out var cb) && cb.TryGetProperty("entries", out var entriesArray) && entriesArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entriesArray.EnumerateArray())
                {
                    var content = entry.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
                    var title = entry.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
                    var constant = entry.TryGetProperty("constant", out var cst) && cst.ValueKind == JsonValueKind.True;
                    var priority = entry.TryGetProperty("priority", out var pri) && pri.ValueKind == JsonValueKind.Number ? pri.GetInt32() : 100;
                    var enabled = !entry.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False;

                    var keywordsList = new List<string>();
                    if (entry.TryGetProperty("keys", out var keys) && keys.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var k in keys.EnumerateArray())
                        {
                            var s = k.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) keywordsList.Add(s.Trim());
                        }
                    }

                    var secondaryList = new List<string>();
                    if (entry.TryGetProperty("secondary_keys", out var skeys) && skeys.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var k in skeys.EnumerateArray())
                        {
                            var s = k.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) secondaryList.Add(s.Trim());
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(content) && (constant || keywordsList.Count > 0))
                    {
                        await db.SaveLorebook(new LorebookEntry
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            CardId = cardId,
                            Title = title.Trim(),
                            Keywords = keywordsList,
                            SecondaryKeywords = secondaryList,
                            Content = content.Trim(),
                            Priority = priority,
                            Constant = constant,
                            Recursive = true,
                            ScanDepth = 4,
                            Enabled = enabled
                        });
                    }
                }
            }

            return card;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[tavern-import] Failed to parse card JSON: {ex.Message}");
            return null;
        }
    }

    private static string ExtractVisualAnchorFromDescription(string desc, string name)
    {
        var traits = new List<string> { "1girl", "solo" };
        var lower = desc.ToLower();

        if (lower.Contains("futa") || lower.Contains("intersex") || lower.Contains("herm")) traits.Add("futanari, intersex");
        if (lower.Contains("tomboy") || lower.Contains("athletic")) traits.Add("athletic build");
        if (lower.Contains("slender") || lower.Contains("slim")) traits.Add("slender build");
        if (lower.Contains("freckle")) traits.Add("freckles");
        if (lower.Contains("glasses")) traits.Add("glasses");
        if (lower.Contains("blonde")) traits.Add("blonde hair");
        if (lower.Contains("brown hair") || lower.Contains("brunette")) traits.Add("dark brown hair");
        if (lower.Contains("black hair")) traits.Add("black hair");
        if (lower.Contains("violet") || lower.Contains("purple")) traits.Add("violet hair highlights");
        if (lower.Contains("blue eyes")) traits.Add("blue eyes");
        if (lower.Contains("hazel eyes")) traits.Add("hazel eyes");
        if (lower.Contains("green eyes")) traits.Add("green eyes");
        if (lower.Contains("grey eyes") || lower.Contains("gray eyes")) traits.Add("grey eyes");

        return traits.Count > 2 ? string.Join(", ", traits) : $"1girl, solo, {name}";
    }
}
