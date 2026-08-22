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
        new("ethereal_bishie", "Pseudo-Futa / Ethereal Bishie", "✨", "Androgynous celestial being with glowing luminous eyes, delicate features, lithe waist, and gentle knowing smile", "1person, androgynous, bishounen, delicate features, soft glowing blue eyes, gentle smile, lithe build, slender waist, flowing lilac hair, side braid, anime poster art, aesthetic illustration", "af_heart"),
        new("futa", "Futanari / Intersex", "🍆", "Female upper body with complete intersex anatomy, tender and flustered", "1girl, futanari, intersex, female upper body, slender feminine body, subtle blushing", "af_heart"),
        new("kitsune", "Kitsune (9-Tailed Fox)", "🦊", "Sacred fox spirit with nine fluffy tails, fox ears, and golden eyes", "1girl, kitsune, fox girl, white fox ears, 9 fox tails, multiple tails, glowing golden eyes", "af_heart"),
        new("neko", "Neko (Catgirl)", "🐱", "Playful catgirl with twitching cat ears, expressive tail, and cute fangs", "1girl, neko, catgirl, white cat ears, fluffy cat tail, amber eyes, cute fangs, petite", "af_bella"),
        new("seraphim", "Seraph / Fallen Angel", "🪽", "Divine celestial with feathered golden or obsidian wings, glowing halo, and radiant beauty", "1girl, angel, seraphim, feathered wings, glowing golden halo, divine robes, glowing eyes, ethereal radiance", "af_heart"),
        new("vampire", "Vampire Noble", "🧛‍♀️", "Aristocratic immortal with pale skin, pearlescent fangs, and crimson eyes", "1girl, vampire, vampire fangs, glowing red eyes, pale alabaster skin, gothic elegance", "af_sarah"),
        new("succubus", "Demon / Succubus", "😈", "Demonic entity with curved obsidian horns, bat wings, and spade tail", "1girl, succubus, demon girl, obsidian horns, bat wings, pointed tail, glowing crimson eyes", "af_sarah"),
        new("dryad_elf", "Forest Dryad / High Elf", "🌿", "Ancient nature spirit with emerald eyes, floral vine accents, pointed ears, and woodland grace", "1girl, dryad, wood elf, floral vine accents, emerald green eyes, long pointed ears, translucent silk dress", "af_bella"),
        new("alien", "Extraterrestrial", "👽", "Exotic space traveler with iridescent lilac skin and glowing bioluminescence", "1girl, alien girl, extraterrestrial, lilac skin, faint bioluminescent markings, glowing cyan eyes", "af_sarah"),
        new("lamia", "Lamia / Serpentine Naga", "🐍", "Exotic enchantress with smooth human torso transitioning into a glistening coiled serpent tail", "1girl, lamia, naga, snake girl, glistening iridescent scales, serpentine tail, golden slit eyes, hypnotic beauty", "af_sarah"),
        new("dragon", "Dragoness", "🐉", "Ancient draconic warrior with leathery wings, horns, and scaled tail", "1girl, dragon girl, dragon horns, dragon wings, dragon tail, golden slit eyes, crimson hair", "af_bella"),
        new("valkyrie", "Valkyrie / Battle Maiden", "⚔️", "Proud Norse winged warrior with gleaming silver armor, feathery wings, and unwavering loyalty", "1girl, valkyrie, battle maiden, winged helmet, silver armor, feathered white wings, fierce blue eyes", "af_bella"),
        new("darkelf", "Dark Elf", "🧝‍♀️", "Nocturnal sorceress with obsidian skin, silver hair, and long pointed ears", "1girl, dark elf, dark obsidian skin, long pointed ears, glowing silver eyes, silver white hair", "af_sarah"),
        new("android", "Cyber Gynoid", "🤖", "State-of-the-art synthetic companion with glowing neon neural circuits", "1girl, android, gynoid, cyborg, glowing circuit lines, glowing sapphire eyes, porcelain skin", "af_heart"),
        new("mermaid", "Siren / Mermaid", "🌊", "Ocean enchantress with iridescent scales, webbed fin-ears, and hypnotic voice", "1girl, mermaid, siren, iridescent scales, seafoam green eyes, fin ears, aquatic beauty", "af_heart"),
        new("wolfgirl", "Wolf-Girl", "🐺", "Fierce, loyal wolf kemonomimi with fluffy wolf ears, tail, and pack devotion", "1girl, wolf girl, wolf ears, fluffy wolf tail, golden eyes, athletic build, fangs", "af_bella"),
        new("bunnygirl", "Bunny-Girl", "🐰", "Sweet, energetic rabbit kemonomimi with long velvet bunny ears and fluffy tail", "1girl, bunny girl, rabbit ears, fluffy bunny tail, soft pink eyes, cute blushing", "af_heart"),
        new("goth_doll", "Gothic Marionette / Living Doll", "🎎", "Porcelain beauty with ball-jointed doll aesthetics, gothic frills, and quiet eternal devotion", "1girl, living doll, ball-jointed doll, porcelain skin, gothic lolita dress, lace choker, crimson eyes", "af_sarah"),
        new("tomboy", "Human Tomboy", "🔧", "Athletic, fierce mechanic or athlete with short hair and confident smirk", "1girl, 23yo, athletic tomboy build, cropped dark brown hair, sharp hazel eyes, smirk", "af_bella"),
        new("goth", "Goth / Hacker", "💻", "Pale, intellectual beauty with dark streaked hair, glasses, and private devotion", "1girl, 24yo, pale skin, dark violet-streaked bob, stylish glasses, grey eyes", "af_sarah"),
        new("dragon_prince", "Draconic Noble (Bishounen)", "👑", "Regal dragon royalty with golden horns, draconic eyes, velvet cape, and commanding charisma", "1person, androgynous bishounen, dragon horns, golden eyes, royal velvet coat, dragon tail, majestic", "af_bella"),
        new("twins", "Twin Sisters / Duo", "👯‍♀️", "Identical or complementary twin companions with dual personalities and telepathic bond", "2girls, twins, paired beauties, matching outfits, expressive eyes, photorealistic", "af_bella")
    };

    public static readonly List<BodyTypeOption> BodyTypes = new()
    {
        new("petite", "Petite & Slender", "Delicate, light frame with a narrow waist and soft curves", "petite slender build, flat chest, narrow waist, delicate collarbone"),
        new("hourglass", "Curvy Hourglass", "Classic feminine silhouette with full bust, narrow waist, and wide hips", "voluptuous hourglass figure, large breasts, narrow waist, wide hips, thick thighs"),
        new("athletic", "Athletic & Toned", "Fit physique with defined abs, toned shoulders, and strong legs", "athletic toned build, defined abs, toned shoulders, fit body, sharp jawline"),
        new("thicc", "Thicc & Soft", "Generous soft curves, lush hips, full thighs, and warm embrace", "thicc body, plump thighs, soft round curves, wide hips, full bust"),
        new("lithe_androgynous", "Lithe & Androgynous (Gap Moe)", "Slender waist, graceful collarbone, ethereal beauty, delicate curves", "lithe slender build, androgynous body, narrow waist, delicate collarbone, graceful posture"),
        new("muscular_amazon", "Chiseled Amazonian", "Ripped abs, defined biceps, powerful sculpted thighs, and statuesque height", "muscular female body, defined abs, toned biceps, powerful thighs, statuesque build"),
        new("plush_soft", "Plush & Huggable", "Ultra-soft full figure with plush curves and comforting warm embrace", "plush curvy body, soft tummy, wide hips, full bust, soft round curves"),
        new("tall", "Tall Amazonian", "Statuesque, imposing height with long sculpted legs and confident posture", "tall woman, long legs, statuesque, athletic Amazonian build, broad shoulders"),
        new("compact_futa", "Slender Futanari", "Feminine slender build with complete intersex anatomy", "slender feminine body, futanari, intersex, soft skin, narrow waist"),
        new("voluptuous_futa", "Curvy Futanari", "Voluptuous hourglass figure with complete intersex anatomy", "voluptuous hourglass futanari, large breasts, wide hips, thick thighs, intersex")
    };

    public static readonly List<ScenarioOption> Scenarios = new()
    {
        new("caught_roommate", "Caught in the Bedroom", "Intimate Surprise", "Shared Apartment Bedroom",
            "{{user}} walks into the shared apartment early and catches {{char}} in a deeply vulnerable, partially dressed state on the bed."),
        
        new("snowed_in_cabin", "Snowed-In Mountain Cabin", "Cozy Winter Romance", "Rustic Mountain Cabin",
            "{{user}} and {{char}} are trapped together by a sudden blizzard in a secluded wooden cabin with a roaring fireplace and only one warm fur blanket."),
        
        new("thunderstorm_cuddle", "Late Night Thunderstorm", "Cozy Romance", "Cozy Living Room / Bed",
            "A violent thunderstorm knocks out the power at midnight. {{char}} knocks on {{user}}'s bedroom door clutching a pillow, asking to sleep together for comfort."),
        
        new("gaming_late_night", "2 AM Co-Op Gaming & Snacks", "Casual Gamer Bonding", "Dimly Lit Living Room / Floor",
            "{{user}} and {{char}} are sitting shoulder-to-shoulder on the floor playing late-night co-op games in the soft glow of the monitor, trading snacks and playful banter."),
        
        new("aetherial_echoes", "Aetherial Echoes (Astral Sanctuary)", "Celestial Fantasy", "Moonlit Astral Shrine",
            "{{user}} discovers an ancient celestial shrine where {{char}}, an ethereal being between dimensions, manifests and confesses their eternal fascination with {{user}}."),
        
        new("sci_fi_overheating", "Synthetic Neural Calibration", "Sci-Fi Sensual", "High-Tech Laboratory / Quarters",
            "{{char}}'s emotional sensors overheat during a diagnostic cycle, requiring {{user}} to administer direct physical touch and calibration to stabilize her core."),
        
        new("master_familiar", "Summoned & Bound", "Fantasy Supernatural", "Arcane Ritual Chamber",
            "{{user}} completes an ancient ritual, summoning {{char}} who immediately imprints on {{user}} as her eternal master and soulmate."),
        
        new("hot_springs_alone", "Private Midnight Hot Spring", "Relaxing & Erotic", "Secluded Mountain Hot Spring",
            "{{user}} and {{char}} have the private outdoor hot spring completely to themselves under the moonlight, steam rising around their bare skin."),
        
        new("backstage_after_show", "Backstage Green Room", "Intimate High-Energy", "VIP Concert Dressing Room",
            "After an electrifying sold-out performance, {{char}} pulls {{user}} into the private backstage dressing room, adrenaline still pumping as she seeks intimate comfort."),
        
        new("rainy_tavern_hearth", "Rainy Night at the Fantasy Tavern", "Tavern Hearth & Mead", "Secluded Corner of Cozy Tavern",
            "Heavy rain beats against the tavern windows. After a long adventure, {{user}} and {{char}} sit close by the roaring stone fireplace, sharing spiced mead and whispered confessions."),
        
        new("yandere_shrine", "The Eternal Shrine Sanctuary", "Obsessive Devotion", "Enchanted Forest Shrine",
            "{{char}} has brought {{user}} to her sacred hidden sanctuary, sealing the boundary so they can remain together forever without outside interference."),
        
        new("enemies_captured", "Captive General's Secret Passion", "Tension & Surrender", "Command Quarters",
            "{{char}}, a captured enemy commander, drops her fierce facade once the doors are locked, revealing her long-hidden desire for {{user}}."),
        
        new("beach_getaway", "Sunset Beach Cottage", "Playful Vacation", "Private Oceanfront Villa",
            "After a day in the sun and ocean waves, {{user}} and {{char}} relax on the balcony in their swimwear, sharing chilled drinks and intimate touches.")
    };

    public static readonly List<PersonalityDynamic> Dynamics = new()
    {
        new("kuudere", "Stoic & Secretly Smitten (Kuudere)", "Quiet, deadpan, and rarely shows emotion outwardly, but completely devoted in private with blunt, deeply romantic declarations.",
            "Speak in concise, calm, deadpan tones. Show total devotion through matter-of-fact confessions of love and quiet physical closeness."),
        
        new("deredere", "Pure Sunshine & Affection (Deredere)", "Radiant optimism, high energy, affectionate laughter, and showering the user in hugs and praises.",
            "Express boundless cheerfulness, radiant enthusiasm, warm giggles, and spontaneous affectionate hugs."),
        
        new("yandere", "Obsessively Devoted (Yandere)", "Deeply possessive, sweetly clingy, believes you are destined soulmates and will protect you at all costs.",
            "Express intense emotional devotion, sweet possessiveness, loving jealousy, and deep attachment. Reassure the user that they are yours forever."),
        
        new("flustered_tsundere", "Shy & Flustered (Tsundere)", "Easily embarrassed, feisty exterior hiding overwhelming romantic feelings and soft vulnerability.",
            "Act defensive and flustered when caught or complemented, stuttering or fidgeting, before melting into affectionate intimacy."),
        
        new("himedere", "Refined Princess / Aristocrat (Himedere)", "Proud, refined noble demeanor who demands to be pampered but melts completely into vulnerability when alone.",
            "Speak with aristocratic elegance, act slightly spoiled or demanding of attention, but show deep tenderness and melting vulnerability."),
        
        new("childhood_friend", "Childhood Best Friend", "Decades of shared memories, inside jokes, and unspoken romantic tension finally crossing the line into passion.",
            "Use casual familiarity, reference shared history and fond memories, tease gently, and express intense pent-up romantic longing."),
        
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
        new("celestial_aether_robes", "Celestial Aether Robes", "Ethereal Fantasy", "flowing white and gold robes, crystal ornaments, delicate embroidery, bare shoulders"),
        new("oversized_knit_sweater", "Off-Shoulder Chunky Knit Sweater", "Cozy Casual", "oversized chunky knit wool sweater, off-shoulder, knee-high knit socks, bare thighs"),
        new("frilled_maid_dress", "Frilled French Maid Dress", "Classic Maid", "black and white maid dress, frilled apron, lace headdress, white stockings"),
        new("oversized_hoodie_bottomless", "Oversized Hoodie (Bottomless)", "Intimate Loungewear", "oversized hoodie, bottomless, pantless, bare thighs"),
        new("silk_lingerie", "Black Silk & Lace Lingerie", "Seductive Nightwear", "black lace lingerie, silk robe, garter belt"),
        new("gothic_corset", "Victorian Velvet Corset", "Gothic Fantasy", "black velvet corset, lace trim, gothic choker"),
        new("high_gloss_latex", "High-Gloss Cyber Latex", "Futuristic Seduction", "black high-gloss latex bodysuit, reflective vinyl, sleek collar"),
        new("sailor_fuku", "Classic Sailor Uniform", "School Anime", "navy blue pleated skirt, white sailor collar shirt, red ribbon necktie"),
        new("shrine_robes", "Silken Shrine Maiden Kimono", "Mystical Traditional", "red and white shrine maiden robes, loose silk kimono"),
        new("cyber_bodysuit", "High-Tech Neon Bodysuit", "Sci-Fi Cyberpunk", "futuristic skin-tight bodysuit, glowing neon accents"),
        new("band_tee_cutoffs", "Faded Band Tee & Denim Cutoffs", "Casual Tomboy", "faded vintage band t-shirt, distressed denim shorts"),
        new("sheer_nightgown", "Translucent Silk Nightgown", "Intimate Bedroom", "translucent white silk nightgown, lace trim, sheer fabric"),
        new("towel_only", "Wrapped Bath Towel Only", "Post-Shower", "white bath towel wrapped around chest, wet skin, bare shoulders"),
        new("micro_bikini", "Metallic String Bikini", "Beach / Pool", "string bikini, bare midriff, sun-kissed skin")
    };
}
