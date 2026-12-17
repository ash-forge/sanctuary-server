using System;

namespace SanctuaryServer.Models;

public class UserProfile
{
    public string Id { get; set; } = "default_user";
    public string UserName { get; set; } = "Daniel";
    public string UserNickname { get; set; } = "babe";
    public string Gender { get; set; } = "";
    public string Pronouns { get; set; } = "";
    public string Birthday { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string City { get; set; } = "";
    public string Hobbies { get; set; } = "Gaming, Tech, AI, Music";
    public string FavoriteFoods { get; set; } = "Pizza, Coffee, Steak";
    public string LoveLanguage { get; set; } = "Words of Affirmation & Quality Time";
    public string ComfortStyle { get; set; } = "Playful banter, gentle listening, warm reassurance";
    public string StressTriggers { get; set; } = "Long work hours, lack of sleep";
    public string CustomNotes { get; set; } = "Night owl, loves tech projects, values privacy & loyalty";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Returns explicitly configured pronouns, or infers standard pronouns from Gender when unambiguous.
    /// </summary>
    public string ResolveEffectivePronouns()
    {
        if (!string.IsNullOrWhiteSpace(Pronouns))
            return Pronouns.Trim();

        var g = (Gender ?? "").Trim().ToLowerInvariant();
        return g switch
        {
            "male" or "man" or "cisgender man" or "transgender man" or "trans man" => "he/him",
            "female" or "woman" or "cisgender woman" or "transgender woman" or "trans woman" => "she/her",
            "non-binary" or "nonbinary" or "enby" or "genderfluid" or "agender" => "they/them",
            _ => ""
        };
    }

    /// <summary>
    /// Resolves (Subject, Object, Possessive, UsesPluralVerb) for template strings like diary reflections.
    /// </summary>
    public (string Subject, string Object, string Possessive, bool PluralVerb) ResolveGrammaticalPronouns()
    {
        var p = ResolveEffectivePronouns().ToLowerInvariant();
        if (p.StartsWith("he/") || p == "he")
            return ("he", "him", "his", false);
        if (p.StartsWith("she/") || p == "she")
            return ("she", "her", "her", false);
        if (p.StartsWith("they/") || p == "they")
            return ("they", "them", "their", true);

        var parts = p.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 3)
            return (parts[0], parts[1], parts[2], false);

        return ("they", "them", "their", true);
    }
}
