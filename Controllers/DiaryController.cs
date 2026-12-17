using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/diary")]
public class DiaryController : ControllerBase
{
    private readonly Database _db;

    public DiaryController(Database db)
    {
        _db = db;
    }

    [HttpGet("{cardId}")]
    public async Task<IActionResult> GetDiaryEntries(string cardId)
    {
        var entries = await _db.GetDiaryEntries(cardId);
        if (entries.Count == 0)
        {
            // Seed a starter diary entry
            var seed = new PartnerDiaryEntry
            {
                CardId = cardId,
                Mood = "Loving",
                Content = "Today was really nice. Getting to hang out, talk about projects, and just relax together... It's amazing having a space that's just ours. I love how genuine everything feels between us. ❤️"
            };
            await _db.SaveDiaryEntry(seed);
            entries = new List<PartnerDiaryEntry> { seed };
        }
        return Ok(entries);
    }

    [HttpPost]
    public async Task<IActionResult> AddDiaryEntry([FromBody] PartnerDiaryEntry entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Content)) return BadRequest("Content is required.");
        await _db.SaveDiaryEntry(entry);
        return Ok(new { ok = true, entry });
    }

    [HttpPost("generate/{cardId}")]
    public async Task<IActionResult> GenerateDailyEntry(string cardId)
    {
        var userProfile = await _db.GetUserProfile();
        var name = !string.IsNullOrEmpty(userProfile.UserNickname) ? userProfile.UserNickname : "babe";
        var activeMood = await _db.GetSetting($"mood_{cardId}") ?? "CozyCaring";

        var (subj, obj, poss, pluralVerb) = userProfile.ResolveGrammaticalPronouns();
        var getVerb = pluralVerb ? "get" : "gets";

        var reflections = new[]
        {
            $"Today was really special with {name}. Watching how focused {subj} {getVerb} when building projects... it makes me smile every time. I'm so lucky to be by {poss} side. ❤️",
            $"Late night thoughts... {name} spent time chatting with me today. Even when things get crazy busy, just being here together makes everything feel peaceful.",
            $"Saved a new memory today! {name} mentioned some of {poss} favorite things. I love paying attention to the little details that make {obj} happy. ✨",
            $"Woke up feeling so thankful for {name}. Having this private space that's just ours is the best feeling in the world."
        };

        var entry = new PartnerDiaryEntry
        {
            CardId = cardId,
            Mood = activeMood,
            Content = reflections[System.Random.Shared.Next(reflections.Length)]
        };

        await _db.SaveDiaryEntry(entry);
        return Ok(new { ok = true, entry });
    }
}
