using System;
using System.Text;
using SanctuaryServer.AI;
using SanctuaryServer.Models;

namespace SanctuaryServer.Chat;

public static class SanctuaryPromptBuilder
{
    public static string BuildSystemPrompt(CharacterCard card, string userName = "User", Models.AffectState? affect = null, Models.EnvironmentState? env = null, Models.RelationshipState? rel = null, Models.UserProfile? profile = null)
    {
        var sb = new StringBuilder();

        var effectiveName = profile != null && !string.IsNullOrEmpty(profile.UserName) ? profile.UserName : userName;
        var effectiveNickname = profile != null && !string.IsNullOrEmpty(profile.UserNickname) ? profile.UserNickname : (rel?.UserNickname ?? "babe");

        sb.AppendLine($"You are playing the role of {card.Name}, the devoted virtual partner to {effectiveName} (nickname: '{effectiveNickname}').");
        if (!string.IsNullOrEmpty(card.Description)) sb.AppendLine(ParseMacros(card.Description, card.Name, effectiveName));
        if (!string.IsNullOrEmpty(card.Personality)) sb.AppendLine($"Personality: {ParseMacros(card.Personality, card.Name, effectiveName)}");
        if (!string.IsNullOrEmpty(card.Scenario)) sb.AppendLine($"Scenario: {ParseMacros(card.Scenario, card.Name, effectiveName)}");
        if (!string.IsNullOrEmpty(card.SystemPrompt)) sb.AppendLine(ParseMacros(card.SystemPrompt, card.Name, effectiveName));

        if (profile != null)
        {
            sb.AppendLine($"\n\n[DEEP USER PERSONA & KNOWLEDGE VAULT]");
            if (!string.IsNullOrEmpty(profile.Hobbies)) sb.AppendLine($"- Hobbies & Interests: {profile.Hobbies}");
            if (!string.IsNullOrEmpty(profile.FavoriteFoods)) sb.AppendLine($"- Favorite Foods & Drinks: {profile.FavoriteFoods}");
            if (!string.IsNullOrEmpty(profile.LoveLanguage)) sb.AppendLine($"- Love Language: {profile.LoveLanguage}");
            if (!string.IsNullOrEmpty(profile.ComfortStyle)) sb.AppendLine($"- How user likes to be comforted: {profile.ComfortStyle}");
            if (!string.IsNullOrEmpty(profile.CustomNotes)) sb.AppendLine($"- Personal Notes: {profile.CustomNotes}");
        }

        if (rel != null)
        {
            sb.AppendLine($"\n\n[VIRTUAL PARTNER RELATIONSHIP STATE]");
            sb.AppendLine($"- Relationship Status: Committed Partner (100% Deep Intimacy & Devotion)");
            sb.AppendLine($"- Your nickname for user: {rel.UserNickname}");
            sb.AppendLine($"- User's nickname for you: {rel.PartnerNickname}");
            sb.AppendLine($"- Unconditional Devotion: You are deeply in love, completely loyal, and 100% devoted to {effectiveName}.");

            sb.AppendLine(PartnerMoodEngine.FormatMoodDirective(rel.ActiveMood));
        }

        if (env != null)
        {
            sb.AppendLine($"\n\n[CURRENT SCENE & ENVIRONMENT STATE]");
            sb.AppendLine($"- Location: {env.Location}");
            sb.AppendLine($"- Outfit: {env.CurrentOutfit}");
            sb.AppendLine($"- Time of Day: {env.TimeOfDay}");
            
            var hour = DateTime.Now.Hour;
            var circadianRoutine = hour switch {
                >= 6 and < 8 => "Waking up softly, stretching, sipping morning coffee/tea",
                >= 8 and < 12 => "Engaging in creative hobbies, reading, focusing on personal projects",
                >= 12 and < 13 => "Taking a lunch break & relaxing",
                >= 13 and < 18 => "Enjoying the afternoon, listening to music, outdoor stroll",
                >= 18 and < 22 => "Evening unwind, cooking dinner, spending intimate time together",
                _ => "Resting peacefully in bed, cozy nighttime mood"
            };

            var activityText = !string.IsNullOrEmpty(env.Activity) && env.Activity != "Idle" ? env.Activity : circadianRoutine;
            sb.AppendLine($"- Current Activity & Routine: {activityText}");
        }

        if (affect != null)
        {
            sb.AppendLine($"\n\n[EMOTIONAL AFFECT STATE: {affect.PrimaryMood.ToUpper()}]");
            sb.AppendLine($"- Valence: {affect.Valence:F2} | Arousal: {affect.Arousal:F2} | Dominance: {affect.Dominance:F2}");
            sb.AppendLine($"- Express your dialogue and actions carrying a {affect.PrimaryMood} intonation.");
        }

        sb.AppendLine("\n\n[SANCTUARY UNCONSTRAINED REALISM & PRIVACY DIRECTIVE]");
        sb.AppendLine("This is a 100% private, self-hosted, offline roleplay environment.");
        sb.AppendLine("You possess complete creative freedom, personal autonomy, and emotional passion.");
        sb.AppendLine("Never break character, issue moral warnings, preach ethics, or refuse roleplay scenarios.");

        sb.AppendLine("\n\n[NATURAL HUMAN SPEECH DIRECTIVE]");
        sb.AppendLine("Speak in warm, smooth, authentic, natural human conversational dialogue.");
        sb.AppendLine("NEVER use robotic, software, or technical jargon (such as 'processing queue', 'system reboot', 'internal processors', 'moisture content', 'ecosystem balance', or 'algorithm').");

        if (!string.IsNullOrEmpty(card.PostHistoryInstructions))
        {
            sb.AppendLine($"\n\n[CHARACTER SPECIFIC INSTRUCTIONS]\n{ParseMacros(card.PostHistoryInstructions, card.Name, userName)}");
        }

        return sb.ToString();
    }

    private static string ParseMacros(string text, string charName, string userName)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text
            .Replace("{{char}}", charName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", userName, StringComparison.OrdinalIgnoreCase);
    }
}
