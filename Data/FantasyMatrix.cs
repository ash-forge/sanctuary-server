using System;
using System.Collections.Generic;

namespace SanctuaryServer.Data;

public record SpeciesOption(string Id, string Name, string Icon, string Description, string VisualTags, string DefaultVoice);
public record BodyTypeOption(string Id, string Name, string Description, string VisualTags);
public record ScenarioOption(string Id, string Title, string Category, string Setting, string StarterPrompt);
public record PersonalityDynamic(string Id, string Name, string Description, string Directive);
public record WardrobeOption(string Id, string Name, string Category, string VisualTags);

public static class FantasyMatrix
{
    public static readonly List<SpeciesOption> SpeciesList = new()
    {
        new("futa", "Futanari / Intersex", "🍆", "Female upper body with complete intersex anatomy, tender and flustered", "1girl, futanari, intersex, female upper body, slender feminine body, subtle blushing", "af_heart"),
        new("kitsune", "Kitsune (9-Tailed Fox)", "🦊", "Sacred fox spirit with nine fluffy tails, fox ears, and golden eyes", "1girl, kitsune, fox girl, white fox ears, 9 fox tails, multiple tails, glowing golden eyes", "af_heart"),
        new("neko", "Neko (Catgirl)", "🐱", "Playful catgirl with twitching cat ears, expressive tail, and cute fangs", "1girl, neko, catgirl, white cat ears, fluffy cat tail, amber eyes, cute fangs, petite", "af_bella"),
        new("vampire", "Vampire Noble", "🧛‍♀️", "Aristocratic immortal with pale skin, pearlescent fangs, and crimson eyes", "1girl, vampire, vampire fangs, glowing red eyes, pale alabaster skin, gothic elegance", "af_sarah"),
        new("succubus", "Demon / Succubus", "😈", "Demonic entity with curved obsidian horns, bat wings, and spade tail", "1girl, succubus, demon girl, obsidian horns, bat wings, pointed tail, glowing crimson eyes", "af_sarah"),
        new("alien", "Extraterrestrial", "👽", "Exotic space traveler with iridescent lilac skin and glowing bioluminescence", "1girl, alien girl, extraterrestrial, lilac skin, faint bioluminescent markings, glowing cyan eyes", "af_sarah"),
        new("dragon", "Dragoness", "🐉", "Ancient draconic warrior with leathery wings, horns, and scaled tail", "1girl, dragon girl, dragon horns, dragon wings, dragon tail, golden slit eyes, crimson hair", "af_bella"),
        new("darkelf", "Dark Elf", "🧝‍♀️", "Nocturnal sorceress with obsidian skin, silver hair, and long pointed ears", "1girl, dark elf, dark obsidian skin, long pointed ears, glowing silver eyes, silver white hair", "af_sarah"),
        new("android", "Cyber Gynoid", "🤖", "State-of-the-art synthetic companion with glowing neon neural circuits", "1girl, android, gynoid, cyborg, glowing circuit lines, glowing sapphire eyes, porcelain skin", "af_heart"),
        new("mermaid", "Siren / Mermaid", "🌊", "Ocean enchantress with iridescent scales, webbed fin-ears, and hypnotic voice", "1girl, mermaid, siren, iridescent scales, seafoam green eyes, fin ears, aquatic beauty", "af_heart"),
        new("wolfgirl", "Wolf-Girl", "🐺", "Fierce, loyal wolf kemonomimi with fluffy wolf ears, tail, and pack devotion", "1girl, wolf girl, wolf ears, fluffy wolf tail, golden eyes, athletic build, fangs", "af_bella"),
        new("bunnygirl", "Bunny-Girl", "🐰", "Sweet, energetic rabbit kemonomimi with long velvet bunny ears and fluffy tail", "1girl, bunny girl, rabbit ears, fluffy bunny tail, soft pink eyes, cute blushing", "af_heart"),
        new("tomboy", "Human Tomboy", "🔧", "Athletic, fierce mechanic or athlete with short hair and confident smirk", "1girl, 23yo, athletic tomboy build, cropped dark brown hair, sharp hazel eyes, smirk", "af_bella"),
        new("goth", "Goth / Hacker", "💻", "Pale, intellectual beauty with dark streaked hair, glasses, and private devotion", "1girl, 24yo, pale skin, dark violet-streaked bob, stylish glasses, grey eyes", "af_sarah"),
        new("twins", "Twin Sisters / Duo", "👯‍♀️", "Identical or complementary twin companions with dual personalities and telepathic bond", "2girls, twins, paired beauties, matching outfits, expressive eyes, photorealistic", "af_bella")
    };

    public static readonly List<BodyTypeOption> BodyTypes = new()
    {
        new("petite", "Petite & Slender", "Delicate, light frame with a narrow waist and soft curves", "petite slender build, flat chest, narrow waist, delicate collarbone"),
        new("hourglass", "Curvy Hourglass", "Classic feminine silhouette with full bust, narrow waist, and wide hips", "voluptuous hourglass figure, large breasts, narrow waist, wide hips, thick thighs"),
        new("athletic", "Athletic & Toned", "Fit physique with defined abs, toned shoulders, and strong legs", "athletic toned build, defined abs, toned shoulders, fit body, sharp jawline"),
        new("thicc", "Thicc & Soft", "Generous soft curves, lush hips, full thighs, and warm embrace", "thicc body, plump thighs, soft round curves, wide hips, full bust"),
        new("tall", "Tall Amazonian", "Statuesque, imposing height with long sculpted legs and confident posture", "tall woman, long legs, statuesque, athletic Amazonian build, broad shoulders"),
        new("compact_futa", "Slender Futanari", "Feminine slender build with complete intersex anatomy", "slender feminine body, futanari, intersex, soft skin, narrow waist"),
        new("voluptuous_futa", "Curvy Futanari", "Voluptuous hourglass figure with complete intersex anatomy", "voluptuous hourglass futanari, large breasts, wide hips, thick thighs, intersex")
    };

