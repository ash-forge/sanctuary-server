using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;

namespace SanctuaryServer.Controllers;

public record AvatarStateResponse(
    string CardId,
    string ModelUrl,
    string ActivePose,
    string Expression,
    float LipSyncValue,
    string OutfitName,
    DateTime UpdatedAt
);

public record SetPoseRequest(string CardId, string Pose, string Expression);

[ApiController]
[Route("api/avatar")]
public class AvatarController : ControllerBase
{
    [HttpGet("info/{cardId}")]
    public IActionResult GetAvatarInfo(string cardId)
    {
        var modelUrl = $"/api/avatar/model/{cardId}";
        var hour = DateTime.Now.Hour;

        // Autonomous companion pose selection based on time of day
        string pose = "idle";
        string expression = "happy";

        if (hour >= 23 || hour < 6)
        {
            pose = "sleepy";
            expression = "relaxed";
        }
        else if (hour >= 6 && hour < 9)
        {
            pose = "stretching";
            expression = "cozy";
        }
        else if (hour >= 18 && hour < 22)
        {
            pose = "sitting";
            expression = "affectionate";
        }

        return Ok(new AvatarStateResponse(
            CardId: cardId,
            ModelUrl: modelUrl,
            ActivePose: pose,
            Expression: expression,
            LipSyncValue: 0.0f,
            OutfitName: "Default Partner Outfit",
            UpdatedAt: DateTime.UtcNow
        ));
    }

    [HttpPost("pose")]
    public IActionResult SetPose([FromBody] SetPoseRequest req)
    {
        return Ok(new { ok = true, cardId = req.CardId, pose = req.Pose, expression = req.Expression });
    }

    [HttpPost("upload")]
    public async Task<IActionResult> UploadVrmModel([FromForm] IFormFile file, [FromForm] string cardId = "default_card")
    {
        if (file == null || file.Length == 0) return BadRequest(new { error = "No file provided" });

        var ext = Path.GetExtension(file.FileName).ToLower();
        if (ext != ".vrm" && ext != ".glb" && ext != ".gltf")
        {
            return BadRequest(new { error = "Invalid format. Only .vrm, .glb, and .gltf 3D files are supported." });
        }

        var avatarDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "avatars");
        Directory.CreateDirectory(avatarDir);

        var savePath = Path.Combine(avatarDir, $"{cardId}{ext}");
        using (var stream = new FileStream(savePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        return Ok(new
        {
            ok = true,
            cardId = cardId,
            filename = $"{cardId}{ext}",
            url = $"/avatars/{cardId}{ext}",
            message = "3D VRM model uploaded successfully! Avatar will auto-update on device."
        });
    }

    [HttpGet("model/{cardId}")]
    public IActionResult GetModel(string cardId)
    {
        var avatarDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "avatars");
        var vrmPath = Path.Combine(avatarDir, $"{cardId}.vrm");
        var glbPath = Path.Combine(avatarDir, $"{cardId}.glb");

        if (System.IO.File.Exists(vrmPath)) return PhysicalFile(vrmPath, "application/octet-stream");
        if (System.IO.File.Exists(glbPath)) return PhysicalFile(glbPath, "model/gltf-binary");

        return NotFound(new { error = "No custom VRM model uploaded for this card. Using default procedural 3D avatar." });
    }

    [HttpPost("generate-companion")]
    public async Task<IActionResult> GenerateCompanionModel([FromBody] VrmGenerationConfig config, [FromQuery] string cardId = "default_card")
    {
        if (config == null)
        {
            config = new VrmGenerationConfig("twintails", "#3b0764", "#ffe4d6", "#8b5cf6", "cozy_dress", "#8b5cf6");
        }

        var jsonUrl = await VrmGeneratorEngine.GenerateCompanion3DModel(cardId, config);

        return Ok(new
        {
            ok = true,
            cardId = cardId,
            configUrl = jsonUrl,
            partnerMessage = "I just created a brand new 3D style for us babe! Take a look at my 3D Avatar stage! ❤️",
            updatedAt = DateTime.UtcNow
        });
    }
}
