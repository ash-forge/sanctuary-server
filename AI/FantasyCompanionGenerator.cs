using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public sealed record FantasyForgeOptions(
    string Concept,
    string? RpMode = null,
    string? VoiceModel = null,
    string? LoraModel = null,
    float LoraWeight = 0.8f,
    bool GeneratePortrait = true);

public sealed record FantasyForgeResult(
    CharacterCard Card,
    RoleplayConfig RoleplayConfig,
    List<LorebookEntry> Lorebooks,
    string? PortraitUrl);

public class FantasyCompanionGenerator
{
    private readonly LocalInferenceEngine _ai;
    private readonly Database _db;
    private readonly SdImageGenerator? _sd;
    private readonly NeuralVoiceService? _voice;

    public FantasyCompanionGenerator(
        LocalInferenceEngine ai,
        Database db,
        SdImageGenerator? sd = null,
        NeuralVoiceService? voice = null)
    {
        _ai = ai;
        _db = db;
        _sd = sd;
        _voice = voice;
    }

    public async Task<CharacterCard> GenerateFantasyCardAsync(string userConcept)
    {
        var result = await ForgeCompleteFantasyAsync(new FantasyForgeOptions(userConcept, GeneratePortrait: false));
        return result.Card;
    }

    /// <summary>
    /// 1-Click Sovereign Fantasy Character Forge:
    /// Mints CharacterCard + 2 Alternate Greetings + 2-3 Starter World Info Lorebooks +
    /// RoleplayConfig (Mode/Location/Outfit) + Sovereign Voice assignment + Optional LoRA-locked Portrait
    /// in a single local pass stored natively in 64-bit .hmb.
    /// </summary>
    public async Task<FantasyForgeResult> ForgeCompleteFantasyAsync(FantasyForgeOptions opts, CancellationToken ct = default)
    {
        var concept = opts.Concept.Trim();
        var requestedMode = !string.IsNullOrWhiteSpace(opts.RpMode)
            ? RoleplayModes.Normalize(opts.RpMode)
            : RoleplayModes.FantasyRpg;

        var modeHint = requestedMode switch
        {
            RoleplayModes.SlowBurn => "Slow-burn dramatic romance with sharp banter, tension, and earned emotional vulnerability.",
            RoleplayModes.DevotedPartner => "Warm, deeply affectionate, loyal intimate companion.",
            RoleplayModes.SliceOfLife => "Grounded cozy slice-of-life companionship with witty dialogue and everyday warmth.",
            RoleplayModes.CardPure => "Pure authentic character sheet true to the concept without added clichés.",
            _ => "Immersive Fantasy RPG & Adventure with vivid world-building, character agency, magic/stakes, and authentic bond progression."
        };

        var prompt = $$"""
            You are a master character & world architect for a private, offline Fantasy Roleplay Studio.
            Create a complete, memorable character package from this concept:
            "{{concept}}"

            Target Tone: {{modeHint}}

            Respond in raw valid JSON ONLY (no markdown fences) using this exact structure:
            {
              "name": "Character Name",
              "tagline": "Compelling 1-line archetype hook",
              "description": "Rich 2-3 paragraph physical appearance, species traits, attire, background, and secrets.",
              "personality": "Distinct personality traits, quirks, strengths, flaws, and speech style.",
              "scenario": "Starting world setting and immediate inciting situation.",
              "starting_location": "Short concrete location name (e.g. Moonspire Tavern)",
              "starting_outfit": "Concise attire description matching the genre",
              "first_msg": "Atmospheric 2-paragraph opening scene with sensory prose, *inner thoughts*, and spoken \"dialogue\".",
              "alternate_greetings": [
                "Alternate opening #2 in a different dramatic situation or mood.",
                "Alternate opening #3 with a contrasting hook."
              ],
              "visual_anchor": "Precise diffusion portrait tags: subject, species traits, hair, eyes, expression, attire, lighting",
              "voice_model": "af_heart or af_bella or af_sarah or af_nicole or bf_emma or bf_isabella or am_adam or bm_george",
              "lorebook": [
                { "title": "Homeland or Faction", "keywords": ["keyword1", "keyword2"], "content": "Concise 1-2 sentence world-building lore." },
                { "title": "Signature Power or Secret", "keywords": ["keyword3", "keyword4"], "content": "Concise 1-2 sentence lore secret or ability." }
              ]
            }
            """;

        string? rawReply = null;
        if (await _ai.IsHealthyAsync())
        {
            try
            {
                rawReply = await _ai.GenerateResponseAsync(
                    "You are a precision JSON character architect. Output ONLY valid raw JSON with no markdown or commentary.",
                    prompt,
                    history: null,
                    sampling: new SamplingOptions(Temperature: 0.78, TopP: 0.94, MinP: 0.05, RepetitionPenalty: 1.06, DryMultiplier: 0.5, MaxTokens: 1100),
                    ct: ct);
            }
            catch { }
        }

        CharacterCard card;
        string startingLocation = "";
        string startingOutfit = "";
        var forgedLore = new List<LorebookEntry>();
        var cardId = $"fantasy_{Guid.NewGuid().ToString("N")[..8]}";

        if (!TryParseForgedJson(rawReply, cardId, concept, out card, out startingLocation, out startingOutfit, out forgedLore))
        {
            (card, startingLocation, startingOutfit, forgedLore) = BuildDeterministicFallback(cardId, concept, requestedMode);
        }

        // Apply explicit voice or resolve cleanly against local sovereign voice service
        if (!string.IsNullOrWhiteSpace(opts.VoiceModel))
        {
            card.VoiceModel = opts.VoiceModel.Trim();
        }
        else if (_voice != null)
        {
            card.VoiceModel = _voice.MapCompanionVoice(card.VoiceModel, card.Id);
        }

        // Bind optional per-character LoRA consistency lock
        if (!string.IsNullOrWhiteSpace(opts.LoraModel))
        {
            card.LoraModel = opts.LoraModel.Trim();
            card.LoraWeight = Math.Clamp(opts.LoraWeight <= 0f ? 0.8f : opts.LoraWeight, 0.1f, 1.5f);
        }

        // Optional 1-click starting portrait render via haven-diff-server (respects locked LoRA!)
        string? portraitUrl = null;
        if (opts.GeneratePortrait && _sd != null && await _sd.IsSdAvailableAsync())
        {
            try
            {
                var portraitPrompt = string.IsNullOrWhiteSpace(startingOutfit)
                    ? $"{card.VisualAnchor}, cinematic portrait, expressive eyes, dramatic atmospheric lighting"
                    : $"{card.VisualAnchor}, wearing {startingOutfit}, cinematic portrait, dramatic atmospheric lighting";
                var (imgUrl, _) = await _sd.GenerateImageAsync(portraitPrompt, "", 512, 640, card.LoraModel, card.LoraWeight);
                if (!string.IsNullOrWhiteSpace(imgUrl))
                {
                    portraitUrl = imgUrl;
                    card.AvatarPath = imgUrl;
                }
            }
            catch { }
        }

        // Persist complete forged package into 64-bit .hmb
        await _db.SaveCard(card);

        var rpConfig = new RoleplayConfig
        {
            CardId = card.Id,
            Mode = !string.IsNullOrWhiteSpace(opts.RpMode) ? requestedMode : RoleplayModes.InferDefaultMode(card),
            WritingStyle = requestedMode == RoleplayModes.SlowBurn ? WritingStyles.SlowBurnProse : WritingStyles.VividNovel,
            Location = startingLocation,
            TimeOfDay = "Auto",
            ContextBudgetTokens = 3500,
            AutoSummarize = true
        };
        await _db.SaveRoleplayConfig(rpConfig);

        if (!string.IsNullOrWhiteSpace(startingOutfit))
            await _db.SetSetting($"outfit_{card.Id}", startingOutfit);

        foreach (var lore in forgedLore)
        {
            lore.CardId = card.Id;
            await _db.SaveLorebook(lore);
        }

        if (!string.IsNullOrWhiteSpace(portraitUrl))
        {
            await _db.SaveGalleryItem(new GalleryItem
            {
                Id = Guid.NewGuid().ToString(),
                CardId = card.Id,
                ImageUrl = portraitUrl,
                Prompt = card.VisualAnchor,
                Caption = $"{card.Name} — Forged Character Portrait ✨",
                IsFavorite = true
            });
        }

        return new FantasyForgeResult(card, rpConfig, forgedLore, portraitUrl);
    }

