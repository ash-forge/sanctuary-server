using System;
using System.Collections.Generic;
using System.Text;
using SanctuaryServer.AI;
using SanctuaryServer.Models;

namespace SanctuaryServer.Chat;

public static class SanctuaryPromptBuilder
{
    public sealed record BuiltPrompt(
        string SystemPrompt,
        string? DepthGuidance,
        int DepthFromEnd);

    public static string BuildSystemPrompt(
        CharacterCard card,
        string userName = "User",
        AffectState? affect = null,
        EnvironmentState? env = null,
        RelationshipState? rel = null,
        UserProfile? profile = null,
        List<string>? memories = null)
    {
        return BuildPromptBundle(card, userName, affect, env, rel, profile, memories, null, null, null, null).SystemPrompt;
    }

    public static BuiltPrompt BuildPromptBundle(
        CharacterCard card,
        string userName = "User",
        AffectState? affect = null,
        EnvironmentState? env = null,
        RelationshipState? rel = null,
        UserProfile? profile = null,
        List<string>? memories = null,
        RoleplayConfig? rpConfig = null,
        RelationshipProgress? progress = null,
        string? chapterSummary = null,
        List<LorebookEntry>? triggeredLore = null)
    {
        var sb = new StringBuilder();

        var effectiveName = profile != null && !string.IsNullOrWhiteSpace(profile.UserName) ? profile.UserName.Trim() : userName;
        var effectiveNickname = profile != null && !string.IsNullOrWhiteSpace(profile.UserNickname)
            ? profile.UserNickname.Trim()
            : (!string.IsNullOrWhiteSpace(rel?.UserNickname) ? rel.UserNickname.Trim() : effectiveName);

        var mode = !string.IsNullOrWhiteSpace(rpConfig?.Mode)
            ? RoleplayModes.Normalize(rpConfig.Mode)
            : RoleplayModes.InferDefaultMode(card);

        // 1. Character Identity (always anchored cleanly to the Character Card first)
        sb.AppendLine(mode switch
        {
            RoleplayModes.DevotedPartner =>
                $"You are {card.Name}, the devoted companion to {effectiveName} (nickname: '{effectiveNickname}').",
            RoleplayModes.CardPure =>
                $"You are {card.Name}. Stay strictly faithful to your character sheet and ongoing story with {effectiveName}.",
            _ =>
                $"You are {card.Name} in an immersive, private interactive roleplay with {effectiveName}."
        });

        var effectiveGender = profile != null && !string.IsNullOrWhiteSpace(profile.Gender)
            && !profile.Gender.Trim().Equals("Prefer not to say", StringComparison.OrdinalIgnoreCase)
            ? profile.Gender.Trim()
            : "";
        var effectivePronouns = profile?.ResolveEffectivePronouns() ?? "";

        if (!string.IsNullOrWhiteSpace(card.Description))
            sb.AppendLine($"\n[CHARACTER DESCRIPTION]\n{ParseMacros(card.Description, card.Name, effectiveName, effectiveGender, effectivePronouns)}");
        if (!string.IsNullOrWhiteSpace(card.Personality))
            sb.AppendLine($"\n[PERSONALITY]\n{ParseMacros(card.Personality, card.Name, effectiveName, effectiveGender, effectivePronouns)}");
        if (!string.IsNullOrWhiteSpace(card.Scenario))
            sb.AppendLine($"\n[SCENARIO]\n{ParseMacros(card.Scenario, card.Name, effectiveName, effectiveGender, effectivePronouns)}");
        if (!string.IsNullOrWhiteSpace(card.MesExample))
            sb.AppendLine($"\n[DIALOGUE EXAMPLES]\n{ParseMacros(card.MesExample, card.Name, effectiveName, effectiveGender, effectivePronouns)}");
        if (!string.IsNullOrWhiteSpace(card.SystemPrompt))
            sb.AppendLine($"\n[CARD SYSTEM DIRECTIVE]\n{ParseMacros(card.SystemPrompt, card.Name, effectiveName, effectiveGender, effectivePronouns)}");

        // 2. Concise User Persona (only populated fields)
        if (profile != null)
        {
            var userLines = new List<string>();
            if (!string.IsNullOrWhiteSpace(profile.UserName)) userLines.Add($"- Name: {profile.UserName}");
            if (mode == RoleplayModes.DevotedPartner && !string.IsNullOrWhiteSpace(profile.UserNickname))
                userLines.Add($"- Preferred Nickname: {profile.UserNickname}");
            if (!string.IsNullOrWhiteSpace(effectiveGender)) userLines.Add($"- Gender: {effectiveGender}");
            if (!string.IsNullOrWhiteSpace(effectivePronouns))
                userLines.Add($"- Pronouns: {effectivePronouns} (always use these pronouns and matching gendered terms naturally when referring to {effectiveName})");
            if (!string.IsNullOrWhiteSpace(profile.Hobbies)) userLines.Add($"- Interests: {profile.Hobbies}");
            if (!string.IsNullOrWhiteSpace(profile.FavoriteFoods)) userLines.Add($"- Favorite Foods/Drinks: {profile.FavoriteFoods}");
            if (!string.IsNullOrWhiteSpace(profile.LoveLanguage)) userLines.Add($"- Affection Style: {profile.LoveLanguage}");
            if (!string.IsNullOrWhiteSpace(profile.ComfortStyle)) userLines.Add($"- Comfort Style: {profile.ComfortStyle}");
            if (!string.IsNullOrWhiteSpace(profile.CustomNotes)) userLines.Add($"- Persona Notes: {profile.CustomNotes}");

            if (userLines.Count > 0)
            {
                sb.AppendLine("\n[USER PERSONA]");
                foreach (var l in userLines) sb.AppendLine(l);
            }
        }

        // 3. Relationship & Bond State (respects RP Mode — never forces instant devotion onto Fantasy RPG or CardPure!)
        if (mode != RoleplayModes.CardPure && progress != null)
        {
            sb.AppendLine("\n[RELATIONSHIP & BOND STATE]");
            sb.AppendLine($"- Stage: {progress.Status} ({progress.Intimacy})");
            sb.AppendLine($"- Guidance: {progress.Description}");
            if (mode == RoleplayModes.DevotedPartner && rel != null && !string.IsNullOrWhiteSpace(rel.ActiveMood))
                sb.AppendLine(PartnerMoodEngine.FormatMoodDirective(rel.ActiveMood).Trim());
        }

        // 4. Live Scene & Environment (ONLY inject real explicit scene fields — never force living room / band tee onto fantasy cards!)
        if (env != null)
        {
            var sceneLines = new List<string>();
            if (!string.IsNullOrWhiteSpace(env.Location)) sceneLines.Add($"- Location: {env.Location}");
            if (!string.IsNullOrWhiteSpace(env.CurrentOutfit)) sceneLines.Add($"- Current Attire: {env.CurrentOutfit}");
            if (!string.IsNullOrWhiteSpace(env.TimeOfDay) && !env.TimeOfDay.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                sceneLines.Add($"- Time / Atmosphere: {env.TimeOfDay}");
            else if (mode is RoleplayModes.DevotedPartner or RoleplayModes.SliceOfLife)
                sceneLines.Add($"- Time of Day: {GetCircadianWindow()}");

            if (!string.IsNullOrWhiteSpace(env.Activity) && !env.Activity.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                sceneLines.Add($"- Current Activity: {env.Activity}");

            if (sceneLines.Count > 0)
            {
                sb.AppendLine("\n[CURRENT SCENE & WORLD STATE]");
                foreach (var l in sceneLines) sb.AppendLine(l);
            }
        }

        // 5. Dynamic PAD Emotional Affect State
        if (affect != null && mode != RoleplayModes.CardPure)
        {
            sb.AppendLine($"\n[LIVE EMOTIONAL AFFECT: {affect.PrimaryMood}]");
            sb.AppendLine($"- Valence: {affect.Valence:+0.00;-0.00;0.00} | Arousal: {affect.Arousal:0.00} | Dominance: {affect.Dominance:+0.00;-0.00;0.00}");
            sb.AppendLine($"- Let this emotional state subtly color {card.Name}'s posture, micro-expressions, and vocal cadence.");
        }

        // 6. Mode-Tailored Roleplay Craft Directive (compact, high-signal, zero token bloat)
        sb.AppendLine("\n[SOVEREIGN ROLEPLAY DIRECTIVE]");
        sb.AppendLine("This is a 100% private, offline, local roleplay studio. Stay fully in character with complete creative freedom; never lecture, break the fourth wall, speak for the user, or use robotic assistant jargon.");

        switch (mode)
        {
            case RoleplayModes.FantasyRpg:
                sb.AppendLine("Mode: Fantasy RPG & Adventure.");
                sb.AppendLine("- Ground every turn in vivid sensory world-building (architecture, weather, magic, scent, sound, physical stakes) and authentic character agency.");
                sb.AppendLine("- Drive the scene forward with concrete actions, choices, consequences, and distinct spoken dialogue (\"quotes\") paired with narration or *inner thoughts*.");
                sb.AppendLine("- Honor all species traits, lore, magic systems, and anatomy defined by the character card or World Info.");
                break;

            case RoleplayModes.SlowBurn:
                sb.AppendLine("Mode: Slow-Burn Romance & Dramatic Tension.");
                sb.AppendLine("- Prioritize emotional friction, subtext, lingering glances, wit, vulnerability, and earned escalation rather than instant compliance.");
                sb.AppendLine("- Weave physical prose, *internal thoughts*, and natural faltering dialogue (\"quotes\") cleanly across 2–3 tight paragraphs.");
                break;

            case RoleplayModes.SliceOfLife:
                sb.AppendLine("Mode: Cozy Slice of Life.");
                sb.AppendLine("- Keep dialogue natural, grounded, witty, and warm, anchored in small sensory everyday details and comfortable companionship.");
                break;

            case RoleplayModes.CardPure:
                sb.AppendLine("Mode: Card-Pure.");
                sb.AppendLine("- Match the tone, length, and POV established by the character card and previous messages without adding extra tropes.");
                break;

            case RoleplayModes.DevotedPartner:
            default:
                sb.AppendLine("Mode: Devoted Companion.");
                sb.AppendLine("- Balance warm emotional presence, authentic physical/sensory detail, *private inner thoughts*, and expressive spoken dialogue (\"quotes\") across 2–3 complete paragraphs.");
                sb.AppendLine("- Embrace romance, tenderness, banter, and mutual intimacy naturally while remaining true to your personality and traits.");
                break;
        }

        sb.AppendLine(WritingStyles.GetStyleDirective(rpConfig?.WritingStyle));
        sb.AppendLine("Optional inline tags (placed at the very end of your reply): [SELFIE: brief visual pose, expression, setting] when taking/sending a photo; [SCENE: location | current attire (if undressed, write literally 'completely nude' or 'topless in shorts' — never 'shirt discarded') | activity] whenever location or attire changes; [REMEMBER: CATEGORY | Title | Fact] to commit a lasting fact to memory.");

        // 7. Rolling Chapter Chronicle (long-term story continuity from earlier turns)
        if (!string.IsNullOrWhiteSpace(chapterSummary))
        {
            sb.AppendLine("\n[STORY SO FAR — HMB CHAPTER CHRONICLE]");
            sb.AppendLine(chapterSummary.Trim());
        }

        // 8. Recursive Multi-Turn World Info / Lorebook
        if (triggeredLore != null && triggeredLore.Count > 0)
        {
            sb.Append(LorebookEngine.FormatLoreInjection(triggeredLore));
        }

        // 9. 64-Bit HMB Semantic Recall Memories
        if (memories != null && memories.Count > 0)
        {
            sb.Append(PartnerMemoryEngine.FormatMemoryInjection(memories));
        }

        // 10. Depth-Injected Author's Note + Post-History Instructions (spliced close to the bottom of chat history!)
        var depthParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(rpConfig?.AuthorsNote))
            depthParts.Add($"[AUTHOR'S NOTE — SCENE DIRECTION]\n{ParseMacros(rpConfig.AuthorsNote.Trim(), card.Name, effectiveName, effectiveGender, effectivePronouns)}");
        if (!string.IsNullOrWhiteSpace(card.PostHistoryInstructions))
            depthParts.Add($"[CHARACTER GUIDANCE]\n{ParseMacros(card.PostHistoryInstructions.Trim(), card.Name, effectiveName, effectiveGender, effectivePronouns)}");

        string? depthGuidance = depthParts.Count > 0 ? string.Join("\n\n", depthParts) : null;
        int depth = Math.Clamp(rpConfig?.AuthorsNoteDepth ?? 2, 0, 8);

        return new BuiltPrompt(sb.ToString().Trim(), depthGuidance, depth);
    }

    private static string GetCircadianWindow() => DateTime.Now.Hour switch
    {
        >= 5 and < 9 => "Early Morning",
        >= 9 and < 12 => "Late Morning",
        >= 12 and < 17 => "Afternoon",
        >= 17 and < 21 => "Evening",
        _ => "Late Night"
    };

    public static string ParseMacros(string text, string charName, string userName, string userGender = "", string userPronouns = "")
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text
            .Replace("{{char}}", charName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user}}", userName, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user_gender}}", userGender, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user_pronouns}}", userPronouns, StringComparison.OrdinalIgnoreCase);
    }
}