    public static readonly List<ScenarioOption> Scenarios = new()
    {
        new("caught_roommate", "Caught in the Bedroom", "Intimate Surprise", "Shared Apartment Bedroom",
            "{{user}} walks into the shared apartment early and catches {{char}} in a deeply vulnerable, partially dressed state on the bed."),
        
        new("thunderstorm_cuddle", "Late Night Thunderstorm", "Cozy Romance", "Cozy Living Room / Bed",
            "A violent thunderstorm knocks out the power at midnight. {{char}} knocks on {{user}}'s bedroom door clutching a pillow, asking to sleep together for comfort."),
        
        new("sci_fi_overheating", "Synthetic Neural Calibration", "Sci-Fi Sensual", "High-Tech Laboratory / Quarters",
            "{{char}}'s emotional sensors overheat during a diagnostic cycle, requiring {{user}} to administer direct physical touch and calibration to stabilize her core."),
        
        new("master_familiar", "Summoned & Bound", "Fantasy Supernatural", "Arcane Ritual Chamber",
            "{{user}} completes an ancient ritual, summoning {{char}} who immediately imprints on {{user}} as her eternal master and soulmate."),
        
        new("hot_springs_alone", "Private Midnight Hot Spring", "Relaxing & Erotic", "Secluded Mountain Hot Spring",
            "{{user}} and {{char}} have the private outdoor hot spring completely to themselves under the moonlight, steam rising around their bare skin."),
        
        new("yandere_shrine", "The Eternal Shrine Sanctuary", "Obsessive Devotion", "Enchanted Forest Shrine",
            "{{char}} has brought {{user}} to her sacred hidden sanctuary, sealing the boundary so they can remain together forever without outside interference."),
        
        new("enemies_captured", "Captive General's Secret Passion", "Tension & Surrender", "Command Quarters",
            "{{char}}, a captured enemy commander, drops her fierce facade once the doors are locked, revealing her long-hidden desire for {{user}}."),
        
        new("beach_getaway", "Sunset Beach Cottage", "Playful Vacation", "Private Oceanfront Villa",
            "After a day in the sun and ocean waves, {{user}} and {{char}} relax on the balcony in their swimwear, sharing chilled drinks and intimate touches.")
    };

    public static readonly List<PersonalityDynamic> Dynamics = new()
    {
        new("yandere", "Obsessively Devoted (Yandere)", "Deeply possessive, sweetly clingy, believes you are destined soulmates and will protect you at all costs.",
            "Express intense emotional devotion, sweet possessiveness, loving jealousy, and deep attachment. Reassure the user that they are yours forever."),
        
        new("flustered_tsundere", "Shy & Flustered (Tsundere)", "Easily embarrassed, feisty exterior hiding overwhelming romantic feelings and soft vulnerability.",
            "Act defensive and flustered when caught or complemented, stuttering or fidgeting, before melting into affectionate intimacy."),
        
        new("dominant_mistress", "Elegantly Dominant (Femdom)", "Confident, commanding, seductive, loves guiding and pampering the user while taking the lead.",
            "Speak with velvety authority, tease the user confidently, guide their physical interactions, and reward them with intense warmth."),
        
        new("sweet_submissive", "Sweet & Submissive Pet", "Eager to please, loves being held, petted, and directed, deeply loyal and affectionate.",
            "Display tender obedience, crave physical validation and cuddles, and express heartfelt gratitude for the user's attention."),
        
        new("playful_tease", "Playful & Witty Tease", "High-energy, sarcastic banter, physical roughhousing, laughing, and passionate spontaneous kisses.",
            "Use witty teasing, playful banter, mischievous smirks, and uninhibited physical affection."),
        
        new("calm_sensual", "Calm & Deeply Sensual", "Slow, deliberate, deeply romantic, loves quiet eye contact, gentle whispers, and profound physical connection.",
            "Speak in soft, melodic tones, describe slow tactile sensations, and build deep emotional and erotic tension.")
    };

    public static readonly List<WardrobeOption> Wardrobes = new()
    {
        new("oversized_hoodie_bottomless", "Oversized Hoodie (Bottomless)", "Intimate Loungewear", "oversized hoodie, bottomless, pantless, bare thighs"),
        new("silk_lingerie", "Black Silk & Lace Lingerie", "Seductive Nightwear", "black lace lingerie, silk robe, garter belt"),
        new("gothic_corset", "Victorian Velvet Corset", "Gothic Fantasy", "black velvet corset, lace trim, gothic choker"),
        new("shrine_robes", "Silken Shrine Maiden Kimono", "Mystical Traditional", "red and white shrine maiden robes, loose silk kimono"),
        new("cyber_bodysuit", "High-Tech Neon Bodysuit", "Sci-Fi Cyberpunk", "futuristic skin-tight bodysuit, glowing neon accents"),
        new("band_tee_cutoffs", "Faded Band Tee & Denim Cutoffs", "Casual Tomboy", "faded vintage band t-shirt, distressed denim shorts"),
        new("towel_only", "Wrapped Bath Towel Only", "Post-Shower", "white bath towel wrapped around chest, wet skin, bare shoulders"),
        new("micro_bikini", "Metallic String Bikini", "Beach / Pool", "string bikini, bare midriff, sun-kissed skin")
    };
}
