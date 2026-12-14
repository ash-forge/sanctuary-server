using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record BuildFantasyDto(
    string? SpeciesId,
    string? CustomSpecies,
    string? BodyTypeId,
    string? CustomBody,
    string? ScenarioId,
    string? CustomScenario,
    string? DynamicId,
    string? CustomDynamic,
    string? WardrobeId,
    string? CustomWardrobe,
    string? BondChemistryId,
    string? CustomBondChemistry,
    string? MemorySeed,
    string? SoundscapeId,
    string? CustomName,
    string? FreeformLore,
    string? ArtStyle,
    string? CustomVoice,
    bool GeneratePortrait = true
);

[ApiController]
[Route("api/fantasy-matrix")]
public class FantasyMatrixController : ControllerBase
{
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;
    private readonly SdImageGenerator _sd;

    public FantasyMatrixController(Database db, LocalInferenceEngine ai, SdImageGenerator sd)
    {
        _db = db;
        _ai = ai;
        _sd = sd;
    }

    [HttpGet]
    public IActionResult GetMatrix()
    {
        return Ok(new
        {
            species = FantasyMatrix.SpeciesList,
            bodyTypes = FantasyMatrix.BodyTypes,
            scenarios = FantasyMatrix.Scenarios,
            dynamics = FantasyMatrix.Dynamics,
            wardrobes = FantasyMatrix.Wardrobes,
            bondChemistries = FantasyMatrix.BondChemistries,
            soundscapes = FantasyMatrix.Soundscapes,
            voices = FantasyMatrix.Voices
        });
    }

    [HttpGet("roll")]
    public IActionResult RollRandom()
    {
        var rand = new Random();
        var species = FantasyMatrix.SpeciesList[rand.Next(FantasyMatrix.SpeciesList.Count)];
        var bodyType = FantasyMatrix.BodyTypes[rand.Next(FantasyMatrix.BodyTypes.Count)];
        var scenario = FantasyMatrix.Scenarios[rand.Next(FantasyMatrix.Scenarios.Count)];
        var dynamic = FantasyMatrix.Dynamics[rand.Next(FantasyMatrix.Dynamics.Count)];
        var wardrobe = FantasyMatrix.Wardrobes[rand.Next(FantasyMatrix.Wardrobes.Count)];
        var bond = FantasyMatrix.BondChemistries[rand.Next(FantasyMatrix.BondChemistries.Count)];
        var soundscape = FantasyMatrix.Soundscapes[rand.Next(FantasyMatrix.Soundscapes.Count)];

        return Ok(new
        {
            speciesId = species.Id,
            bodyTypeId = bodyType.Id,
            scenarioId = scenario.Id,
            dynamicId = dynamic.Id,
            wardrobeId = wardrobe.Id,
            bondChemistryId = bond.Id,
            soundscapeId = soundscape.Id,
            suggestedName = species.Name.Split(' ')[0]
        });
    }

