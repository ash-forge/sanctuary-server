using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public record VrmGenerationConfig(
    string HairStyle,
    string HairColorHex,
    string SkinToneHex,
    string EyeColorHex,
    string OutfitStyle,
    string OutfitColorHex
);

public static class VrmGeneratorEngine
{
    public static async Task<string> GenerateCompanion3DModel(string cardId, VrmGenerationConfig config)
    {
        var avatarDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "avatars");
        Directory.CreateDirectory(avatarDir);

        var jsonPath = Path.Combine(avatarDir, $"{cardId}_procedural_vrm.json");
        var meta = new
        {
            cardId = cardId,
            generatedAt = DateTime.UtcNow,
            hairStyle = config.HairStyle,
            hairColor = config.HairColorHex,
            skinTone = config.SkinToneHex,
            eyeColor = config.EyeColorHex,
            outfitStyle = config.OutfitStyle,
            outfitColor = config.OutfitColorHex,
            generatorVersion = "v1.0-procedural-vrm"
        };

        var jsonStr = JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(jsonPath, jsonStr);

        return $"/avatars/{cardId}_procedural_vrm.json";
    }
}
