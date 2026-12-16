using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SanctuaryServer.AI;

/// <summary>
/// Tracks live clothing/attire state changes from both explicit [SCENE: ...] / [OUTFIT: ...] tags
/// and natural-language roleplay prose (including literary phrasing and mutual user-initiated undressing),
/// normalizes negated tags like "tank top discarded / shorts", strips conflicting baked-in clothing
/// clauses from VisualAnchors and stale [SELFIE:] tags, and front-loads weighted Diffusion tokens
/// well within SD 1.5 / SDXL CLIP token limits.
/// </summary>
public static class ClothingStateEngine
{
    private static readonly Regex OutfitTagRegex = new(
        @"\[(?:OUTFIT|CLOTHING|ATTIRE):\s*([^\]]+)\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex FullNudeRegex = new(
        @"\b(?:strips?\s+(?:completely\s+|fully\s+|down\s+)?(?:naked|nude|bare)|stripped\s+(?:completely\s+|fully\s+)?(?:naked|nude|bare)|" +
        @"(?:completely|fully|totally|entirely|buck)\s+(?:naked|nude|unclothed|exposed)|" +
        @"(?:takes?|took|pulls?|pulled|slides?|slid|slips?|slipped|sheds?|shed|peels?|peeled|removes?|removed|drops?|dropped)\s+(?:off\s+|out\s+of\s+)?(?:all\s+(?:of\s+)?)?(?:my|her|his|their|the)\s+(?:clothes|clothing|outfit|garments|everything)|" +
        @"(?:takes?|took|strips?|stripped)\s+everything\s+off|" +
        @"undress(?:es|ed|ing)?\s+(?:completely|fully|down\s+to\s+nothing)|" +
        @"(?:wearing|have|has|got)\s+nothing(?:\s+at\s+all)?\s+on|" +
        @"(?:stand(?:s|ing)?|sit(?:s|ting)?|ly(?:ing)?|lay(?:s|ing)?|step(?:s|ping)?)\s+(?:there\s+|here\s+|before\s+you\s+)?(?:completely\s+|fully\s+)?(?:naked|nude|unclothed)|" +
        @"(?:drops?|lets?\s+fall|unwraps?)\s+(?:my|her|his|the)\s+towel\b[^\.\n]{0,40}\b(?:naked|nude|bare|unclothed)|" +
        @"in\s+(?:my|her|his)\s+birthday\s+suit|" +
        @"(?:own|her|my)\s+exposed\s+(?:state|body|skin)|" +
        @"(?:only|nothing\s+but)\s+(?:bare\s+)?skin\s+(?:remained|remains|left|showing)|" +
        @"(?:her|my)\s+(?:naked|nude|unclothed|bare)\s+body|" +
        @"no\s+clothes\s+(?:left|remaining|on)|" +
        @"totally\s+unclothed|\bfully\s+bare\b|\bbare\s+and\s+naked\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UserRequestNudeRegex = new(
        @"\b(?:let'?s\s+get\s+naked|get\s+naked|get\s+nude|strip\s+(?:naked|nude|everything|for\s+me)|take\s+(?:all\s+(?:of\s+)?)?(?:your|ur)\s+clothes\s+off|take\s+everything\s+off|be\s+naked\s+with\s+me|undress\s+(?:completely|fully|for\s+me))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UserRequestToplessRegex = new(
        @"\b(?:take\s+off\s+(?:your|ur)\s+(?:[\w\-]+\s+){0,2}(?:shirt|top|tank\s+top|hoodie|sweater|blouse|bra|bralette)|go\s+topless|lose\s+(?:the|your)\s+(?:shirt|top|bra))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UserRequestBottomlessRegex = new(
        @"\b(?:take\s+off\s+(?:your|ur)\s+(?:[\w\-]+\s+){0,2}(?:pants|jeans|shorts|skirt|panties|underwear)|lose\s+(?:the|your)\s+(?:pants|shorts|skirt|panties))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RefusalRegex = new(
        @"\b(?:not\s+yet|too\s+soon|keep\s+(?:my|her)\s+clothes\s+on|won'?t\s+(?:strip|undress|take)|don'?t\s+want\s+to\s+undress|refus(?:es?|ed|ing)|stay(?:s|ing)?\s+dressed|not\s+taking\s+(?:anything|it|that)\s+off)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TowelRegex = new(
        @"\b(?:wraps?|wrapped|wrapping|tucks?|tucked)\s+(?:a\s+|the\s+|my\s+|her\s+)?(?:[\w\-]+\s+){0,3}towel\s+(?:[\w\-]+\s+)?around|" +
        @"(?:wearing|in)\s+(?:only\s+|just\s+)?(?:a\s+|my\s+|her\s+)?(?:[\w\-]+\s+){0,3}towel\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LingerieUnderwearStateRegex = new(
        @"\b(?:strips?|stripped|undress(?:es|ed)?|down)\s+(?:down\s+)?to\s+(?:only\s+|just\s+)?(?:my|her|his)?\s*((?:(?:black|white|red|pink|purple|lace|silk|sheer|matching)\s+){0,3}(?:bra\s+and\s+panties|lingerie|underwear|panties\s+and\s+(?:a\s+)?bra|bralette\s+and\s+panties))\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ToplessExplicitRegex = new(
        @"\b(?:goes?|went|now|stand(?:s|ing)?|sit(?:s|ting)?|is|am|'m|stays?|staying)\s+(?:completely\s+)?topless\b|" +
        @"\bbare\s+(?:breasts?|chest|upper\s+body)\b|" +
        @"\b(?:nothing|no\s+(?:shirt|top|bra))\s+on\s+(?:my|her|his)\s+(?:chest|top|upper\s+body)\b|" +
        @"\b(?:unclasps?|unhooks?|takes?\s+off|took\s+off|pulls?\s+off|pulled\s+off|slides?\s+off|slid\s+off|slips?\s+off|slipped\s+off|removes?|removed|drops?|dropped|tosses?|tossed)\s+(?:my|her|his|the)\s+(?:[\w\-]+\s+){0,2}(?:bra|bralette|corset)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RemoveTopRegex = new(
        @"\b(?:takes?\s+off|took\s+off|pulls?\s+off|pulled\s+off|pulls?\s+[\w\s\-]{0,20}\s+over\s+(?:my|her|his)\s+head|slides?\s+off|slid\s+off|slips?\s+off|slipped\s+off|slips?\s+out\s+of|slipped\s+out\s+of|strips?\s+off|stripped\s+off|sheds?|shed|removes?|removed|peels?\s+off|peeled\s+off|tosses?\s+aside|drops?|dropped|unbuttons?\s+and\s+(?:drops?|removes?|slips?\s+off))\s+(?:my|her|his|the)\s+(?:[\w\-]+\s+){0,2}(?:shirt|t-shirt|tee|hoodie|sweater|blouse|tank\s+top|crop\s+top|tube\s+top|halter\s+top|top|tunic|dress|gown|nightgown|robe|armor|armour|bodysuit|catsuit|kimono|uniform|bikini\s+top)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RemoveBottomRegex = new(
        @"\b(?:takes?\s+off|took\s+off|pulls?\s+off|pulled\s+off|pulls?\s+down|pulled\s+down|slides?\s+off|slid\s+off|slides?\s+down|slid\s+down|slips?\s+off|slipped\s+off|slips?\s+out\s+of|slipped\s+out\s+of|strips?\s+off|stripped\s+off|kicks?\s+off|kicked\s+off|removes?|removed|peels?\s+off|peeled\s+off|drops?|dropped)\s+(?:my|her|his|the)\s+(?:[\w\-]+\s+){0,2}(?:pants|jeans|trousers|shorts|skirt|miniskirt|leggings|sweatpants|joggers|panties|underwear|thong|briefs|boxers|bikini\s+bottoms?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BottomlessExplicitRegex = new(
        @"\b(?:bottomless|pantless|without\s+(?:any\s+)?(?:pants|shorts|skirt|panties|underwear)|no\s+(?:pants|shorts|panties|underwear)\s+on)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PutOnOutfitRegex = new(
        @"\b(?:chang(?:es?|ed|ing)\s+into|slips?\s+into|slipped\s+into|puts?\s+on|put\s+on|pulls?\s+on|pulled\s+on|throws?\s+on|threw\s+on|dresses?\s+in|dressed\s+in|steps?\s+out\s+(?:wearing|in)|stands?\s+(?:there\s+|here\s+)?in\s+(?:only\s+|just\s+)?(?:my|her|his)\s+|now\s+wearing|(?:i'm|i\s+am|she's|she\s+is)\s+wearing)\s*([^.!?\n\r;""*\[\]]{3,90})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] GarmentKeywords =
    {
        "dress", "gown", "sundress", "nightgown", "shirt", "t-shirt", "tee", "blouse",
        "sweater", "hoodie", "jacket", "coat", "cloak", "cape", "robe", "bathrobe",
        "tunic", "vest", "corset", "bodysuit", "catsuit", "jumpsuit", "romper",
        "kimono", "yukata", "cheongsam", "qipao", "outfit", "uniform", "suit",
        "armor", "armour", "plate", "chainmail", "leathers", "leather", "pants",
        "jeans", "trousers", "shorts", "skirt", "miniskirt", "leggings", "sweatpants",
        "joggers", "tights", "stockings", "thigh-highs", "pajamas", "pyjamas",
        "sleepwear", "loungewear", "bikini", "swimsuit", "monokini", "lingerie",
        "bra", "bralette", "panties", "underwear", "thong", "boxers", "briefs",
        "teddy", "babydoll", "chemise", "negligee", "slip", "towel", "tank top",
        "crop top", "tube top", "halter top", "cardigan", "flannel", "apron",
        "maid", "shrine", "costume", "attire", "garment", "garments", "clothes",
        "clothing", "overalls", "sarong", "sari", "fishnet", "lace", "silk",
        "velvet", "denim", "mesh", "latex", "sheer", "nude", "naked",
        "topless", "bottomless", "pantless", "unclothed"
    };

    private static readonly Regex NonClothingPutOnBlockRegex = new(
        @"^(?:a\s+)?(?:smile|grin|smirk|frown|blush|show|brave\s+face|act|facade|front|music|song|record|kettle|coffee|tea|water|movie|film|lights?|bed|room|shadows?|hallway|kitchen|bath|shower|pool|seat|chair|couch|sofa)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ClauseEndTrimRegex = new(
        @"\s*(?:,\s*(?:then|and\s+(?:smiles?|smirks?|grins?|laughs?|giggles?|walks?|steps?|looks?|turns?|sits?|poses?|snaps?|takes?|shows?|winks?|blushes?|leans?|moves?|heads?)|looking|smiling|grinning|smirking|posing|standing|sitting|leaning|turning|feeling|ready|before|as\s+(?:i|she|he|we))\b|\s+(?:before|as\s+(?:i|she|he)|and\s+(?:smiles?|smirks?|grins?|walks?|steps?|looks?|turns?|sits?|poses?|snaps?|takes?\s+a|shows?|winks?|blushes?|leans?)|to\s+show|for\s+you)\b).*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VisualAnchorGarmentRegex = new(
        @"\b(?:wearing|dressed\s+in|outfit|outfits|costume|uniform|attire|clothes|clothing|garment|dress|gown|sundress|nightgown|shirt|t-shirt|tee|blouse|sweater|hoodie|jacket|coat|cloak|cape|robe|bathrobe|tunic|vest|corset|bodysuit|catsuit|jumpsuit|romper|kimono|yukata|cheongsam|qipao|suit|armor|armour|chainmail|pants|jeans|trousers|shorts|skirt|miniskirt|leggings|sweatpants|joggers|tights|stockings|thigh-highs|pajamas|pyjamas|sleepwear|loungewear|bikini|swimsuit|monokini|lingerie|bra|bralette|panties|underwear|thong|boxers|briefs|teddy|babydoll|chemise|negligee|towel|tank\s+top|crop\s+top|tube\s+top|halter\s+top|cardigan|flannel|apron|maid\s+outfit|shrine\s+maiden|leather\s+outfit|school\s+uniform|futuristic\s+bodysuit|gothic\s+victorian)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NegatedItemClauseRegex = new(
        @"\b(?:discarded|removed|off|shed|gone|missing|absent|without|no\s+|stripped|tossed|on\s+the\s+floor|dropped)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TopItemWordRegex = new(
        @"\b(?:tank\s+top|crop\s+top|tube\s+top|halter\s+top|t-shirt|shirt|tee|hoodie|sweater|blouse|bra|bralette|top|corset|jacket|vest|tunic)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BottomItemWordRegex = new(
        @"\b(?:shorts|pants|jeans|trousers|skirt|miniskirt|leggings|sweatpants|panties|underwear|thong|briefs|bottoms?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Strips any optional [OUTFIT: ...] / [CLOTHING: ...] tag from visible text and returns its value.
    /// </summary>
    public static (string CleanedReply, string? ExplicitOutfit) ExtractExplicitOutfitTag(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply)) return (reply ?? "", null);
        var matches = OutfitTagRegex.Matches(reply);
        if (matches.Count == 0) return (reply, null);

        var last = matches[^1].Groups[1].Value.Trim();
        var cleaned = OutfitTagRegex.Replace(reply, "").Trim();
        if (string.IsNullOrWhiteSpace(last) || last == "-" ||
            last.Equals("unchanged", StringComparison.OrdinalIgnoreCase) ||
            last.Equals("same", StringComparison.OrdinalIgnoreCase))
        {
            return (cleaned, null);
        }

        return (cleaned, last.Length > 140 ? last[..140] : last);
    }