    private static bool TryParseForgedJson(
        string? rawReply,
        string cardId,
        string concept,
        out CharacterCard card,
        out string startingLocation,
        out string startingOutfit,
        out List<LorebookEntry> loreEntries)
    {
        card = null!;
        startingLocation = "";
        startingOutfit = "";
        loreEntries = new List<LorebookEntry>();

        if (string.IsNullOrWhiteSpace(rawReply) || rawReply.Contains("Offline standby", StringComparison.OrdinalIgnoreCase))
            return false;

        var cleanJson = rawReply.Trim();
        var fenceMatch = Regex.Match(cleanJson, @"```(?:json)?\s*(\{[\s\S]*\})\s*```", RegexOptions.IgnoreCase);
        if (fenceMatch.Success)
            cleanJson = fenceMatch.Groups[1].Value.Trim();
        else
        {
            var firstBrace = cleanJson.IndexOf('{');
            var lastBrace = cleanJson.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
                cleanJson = cleanJson[firstBrace..(lastBrace + 1)];
        }

        try
        {
            using var doc = JsonDocument.Parse(cleanJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            string GetStr(string prop, string fallback = "") =>
                root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String
                    ? (el.GetString()?.Trim() ?? fallback)
                    : fallback;

            var altGreetings = new List<string>();
            if (root.TryGetProperty("alternate_greetings", out var altEl) && altEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in altEl.EnumerateArray())
                {
                    if (g.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(g.GetString()))
                        altGreetings.Add(g.GetString()!.Trim());
                }
            }

            startingLocation = GetStr("starting_location");
            startingOutfit = GetStr("starting_outfit");

            var name = GetStr("name", "Forged Companion");
            card = new CharacterCard
            {
                Id = cardId,
                Name = string.IsNullOrWhiteSpace(name) ? "Forged Companion" : name,
                Tagline = GetStr("tagline", concept.Length > 60 ? concept[..60] + "…" : concept),
                Description = GetStr("description", concept),
                Personality = GetStr("personality", "Expressive, sharp-witted, and deeply compelling."),
                Scenario = GetStr("scenario", ""),
                FirstMsg = GetStr("first_msg", $"*Turns toward you with quiet intensity.* \"So... you finally found me.\""),
                AlternateGreetings = altGreetings,
                VisualAnchor = GetStr("visual_anchor", $"1girl, solo, {name}, fantasy portrait, masterpiece"),
                VoiceModel = GetStr("voice_model", "af_heart"),
                AvatarPath = "/images/default_avatar.png",
                UpdatedAt = DateTime.UtcNow
            };

            if (root.TryGetProperty("lorebook", out var lbEl) && lbEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in lbEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var content = item.TryGetProperty("content", out var cp) && cp.ValueKind == JsonValueKind.String ? cp.GetString()?.Trim() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(content)) continue;
                    var title = item.TryGetProperty("title", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString()?.Trim() ?? "World Lore" : "World Lore";
                    var kws = new List<string>();
                    if (item.TryGetProperty("keywords", out var kp) && kp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var k in kp.EnumerateArray())
                        {
                            if (k.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(k.GetString()))
                                kws.Add(k.GetString()!.Trim());
                        }
                    }
                    if (kws.Count == 0) kws.Add(card.Name);

                    loreEntries.Add(new LorebookEntry
                    {
                        Id = $"lore_{Guid.NewGuid().ToString("N")[..8]}",
                        CardId = cardId,
                        Title = title,
                        Keywords = kws,
                        Content = content,
                        Priority = 110,
                        Recursive = true,
                        ScanDepth = 4,
                        Enabled = true
                    });
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static (CharacterCard Card, string Location, string Outfit, List<LorebookEntry> Lore) BuildDeterministicFallback(
        string cardId,
        string concept,
        string rpMode)
    {
        var words = Regex.Split(concept, @"[^a-zA-Z0-9']+").Where(w => w.Length >= 3).ToList();
        var titleName = words.Count >= 2 ? $"{Capitalize(words[0])} {Capitalize(words[1])}" : "Lyra Vance";
        var shortTag = concept.Length > 56 ? concept[..56] + "…" : concept;
        var loc = rpMode == RoleplayModes.FantasyRpg ? "Candlelit Border Sanctuary" : "Quiet Evening Hideaway";
        var outfit = rpMode == RoleplayModes.FantasyRpg ? "travel-worn cloak over tailored dark attire" : "stylish layered evening wear";

        var card = new CharacterCard
        {
            Id = cardId,
            Name = titleName,
            Tagline = shortTag,
            Description = $"Forged from concept: {concept}. Possesses striking presence, distinct personal history, and vivid sensory character detail.",
            Personality = "Expressive, observant, sharp-witted, and fiercely loyal once trust is forged.",
            Scenario = $"{{{{user}}}} encounters {{{{char}}}} at {loc} as a pivotal chapter begins.",
            FirstMsg = $"*Firelight catches the edge of her gaze as she steps out of the shadows at {loc}, studying you with quiet curiosity.* \"You took your time getting here. Tell me—what brings you to my door tonight?\"",
            AlternateGreetings = new List<string>
            {
                $"*Rain hammers against the tall windows as she slides a sealed parchment across the table.* \"We don't have much time before the others realize what we found. Are you in, or walking away?\"",
                $"*A slow, knowing smile curves her lips as she leans against the stone archway.* \"Funny how our paths keep crossing when the sky turns dark.\""
            },
            VisualAnchor = $"solo, {concept}, atmospheric portrait, cinematic lighting, sharp focus",
            VoiceModel = "af_heart",
            AvatarPath = "/images/default_avatar.png",
            UpdatedAt = DateTime.UtcNow
        };

        var lore = new List<LorebookEntry>
        {
            new()
            {
                Id = $"lore_{Guid.NewGuid().ToString("N")[..8]}",
                CardId = cardId,
                Title = "Origin & Identity",
                Keywords = words.Take(3).DefaultIfEmpty(titleName).ToList(),
                Content = $"{titleName} is shaped by their core premise: {concept}.",
                Priority = 110,
                Constant = true,
                Recursive = true,
                ScanDepth = 4,
                Enabled = true
            },
            new()
            {
                Id = $"lore_{Guid.NewGuid().ToString("N")[..8]}",
                CardId = cardId,
                Title = loc,
                Keywords = new List<string> { loc, "sanctuary", "door", "parchment" },
                Content = $"{loc} serves as a hidden crossroads where oaths, secrets, and dangerous bargains unfold.",
                Priority = 100,
                Recursive = true,
                ScanDepth = 4,
                Enabled = true
            }
        };

        return (card, loc, outfit, lore);
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
}
