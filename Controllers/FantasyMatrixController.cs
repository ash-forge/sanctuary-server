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
    string? BodyTypeId,
    string? ScenarioId,
    string? DynamicId,
    string? WardrobeId,
    string? CustomName,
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
            wardrobes = FantasyMatrix.Wardrobes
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

        return Ok(new
        {
            speciesId = species.Id,
            bodyTypeId = bodyType.Id,
            scenarioId = scenario.Id,
            dynamicId = dynamic.Id,
            wardrobeId = wardrobe.Id,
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

        var name = string.IsNullOrWhiteSpace(dto.CustomName) ? $"{species.Name.Split(' ')[0]}" : dto.CustomName.Trim();

        var cardConcept = $"{name} is a {species.Name} with a {bodyType.Name} body ({bodyType.Description}). Her personality is {dynamic.Name} ({dynamic.Description}). She is currently wearing {wardrobe.Name} in this scenario: {scenario.StarterPrompt}";

        var generator = new FantasyCompanionGenerator(_ai, _db);
        var card = await generator.GenerateFantasyCardAsync(cardConcept);

        // Enhance visual anchor with exact matrix tags
        card.VisualAnchor = $"{species.VisualTags}, {bodyType.VisualTags}, {wardrobe.VisualTags}, masterpiece, photorealistic";
        card.VoiceModel = species.DefaultVoice;
        card.Scenario = scenario.StarterPrompt;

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

        card.VisualAnchor = $"{species.VisualTags}, {bodyType.VisualTags}, {wardrobe.VisualTags}, masterpiece, photorealistic";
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
