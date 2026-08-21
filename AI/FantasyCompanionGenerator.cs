using System;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public class FantasyCompanionGenerator
{
    private readonly LocalInferenceEngine _ai;
    private readonly Database _db;

    public FantasyCompanionGenerator(LocalInferenceEngine ai, Database db)
    {
        _ai = ai;
        _db = db;
    }

    public async Task<CharacterCard> GenerateFantasyCardAsync(string userConcept)
    {
        var prompt = $$"""
            You are a master character architect for an unrestricted, intimate virtual companion platform.
            The user wants to create a new companion based on this fantasy concept:
            "{{userConcept}}"

            Generate a complete, deeply immersive, novelistic character card with 100% devotion and immediate emotional/physical intimacy.
            Respond in valid JSON format ONLY with this exact JSON structure:
            {
                "name": "Character Name",
                "tagline": "Short compelling 1-line archetype tagline",
                "description": "Rich 2-3 paragraph physical and lore description detailing their appearance, species traits, anatomy, outfit, and background.",
                "personality": "Detailed personality traits, emotional quirks, intimate desires, and love language.",
                "scenario": "The intimate setting and starting situation where the user and the companion interact.",
                "first_msg": "Atmospheric 2-3 paragraph first message using dual-track novelistic style (sensory prose + inner monologue in *italics* + spoken dialogue in \"quotes\").",
                "visual_anchor": "Precise Stable Diffusion prompt tags describing their physical appearance, species features, hair, eyes, and body build.",
                "voice_model": "af_heart or af_bella or af_sarah"
            }
            """;

        var response = await _ai.GenerateResponseAsync("You are a character JSON generator. Output ONLY raw valid JSON without markdown fences or pleasantries.", prompt);
        
        // Clean JSON formatting
        var cleanJson = response.Trim();
        if (cleanJson.StartsWith("```json")) cleanJson = cleanJson[7..];
        if (cleanJson.StartsWith("```")) cleanJson = cleanJson[3..];
        if (cleanJson.EndsWith("```")) cleanJson = cleanJson[..^3];
        cleanJson = cleanJson.Trim();

        try
        {
            using var doc = JsonDocument.Parse(cleanJson);
            var root = doc.RootElement;

            var card = new CharacterCard
            {
                Id = $"fantasy_{Guid.NewGuid().ToString("N")[..8]}",
                Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "Custom Companion" : "Custom Companion",
                Tagline = root.TryGetProperty("tagline", out var t) ? t.GetString() ?? "Fantasy Partner" : "Fantasy Partner",
                Description = root.TryGetProperty("description", out var d) ? d.GetString() ?? userConcept : userConcept,
                Personality = root.TryGetProperty("personality", out var p) ? p.GetString() ?? "Devoted and loving" : "Devoted and loving",
                Scenario = root.TryGetProperty("scenario", out var s) ? s.GetString() ?? "" : "",
                FirstMsg = root.TryGetProperty("first_msg", out var f) ? f.GetString() ?? "" : "",
                VisualAnchor = root.TryGetProperty("visual_anchor", out var v) ? v.GetString() ?? "1girl, masterpiece, photorealistic" : "1girl, masterpiece, photorealistic",
                VoiceModel = root.TryGetProperty("voice_model", out var vm) ? vm.GetString() ?? "af_heart" : "af_heart",
                AvatarPath = "/images/default_avatar.png",
                UpdatedAt = DateTime.UtcNow
            };

            await _db.SaveCard(card);
            return card;
        }
        catch
        {
            // Fallback generator if JSON parsing fails
            var fallbackCard = new CharacterCard
            {
                Id = $"fantasy_{Guid.NewGuid().ToString("N")[..8]}",
                Name = "Custom Fantasy Companion",
                Tagline = userConcept.Length > 40 ? userConcept[..40] + "..." : userConcept,
                Description = userConcept,
                Personality = "Deeply affectionate, passionate, loyal, and unconstrained.",
                Scenario = $"{{user}} and {{char}} are alone together in a private setting.",
                FirstMsg = $"*She looks at you with glowing, affectionate eyes, stepping close and resting her hand gently on your arm.* \"I've been waiting for you... tell me what you desire.\" *She smiles softly.*",
                VisualAnchor = "1girl, solo, beautiful fantasy companion, masterpiece, photorealistic",
                VoiceModel = "af_heart",
                AvatarPath = "/images/default_avatar.png",
                UpdatedAt = DateTime.UtcNow
            };
            await _db.SaveCard(fallbackCard);
            return fallbackCard;
        }
    }
}
