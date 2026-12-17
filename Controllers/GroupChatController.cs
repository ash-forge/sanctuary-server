using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Chat;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

public record CreateGroupChatRequest(string GroupId, string Title, List<string> CardIds);
public record SendGroupMessageRequest(string GroupId, string Message);

[ApiController]
[Route("api/groupchat")]
public class GroupChatController : ControllerBase
{
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;

    public GroupChatController(Database db, LocalInferenceEngine ai)
    {
        _db = db;
        _ai = ai;
    }

    [HttpPost("create")]
    public async Task<IActionResult> CreateGroupChat([FromBody] CreateGroupChatRequest req)
    {
        if (req == null || req.CardIds == null || req.CardIds.Count == 0)
        {
            return BadRequest(new { error = "At least one companion card ID is required." });
        }

        var groupId = string.IsNullOrWhiteSpace(req.GroupId) ? Guid.NewGuid().ToString() : req.GroupId;
        await _db.CreateGroupChat(groupId, req.Title ?? "Romantic Companion Lounge", req.CardIds);

        return Ok(new { ok = true, groupId = groupId, title = req.Title, members = req.CardIds });
    }

    [HttpGet("messages/{groupId}")]
    public async Task<IActionResult> GetGroupMessages(string groupId)
    {
        var msgs = await _db.GetGroupMessages(groupId);
        return Ok(msgs);
    }

    [HttpPost("send")]
    public async Task<IActionResult> SendGroupMessage([FromBody] SendGroupMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Message)) return BadRequest("Message is required.");

        var groupId = string.IsNullOrWhiteSpace(req.GroupId) ? "default_lounge" : req.GroupId;
        await _db.AddGroupMessage(groupId, "user", "Daniel", req.Message);

        var members = await _db.GetGroupMembers(groupId);
        var allCards = await _db.GetCards();
        var memberCards = allCards.Where(c => members.Contains(c.Id)).ToList();

        if (memberCards.Count == 0)
        {
            memberCards.Add(new CharacterCard { Id = "default_card", Name = "Riley Jensen" });
        }

        var responses = new List<object>();
        var otherMembers = string.Join(", ", memberCards.Select(c => c.Name));

        // Multi-companion turn-taking generation
        var userProfile = await _db.GetUserProfile();
        foreach (var card in memberCards)
        {
            var systemPrompt = SanctuaryPromptBuilder.BuildSystemPrompt(card, userProfile.UserName, profile: userProfile) +
                $"\n\n[SHARED GROUP LOUNGE SCENARIO]\nYou are currently in a shared room with {userProfile.UserName} and your fellow companions: {otherMembers}. React naturally to both {userProfile.UserName} and the other companions in the room.";
            
            var reply = await _ai.GenerateResponseAsync(systemPrompt, req.Message);
            await _db.AddGroupMessage(groupId, card.Id, card.Name, reply);
            responses.Add(new { cardId = card.Id, senderName = card.Name, reply });
        }

        return Ok(new { ok = true, groupId, userMessage = req.Message, companionReplies = responses });
    }
}
