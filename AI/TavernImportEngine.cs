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
                Tagline = "Imported Virtual Companion",
                Description = description,
                Personality = personality,
                Scenario = scenario,
                FirstMsg = firstMsg,
                MesExample = mesExample,
                AvatarPath = "/images/default_avatar.png",
                VisualAnchor = visualAnchor,
                VoiceModel = voiceModel,
                UpdatedAt = DateTime.UtcNow
            };

            await db.SaveCard(card);

            // Import embedded character_book / lorebook entries if present
            if (dataElem.TryGetProperty("character_book", out var cb) && cb.TryGetProperty("entries", out var entriesArray))
            {
                foreach (var entry in entriesArray.EnumerateArray())
                {
                    var content = entry.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
                    var keywordsList = new List<string>();
                    if (entry.TryGetProperty("keys", out var keys))
                    {
                        foreach (var k in keys.EnumerateArray())
                        {
                            var s = k.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) keywordsList.Add(s);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(content) && keywordsList.Count > 0)
                    {
                        await db.SaveLorebook(new LorebookEntry
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            CardId = cardId,
                            Keywords = keywordsList,
                            Content = content,
                            Enabled = true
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
