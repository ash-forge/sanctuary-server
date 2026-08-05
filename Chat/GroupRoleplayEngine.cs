using System;
using System.Collections.Generic;
using System.Text;
using SanctuaryServer.Models;

namespace SanctuaryServer.Chat;

public static class GroupRoleplayEngine
{
    public static string BuildGroupPrompt(List<CharacterCard> cards, string sceneDescription, string userName = "User")
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are orchestrating a private multi-character roleplay scene.");
        sb.AppendLine($"Participants in this scene: {string.Join(", ", cards.ConvertAll(c => c.Name))}.");
        sb.AppendLine($"User: {userName}");

        if (!string.IsNullOrEmpty(sceneDescription))
        {
            sb.AppendLine($"\nScene Setting: {sceneDescription}");
        }

        sb.AppendLine("\n[PARTICIPANT PROFILES]");
        foreach (var card in cards)
        {
            sb.AppendLine($"--- {card.Name} ---");
            if (!string.IsNullOrEmpty(card.Personality)) sb.AppendLine($"Personality: {card.Personality}");
            if (!string.IsNullOrEmpty(card.Description)) sb.AppendLine($"Description: {card.Description}");
        }

        sb.AppendLine("\n[SANCTUARY MULTI-CHARACTER ROLEPLAY DIRECTIVE]");
        sb.AppendLine("1. Respond in character with natural dialogue and physical actions.");
        sb.AppendLine("2. Characters can banter with each other as well as interact directly with the user.");
        sb.AppendLine("3. Format character responses clearly using 'Character Name: Dialogue *action*'.");
        sb.AppendLine("4. NEVER use robotic or software jargon. Speak smoothly as real human companions.");

        return sb.ToString();
    }
}