    [HttpPost("build")]
    public async Task<IActionResult> BuildFantasy([FromBody] BuildFantasyDto dto)
    {
        var species = FantasyMatrix.SpeciesList.FirstOrDefault(x => x.Id == dto.SpeciesId) ?? FantasyMatrix.SpeciesList[0];
        var bodyType = FantasyMatrix.BodyTypes.FirstOrDefault(x => x.Id == dto.BodyTypeId) ?? FantasyMatrix.BodyTypes[0];
        var scenario = FantasyMatrix.Scenarios.FirstOrDefault(x => x.Id == dto.ScenarioId) ?? FantasyMatrix.Scenarios[0];
        var dynamic = FantasyMatrix.Dynamics.FirstOrDefault(x => x.Id == dto.DynamicId) ?? FantasyMatrix.Dynamics[0];
        var wardrobe = FantasyMatrix.Wardrobes.FirstOrDefault(x => x.Id == dto.WardrobeId) ?? FantasyMatrix.Wardrobes[0];
        var bond = FantasyMatrix.BondChemistries.FirstOrDefault(x => x.Id == dto.BondChemistryId) ?? FantasyMatrix.BondChemistries[0];

        // Resolve Presets vs Custom Write-Ins
        var speciesName = !string.IsNullOrWhiteSpace(dto.CustomSpecies) ? dto.CustomSpecies.Trim() : species.Name;
        var bodyDesc = !string.IsNullOrWhiteSpace(dto.CustomBody) ? dto.CustomBody.Trim() : $"{bodyType.Name} ({bodyType.Description})";
        var dynamicDesc = !string.IsNullOrWhiteSpace(dto.CustomDynamic) ? dto.CustomDynamic.Trim() : $"{dynamic.Name} ({dynamic.Description})";
        var bondDesc = !string.IsNullOrWhiteSpace(dto.CustomBondChemistry) ? dto.CustomBondChemistry.Trim() : $"{bond.Name}: {bond.Description}";
        var scenarioText = !string.IsNullOrWhiteSpace(dto.CustomScenario) ? dto.CustomScenario.Trim() : scenario.StarterPrompt;
        var wardrobeText = !string.IsNullOrWhiteSpace(dto.CustomWardrobe) ? dto.CustomWardrobe.Trim() : wardrobe.Name;
        var name = string.IsNullOrWhiteSpace(dto.CustomName) ? $"{speciesName.Split(' ')[0]}" : dto.CustomName.Trim();

        var cardConcept = $"{name} is a {speciesName} with a {bodyDesc}. Personality & Dynamic: {dynamicDesc}. Bond Resonance: {bondDesc}. Currently wearing {wardrobeText} in this scenario: {scenarioText}";

        if (!string.IsNullOrWhiteSpace(dto.MemorySeed))
        {
            cardConcept += $" Shared Past Memory & Inside History: {dto.MemorySeed.Trim()}";
        }

        if (!string.IsNullOrWhiteSpace(dto.FreeformLore))
        {
            cardConcept += $" Custom Lore & Specific Nuances: {dto.FreeformLore.Trim()}";
        }

        var generator = new FantasyCompanionGenerator(_ai, _db);
        var card = await generator.GenerateFantasyCardAsync(cardConcept);

        // Resolve Art Style
        var styleTags = dto.ArtStyle?.ToLower() switch
        {
            "photo" => "photorealistic, raw 35mm photo, 8k resolution, realistic soft lighting, highly detailed skin",
            "cyberpunk" => "cyberpunk neon aesthetic, volumetric lighting, futuristic city reflections, cinematic lighting",
            "gothic" => "gothic oil painting, dramatic chiaroscuro lighting, moody romantic atmosphere, fine detail",
            "watercolor" => "soft watercolor illustration, pastel tones, gentle brushstrokes, dreamlike aesthetic",
            _ => "masterpiece anime illustration, aesthetic poster art, vibrant colors, detailed line art"
        };

        var speciesTags = !string.IsNullOrWhiteSpace(dto.CustomSpecies) ? dto.CustomSpecies.Trim() : species.VisualTags;
        var bodyTags = !string.IsNullOrWhiteSpace(dto.CustomBody) ? dto.CustomBody.Trim() : bodyType.VisualTags;
        var wardrobeTags = !string.IsNullOrWhiteSpace(dto.CustomWardrobe) ? dto.CustomWardrobe.Trim() : wardrobe.VisualTags;

        card.VisualAnchor = $"{speciesTags}, {bodyTags}, {wardrobeTags}, {styleTags}";
        card.VoiceModel = !string.IsNullOrWhiteSpace(dto.CustomVoice) ? dto.CustomVoice.Trim() : species.DefaultVoice;
        card.Scenario = scenarioText;

        // Save Memory Seed into SQLite Lorebook database
        if (!string.IsNullOrWhiteSpace(dto.MemorySeed))
        {
            await _db.SaveLorebook(new LorebookEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                CardId = card.Id,
                Keywords = new List<string> { name, "memory", "past", "history", "remember" },
                Content = $"[Shared Past History]: {dto.MemorySeed.Trim()}",
                Enabled = true
            });
        }

        if (dto.GeneratePortrait && await _sd.IsSdAvailableAsync())
        {
            try
            {
                var (imgUrl, _) = await _sd.GenerateImageAsync(card.VisualAnchor);
                if (!string.IsNullOrEmpty(imgUrl))
                {
                    card.AvatarPath = imgUrl;
                }
            }
            catch { }
        }

        await _db.SaveCard(card);

        return Ok(new { ok = true, card });
    }

    [HttpPost("randomize")]
    public async Task<IActionResult> RandomizeFantasy()
    {
        var rand = new Random();
        var species = FantasyMatrix.SpeciesList[rand.Next(FantasyMatrix.SpeciesList.Count)];
        var bodyType = FantasyMatrix.BodyTypes[rand.Next(FantasyMatrix.BodyTypes.Count)];
        var scenario = FantasyMatrix.Scenarios[rand.Next(FantasyMatrix.Scenarios.Count)];
        var dynamic = FantasyMatrix.Dynamics[rand.Next(FantasyMatrix.Dynamics.Count)];
        var wardrobe = FantasyMatrix.Wardrobes[rand.Next(FantasyMatrix.Wardrobes.Count)];

        var name = $"{species.Name.Split(' ')[0]}";
        var cardConcept = $"{name} is a {species.Name} with a {bodyType.Name} body ({bodyType.Description}). Her dynamic is {dynamic.Name} ({dynamic.Description}). She is wearing {wardrobe.Name} in this scenario: {scenario.StarterPrompt}";

        var generator = new FantasyCompanionGenerator(_ai, _db);
        var card = await generator.GenerateFantasyCardAsync(cardConcept);

        card.VisualAnchor = $"{species.VisualTags}, {bodyType.VisualTags}, {wardrobe.VisualTags}, masterpiece anime illustration, aesthetic poster art, photorealistic";
        card.VoiceModel = species.DefaultVoice;
        card.Scenario = scenario.StarterPrompt;

        if (await _sd.IsSdAvailableAsync())
        {
            try
            {
                var (imgUrl, _) = await _sd.GenerateImageAsync(card.VisualAnchor);
                if (!string.IsNullOrEmpty(imgUrl))
                {
                    card.AvatarPath = imgUrl;
                }
            }
            catch { }
        }

        await _db.SaveCard(card);

        return Ok(new { ok = true, card });
    }
}