    /// <summary>
    /// Normalizes a raw [SCENE: ... | outfit | ...] or [OUTFIT: ...] value into clean Diffusion-safe attire
    /// so negated English phrases like "tank top discarded / shorts (partial)" NEVER leak "tank top" into
    /// Stable Diffusion's positive prompt!
    /// </summary>
    public static string? NormalizeSceneOutfitTag(string? rawOutfit, string? currentOutfit = null)
    {
        if (string.IsNullOrWhiteSpace(rawOutfit)) return null;
        var raw = rawOutfit.Trim();

        // Check for pure nude/nothing states first (before stripping parentheticals)
        if (Regex.IsMatch(raw, @"^(?:none|nothing|nude|naked|unclothed|completely\s+nude|fully\s+nude|completely\s+naked|fully\s+naked|bare|bare\s+skin|exposed|all\s+clothes\s+(?:off|removed|discarded)|no\s+clothes)$", RegexOptions.IgnoreCase))
            return "completely nude, bare skin, unclothed";

        // Detect "about to shed / taking off" parenthetical cues that indicate stripping or partial undress
        var stripped = Regex.Replace(raw, @"\([^)]*\)", " ").Trim();
        stripped = Regex.Replace(stripped, @"\s+", " ").Trim(' ', ',', '/', '|', '-');
        if (string.IsNullOrWhiteSpace(stripped)) return null;

        if (IsNudeState(stripped))
            return "completely nude, bare skin, unclothed";

        // Split on '/', ',', ';' to inspect each clause for negated/discarded garments
        var clauses = stripped.Split(new[] { '/', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.Trim())
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .ToList();

        bool topDiscarded = false;
        bool bottomDiscarded = false;
        bool allDiscarded = false;
        var keptClauses = new List<string>();

        foreach (var c in clauses)
        {
            if (NegatedItemClauseRegex.IsMatch(c))
            {
                bool mentionsTop = TopItemWordRegex.IsMatch(c);
                bool mentionsBottom = BottomItemWordRegex.IsMatch(c);
                if (Regex.IsMatch(c, @"\b(?:clothes|clothing|outfit|everything|all|dress|gown|bodysuit)\b", RegexOptions.IgnoreCase))
                    allDiscarded = true;
                if (mentionsTop) topDiscarded = true;
                if (mentionsBottom) bottomDiscarded = true;
                // NEVER keep a clause containing "discarded / removed / off / no shirt" in the positive prompt!
                continue;
            }
            keptClauses.Add(c);
        }

        if (allDiscarded || (topDiscarded && bottomDiscarded && keptClauses.Count == 0))
            return "completely nude, bare skin, unclothed";

        if (topDiscarded)
        {
            var bottomPart = keptClauses.Count > 0 ? string.Join(", ", keptClauses) : "";
            if (string.IsNullOrWhiteSpace(bottomPart) && IsBottomlessState(currentOutfit))
                return "completely nude, bare skin, unclothed";
            return string.IsNullOrWhiteSpace(bottomPart)
                ? "topless, bare breasts"
                : $"topless, bare breasts, wearing {bottomPart}";
        }

        if (bottomDiscarded)
        {
            var topPart = keptClauses.Count > 0 ? string.Join(", ", keptClauses) : "";
            if (string.IsNullOrWhiteSpace(topPart) && IsToplessState(currentOutfit))
                return "completely nude, bare skin, unclothed";
            return string.IsNullOrWhiteSpace(topPart)
                ? "bottomless, pantless, bare legs"
                : $"wearing only {topPart}, pantless, bare legs";
        }

        var joined = string.Join(", ", keptClauses).Trim();
        return string.IsNullOrWhiteSpace(joined) ? null : (joined.Length > 140 ? joined[..140] : joined);
    }

    /// <summary>
    /// Detects whether the companion changed their clothing state in natural prose during this turn
    /// (putting on a new outfit, wrapping in a towel, stripping down to lingerie, going topless/bottomless,
    /// literary undress like "only skin remained, mirroring her own exposed state", or complying with an
    /// explicit user undress cue). Returns the updated attire string, or null if unchanged.
    /// </summary>
    public static string? DetectClothingChangeFromProse(
        string assistantReply,
        string? currentOutfit = null,
        string? userMessage = null)
    {
        if (string.IsNullOrWhiteSpace(assistantReply)) return null;

        var events = new List<(int Index, string Kind, string Value)>();

        foreach (Match m in FullNudeRegex.Matches(assistantReply))
            events.Add((m.Index, "nude", "completely nude, bare skin, unclothed"));

        foreach (Match m in TowelRegex.Matches(assistantReply))
            events.Add((m.Index, "towel", "wrapped in a soft bath towel, damp hair"));

        foreach (Match m in LingerieUnderwearStateRegex.Matches(assistantReply))
        {
            var phrase = CleanCapturedGarment(m.Groups[1].Value);
            events.Add((m.Index, "lingerie", string.IsNullOrWhiteSpace(phrase) ? "wearing matching lace bra and panties, lingerie" : phrase));
        }

        foreach (Match m in ToplessExplicitRegex.Matches(assistantReply))
            events.Add((m.Index, "topless", "topless"));

        foreach (Match m in RemoveTopRegex.Matches(assistantReply))
        {
            var removed = m.Value.ToLowerInvariant();
            bool isOnePiece = removed.Contains("dress") || removed.Contains("gown") || removed.Contains("nightgown") ||
                              removed.Contains("bodysuit") || removed.Contains("catsuit") || removed.Contains("robe") ||
                              removed.Contains("kimono") || removed.Contains("armor") || removed.Contains("armour");
            events.Add((m.Index, isOnePiece ? "remove_onepiece" : "remove_top", removed));
        }

        foreach (Match m in RemoveBottomRegex.Matches(assistantReply))
        {
            var removed = m.Value.ToLowerInvariant();
            bool removedUnderwear = removed.Contains("panties") || removed.Contains("underwear") ||
                                    removed.Contains("thong") || removed.Contains("briefs") || removed.Contains("boxers");
            events.Add((m.Index, removedUnderwear ? "remove_underwear" : "remove_bottom", removed));
        }

        foreach (Match m in BottomlessExplicitRegex.Matches(assistantReply))
            events.Add((m.Index, "bottomless", "bottomless"));

        foreach (Match m in PutOnOutfitRegex.Matches(assistantReply))
        {
            var candidate = CleanCapturedGarment(m.Groups[1].Value);
            if (!string.IsNullOrWhiteSpace(candidate) && LooksLikeClothingPhrase(candidate))
                events.Add((m.Index, "put_on", candidate));
        }

        // If user explicitly initiated mutual/companion undressing AND companion did not refuse, apply it cleanly
        if (events.Count == 0 && !string.IsNullOrWhiteSpace(userMessage) && !RefusalRegex.IsMatch(assistantReply))
        {
            if (UserRequestNudeRegex.IsMatch(userMessage))
                events.Add((0, "nude", "completely nude, bare skin, unclothed"));
            else if (UserRequestToplessRegex.IsMatch(userMessage))
                events.Add((0, "topless", "topless"));
            else if (UserRequestBottomlessRegex.IsMatch(userMessage))
                events.Add((0, "bottomless", "bottomless"));
        }

        if (events.Count == 0) return null;

        events.Sort((a, b) => a.Index.CompareTo(b.Index));

        var state = (currentOutfit ?? "").Trim();
        bool changed = false;

        foreach (var ev in events)
        {
            switch (ev.Kind)
            {
                case "nude":
                    state = "completely nude, bare skin, unclothed";
                    changed = true;
                    break;

                case "towel":
                    state = ev.Value;
                    changed = true;
                    break;

                case "lingerie":
                    state = ev.Value.Contains("wearing", StringComparison.OrdinalIgnoreCase)
                        ? ev.Value
                        : $"wearing {ev.Value}";
                    changed = true;
                    break;

                case "put_on":
                    state = ev.Value;
                    changed = true;
                    break;

                case "topless":
                    if (IsBottomlessState(state) || IsNudeState(state))
                        state = "completely nude, bare skin, unclothed";
                    else
                        state = MergeToplessWithExistingBottom(state);
                    changed = true;
                    break;

                case "remove_onepiece":
                    if (IsNudeState(state) || IsToplessState(state))
                        state = "completely nude, bare skin, unclothed";
                    else
                        state = "wearing matching lace bra and panties, lingerie";
                    changed = true;
                    break;

                case "remove_top":
                    if (IsBottomlessState(state) || IsNudeState(state))
                        state = "completely nude, bare skin, unclothed";
                    else
                        state = MergeToplessWithExistingBottom(state);
                    changed = true;
                    break;

                case "remove_underwear":
                    if (IsToplessState(state) || IsNudeState(state))
                        state = "completely nude, bare skin, unclothed";
                    else
                        state = MergeBottomlessWithExistingTop(state, noPanties: true);
                    changed = true;
                    break;

                case "remove_bottom":
                case "bottomless":
                    if (IsToplessState(state) || IsNudeState(state))
                        state = "completely nude, bare skin, unclothed";
                    else
                        state = MergeBottomlessWithExistingTop(state, noPanties: ev.Kind == "bottomless");
                    changed = true;
                    break;
            }
        }

        if (!changed || string.IsNullOrWhiteSpace(state)) return null;
        return state.Length > 150 ? state[..150].Trim() : state.Trim();
    }

    /// <summary>
    /// Removes conflicting garment/outfit tokens baked into a character card's VisualAnchor
    /// while preserving 100% of identity, species, hair, eyes, skin, wings/horns/ears, and expression traits.
    /// </summary>
    public static string StripClothingFromVisualAnchor(string visualAnchor, string? activeOutfitOrScene)
    {
        if (string.IsNullOrWhiteSpace(visualAnchor)) return "";
        if (string.IsNullOrWhiteSpace(activeOutfitOrScene)) return visualAnchor.Trim();

        var segments = visualAnchor.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(segments.Length);

        foreach (var raw in segments)
        {
            var seg = raw.Trim();
            if (string.IsNullOrWhiteSpace(seg)) continue;

            if (VisualAnchorGarmentRegex.IsMatch(seg))
                continue;

            kept.Add(seg);
        }

        return kept.Count > 0 ? string.Join(", ", kept) : visualAnchor.Trim();
    }

    /// <summary>
    /// Cleans a [SELFIE: ...] or extracted *action* scene string:
    /// - strips raw '|' pipe fragments (if the LLM merged a [SCENE:] tag into [SELFIE:])
    /// - strips parenthetical commentary like "(oil smudge still visible)"
    /// - removes stale/conflicting clothing clauses when the live attire state overrides them!
    /// </summary>
    public static string SanitizeSceneText(string scene, string? activeOutfit)
    {
        if (string.IsNullOrWhiteSpace(scene)) return "";

        // If the LLM leaked pipe-separated [SCENE: loc | outfit | act] inside [SELFIE:], strip clothing pipe parts
        var rawParts = scene.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var cleanClauses = new List<string>();
        bool overrideClothing = !string.IsNullOrWhiteSpace(activeOutfit);

        foreach (var part in rawParts)
        {
            var noParens = Regex.Replace(part, @"\([^)]*\)", " ");
            foreach (var sub in noParens.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                var seg = Regex.Replace(sub, @"\s+", " ").Trim();
                if (string.IsNullOrWhiteSpace(seg)) continue;

                // Always drop negated garment text ("tank top discarded", "shirt off") from positive scene
                if (NegatedItemClauseRegex.IsMatch(seg) && (TopItemWordRegex.IsMatch(seg) || BottomItemWordRegex.IsMatch(seg)))
                    continue;

                // If live outfit state is set (especially nude/topless/bottomless or new outfit), drop conflicting clothing clauses from stale [SELFIE:]
                if (overrideClothing && VisualAnchorGarmentRegex.IsMatch(seg))
                    continue;

                cleanClauses.Add(seg);
            }
        }

        var result = string.Join(", ", cleanClauses).Trim();
        if (result.Length > 110) result = result[..110].TrimEnd(' ', ',');
        return result;
    }

    /// <summary>
    /// Formats an outfit or undressed state for high-priority front-loaded CLIP attention in haven-diff-server
    /// (supports haven-diffusion's norm-preserving (token:weight) syntax!).
    /// </summary>
    public static string FormatDiffusionFrontAttire(string? outfit)
    {
        if (string.IsNullOrWhiteSpace(outfit)) return "";
        var normalized = NormalizeSceneOutfitTag(outfit) ?? outfit.Trim();
        var clean = normalized.Trim().Trim(',', '.');
        if (string.IsNullOrWhiteSpace(clean)) return "";

        if (IsNudeState(clean))
            return "(completely nude:1.45), (naked:1.35), (bare breasts:1.3), unclothed, bare skin, medium shot";

        if (IsToplessState(clean))
        {
            var bottomMatch = Regex.Match(clean, @"wearing\s+(.+)$", RegexOptions.IgnoreCase);
            var bottom = bottomMatch.Success ? $", wearing {bottomMatch.Groups[1].Value.Trim()}" : "";
            return $"(topless:1.4), (bare breasts:1.35), bare upper body{bottom}, medium shot";
        }

        if (IsBottomlessState(clean))
            return $"({clean}:1.3), bare legs, full body shot";

        if (clean.StartsWith("wrapped in ", StringComparison.OrdinalIgnoreCase))
            return $"({clean}:1.25), medium shot";

        if (clean.StartsWith("wearing ", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("dressed in ", StringComparison.OrdinalIgnoreCase))
            return $"({clean}:1.25)";

        return $"(wearing {clean}:1.25)";
    }

    /// <summary>
    /// Clean human/prompt formatting without weights (used for captions & simple formatting).
    /// </summary>
    public static string FormatAttireForDiffusion(string? outfit)
    {
        if (string.IsNullOrWhiteSpace(outfit)) return "";
        var clean = (NormalizeSceneOutfitTag(outfit) ?? outfit).Trim().Trim(',', '.');
        if (string.IsNullOrWhiteSpace(clean)) return "";

        if (IsNudeState(clean) ||
            IsToplessState(clean) ||
            IsBottomlessState(clean) ||
            clean.StartsWith("wearing ", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("dressed in ", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("wrapped in ", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("naked", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("nude", StringComparison.OrdinalIgnoreCase))
        {
            return clean;
        }

        return $"wearing {clean}";
    }

    /// <summary>
    /// Generates strongly weighted negative prompt tokens when a companion is nude, topless, or bottomless
    /// so SD 1.5 / DreamShaper8 LCM does not paint shirts/tank tops/shorts/underwear back onto the character.
    /// </summary>
    public static string BuildClothingNegativePrompt(string? outfitOrScene)
    {
        if (string.IsNullOrWhiteSpace(outfitOrScene)) return "";

        if (IsNudeState(outfitOrScene))
        {
            return "(clothes:1.45), (clothed:1.4), (dressed:1.4), (shirt:1.35), (tank top:1.4), (top:1.3), (shorts:1.35), (pants:1.35), (underwear:1.4), (bra:1.4), (panties:1.4), (lingerie:1.3), hoodie, dress, skirt, bikini, swimsuit, armor, robe, corset, bodysuit";
        }

        var negParts = new List<string>();
        if (IsToplessState(outfitOrScene))
        {
            negParts.Add("(shirt:1.4), (tank top:1.45), (top:1.35), (bra:1.45), (bralette:1.4), t-shirt, tee, hoodie, sweater, blouse, jacket, dress, corset, bodysuit, bikini top");
        }
        if (IsBottomlessState(outfitOrScene))
        {
            negParts.Add("(pants:1.4), (jeans:1.4), (shorts:1.4), (skirt:1.4), trousers, miniskirt, leggings, sweatpants");
            if (outfitOrScene.Contains("no panties", StringComparison.OrdinalIgnoreCase) ||
                outfitOrScene.Contains("no underwear", StringComparison.OrdinalIgnoreCase) ||
                outfitOrScene.Contains("bare below", StringComparison.OrdinalIgnoreCase))
            {
                negParts.Add("(panties:1.4), (underwear:1.4), thong");
            }
        }

        return string.Join(", ", negParts);
    }

    public static bool IsRevealingOrUndressedState(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return IsNudeState(text) || IsToplessState(text) || IsBottomlessState(text) ||
               Regex.IsMatch(text, @"\b(?:lingerie|bikini|bra\s+and\s+panties|underwear|towel|sheer|nightgown)\b", RegexOptions.IgnoreCase);
    }

    public static bool IsNudeState(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return Regex.IsMatch(text, @"\b(?:completely\s+nude|fully\s+nude|nude|naked|unclothed|wearing\s+nothing|nothing\s+on)\b", RegexOptions.IgnoreCase)
               && !Regex.IsMatch(text, @"\b(?:nude\s+(?:lipstick|makeup|nails|heels|color|colored|tone|shade|lace|mesh))\b", RegexOptions.IgnoreCase);
    }

    public static bool IsToplessState(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return Regex.IsMatch(text, @"\b(?:topless|bare\s+breasts?|bare\s+chest|no\s+shirt|no\s+top|no\s+bra)\b", RegexOptions.IgnoreCase);
    }

    public static bool IsBottomlessState(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return Regex.IsMatch(text, @"\b(?:bottomless|pantless|no\s+pants|no\s+shorts|no\s+panties|no\s+underwear|bare\s+below)\b", RegexOptions.IgnoreCase);
    }

    private static string MergeToplessWithExistingBottom(string currentState)
    {
        var bottomMatch = Regex.Match(
            currentState,
            @"\b(?:(?:black|white|red|blue|dark|denim|lace|silk|short|pleated|mini|plaid|leather|comfy|soft)\s+){0,2}(?:jeans|pants|shorts|skirt|miniskirt|leggings|sweatpants|panties|thong|underwear|bikini\s+bottoms?)\b",
            RegexOptions.IgnoreCase);
        if (bottomMatch.Success)
            return $"topless, bare breasts, wearing {bottomMatch.Value.Trim()}";
        return "topless, bare breasts, wearing panties";
    }

    private static string MergeBottomlessWithExistingTop(string currentState, bool noPanties)
    {
        var topMatch = Regex.Match(
            currentState,
            @"\b(?:(?:oversized|cropped|black|white|red|gray|grey|soft|sheer|lace|silk|band|vintage|dark|cozy)\s+){0,2}(?:hoodie|sweater|t-shirt|tee|shirt|blouse|tank\s+top|crop\s+top|bra|bralette|corset|tunic)\b",
            RegexOptions.IgnoreCase);
        var suffix = noPanties ? "pantless, bottomless, bare below, no panties" : "pantless, bare legs, wearing panties";
        if (topMatch.Success)
            return $"wearing only {topMatch.Value.Trim()}, {suffix}";
        return suffix;
    }

    private static string CleanCapturedGarment(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = ClauseEndTrimRegex.Replace(raw, "").Trim();
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', ',', '.', ';', ':', '"', '\'', '*');
        s = Regex.Replace(s, @"^(?:just|only)\s+", "", RegexOptions.IgnoreCase).Trim();
        if (s.Length > 100) s = s[..100].Trim();
        return s;
    }

    private static bool LooksLikeClothingPhrase(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length < 3) return false;
        if (NonClothingPutOnBlockRegex.IsMatch(candidate)) return false;

        foreach (var kw in GarmentKeywords)
        {
            if (Regex.IsMatch(candidate, $@"\b{Regex.Escape(kw)}\b", RegexOptions.IgnoreCase))
                return true;
        }
        return false;
    }
}
