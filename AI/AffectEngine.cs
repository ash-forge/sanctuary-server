using System;
using System.Text.RegularExpressions;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public sealed record SceneTagUpdate(string? Location, string? Outfit, string? Activity);

/// <summary>
/// Dynamic PAD (Pleasure/Valence, Arousal, Dominance) emotional affect tracker and
/// inline [SCENE: location | outfit | activity] parser for living fantasy worlds.
/// </summary>
public static class AffectEngine
{
    private static readonly Regex SceneTagRegex = new(
        @"\[SCENE:\s*([^\]]+)\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static AffectState EvolveAffect(AffectState? current, string cardId, string userMessage, string? assistantReply = null)
    {
        var state = current ?? new AffectState
        {
            CardId = cardId,
            PrimaryMood = "Attentive",
            Valence = 0.25,
            Arousal = 0.40,
            Dominance = 0.05
        };

        // Gentle regression toward calm baseline so emotions evolve naturally instead of pinning permanently
        double v = state.Valence * 0.82 + 0.15 * 0.18;
        double a = state.Arousal * 0.80 + 0.40 * 0.20;
        double d = state.Dominance * 0.85;

        var combined = $"{userMessage} {assistantReply ?? ""}".ToLowerInvariant();

        // Warmth / joy / tenderness / affection
        if (ContainsAny(combined, "love", "kiss", "hug", "smile", "warm", "thank", "laugh", "gentle", "sweet", "safe", "trust", "beautiful", "darling", "babe"))
        {
            v += 0.22;
            a += 0.08;
        }

        // Passion / excitement / intensity / desire
        if (ContainsAny(combined, "passion", "breathless", "heart racing", "desire", "moan", "whisper", "shiver", "flame", "fire", "pull close", "press against"))
        {
            v += 0.18;
            a += 0.28;
        }

        // Combat / danger / adrenaline / tension
        if (ContainsAny(combined, "blade", "sword", "attack", "ambush", "dragon", "spell", "blood", "danger", "guard", "run", "fight", "battle", "trap", "shadow"))
        {
            a += 0.30;
            d += 0.15;
            v -= 0.08;
        }

        // Sadness / vulnerability / fear / hurt
        if (ContainsAny(combined, "cry", "tears", "sorry", "afraid", "scared", "lonely", "hurt", "grief", "lost", "trembl", "broken", "nightmare"))
        {
            v -= 0.28;
            a -= 0.05;
            d -= 0.18;
        }

        // Anger / defiance / rivalry
        if (ContainsAny(combined, "betray", "furious", "angry", "liar", "hate", "glare", "snarl", "how dare", "shut up", "enemy"))
        {
            v -= 0.32;
            a += 0.26;
            d += 0.22;
        }

        // Playful / teasing / amused
        if (ContainsAny(combined, "tease", "smirk", "grin", "wink", "joke", "haha", "chuckle", "playful", "mischief", "banter"))
        {
            v += 0.18;
            a += 0.12;
            d += 0.08;
        }

        // Mystery / awe / quiet wonder
        if (ContainsAny(combined, "ancient", "moonlight", "starlight", "secret", "ruins", "prophecy", "quiet", "peaceful", "calm", "breathe"))
        {
            a -= 0.10;
            v += 0.08;
        }

        state.CardId = cardId;
        state.Valence = Math.Clamp(v, -1.0, 1.0);
        state.Arousal = Math.Clamp(a, 0.05, 1.0);
        state.Dominance = Math.Clamp(d, -1.0, 1.0);
        state.PrimaryMood = ClassifyMood(state.Valence, state.Arousal, state.Dominance);
        state.UpdatedAt = DateTime.UtcNow;
        return state;
    }

    public static string ClassifyMood(double valence, double arousal, double dominance)
    {
        if (valence >= 0.45 && arousal >= 0.65) return dominance >= 0.15 ? "Bold & Passionate" : "Breathless & Devoted";
        if (valence >= 0.35 && arousal >= 0.45) return dominance >= 0.10 ? "Playful & Teasing" : "Warm & Affectionate";
        if (valence >= 0.20 && arousal < 0.45) return "Serene & Tender";
        if (valence <= -0.35 && arousal >= 0.60) return dominance >= 0.05 ? "Fierce & Defiant" : "Anxious & Guarded";
        if (valence <= -0.30 && arousal < 0.60) return "Melancholic & Vulnerable";
        if (arousal >= 0.68) return dominance >= 0.10 ? "Alert & Battle-Ready" : "Tense & Vigilant";
        if (dominance >= 0.25) return "Confident & Composed";
        return "Intrigued & Present";
    }

    /// <summary>
    /// Extracts an optional inline [SCENE: location | outfit | activity] tag emitted at the end of a reply,
    /// stripping the raw tag cleanly from visible chat text.
    /// </summary>
    public static (string CleanedReply, SceneTagUpdate? Update) ExtractSceneTag(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return (reply ?? "", null);
        var match = SceneTagRegex.Match(reply);
        if (!match.Success) return (reply, null);

        var parts = match.Groups[1].Value.Split('|');
        string? CleanPart(int idx)
        {
            if (idx >= parts.Length) return null;
            var s = parts[idx].Trim();
            if (string.IsNullOrWhiteSpace(s) || s == "-" || s.Equals("unchanged", StringComparison.OrdinalIgnoreCase) || s.Equals("same", StringComparison.OrdinalIgnoreCase))
                return null;
            return s.Length > 140 ? s[..140] : s;
        }

        var update = new SceneTagUpdate(CleanPart(0), CleanPart(1), CleanPart(2));
        var cleaned = SceneTagRegex.Replace(reply, "").Trim();
        bool hasAny = update.Location != null || update.Outfit != null || update.Activity != null;
        return (cleaned, hasAny ? update : null);
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (var t in terms)
        {
            if (text.Contains(t, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
