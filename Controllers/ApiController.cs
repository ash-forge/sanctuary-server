using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;
using SanctuaryServer.Security;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api")]
public class ApiController : ControllerBase
{
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;
    private readonly SdSidecarManager _sd;
    private readonly SdImageGenerator _sdGen;
    private readonly NeuralVoiceService _voice;
    private readonly VaultSecurityService _vault;

    public ApiController(
        Database db,
        LocalInferenceEngine ai,
        SdSidecarManager sd,
        SdImageGenerator sdGen,
        NeuralVoiceService voice,
        VaultSecurityService vault)
    {
        _db = db;
        _ai = ai;
        _sd = sd;
        _sdGen = sdGen;
        _voice = voice;
        _vault = vault;
    }

    [HttpGet("health")]
    public async Task<IActionResult> Health()
    {
        var llmTask = _ai.GetDiagnosticsAsync();
        var diffTask = _sdGen.GetDiagnosticsAsync();
        var voiceTask = _voice.GetDiagnosticsAsync();
        var vaultTask = _vault.GetStatusAsync();
        await Task.WhenAll(llmTask, diffTask, voiceTask, vaultTask);

        var llm = llmTask.Result;
        var diff = diffTask.Result;
        var voice = voiceTask.Result;
        var vault = vaultTask.Result;
        var hmb = _db.GetHmbStats();

        return Ok(new
        {
            status = "online",
            app = "Project Sanctuary Server",
            version = "2.3.0-hmb64",
            privacy = "100%-local-zero-telemetry",
            storage = "64-bit HMB (HAVENMEM .hmb)",
            ai_status = llm.Healthy ? $"ready ({llm.Engine})" : "offline_standby",
            llm = new
            {
                healthy = llm.Healthy,
                installed = llm.Installed,
                canStart = !llm.Healthy && llm.Installed,
                managed = llm.Managed,
                engine = llm.Engine,
                endpoint = llm.Endpoint,
                activeModel = llm.ActiveModel,
                hardwareBackend = llm.HardwareBackend,
                supportsHotSwap = llm.SupportsHotSwap,
                downloadUrl = "https://github.com/ssfdre38/haven-cpp/releases"
            },
            diffusion = new
            {
                available = diff.Available,
                installed = diff.Installed,
                canStart = !diff.Available && diff.Installed,
                managed = diff.Managed,
                engine = diff.Engine,
                endpoint = diff.Endpoint,
                downloadUrl = "https://github.com/ssfdre38/haven-diffusion-cpp/releases"
            },
            voice = new
            {
                offlineOnly = voice.OfflineOnly,
                engine = voice.ActiveEngine,
                available = voice.Available,
                isNeural = voice.IsNeural,
                installed = voice.Installed,
                canStart = !voice.IsNeural && voice.Installed,
                managed = voice.Managed,
                endpoint = voice.Endpoint,
                downloadUrl = "https://github.com/ssfdre38/haven-voice-cpp/releases"
            },
            hmb = new
            {
                format = hmb.Format,
                embeddingDim = hmb.EmbeddingDim,
                totalRecords = hmb.TotalRecords,
                cognitiveAnchors = hmb.CognitiveAnchorCount,
                binaryBytes = hmb.BinaryBytes,
                vaultFile = Path.GetFileName(hmb.VaultPath)
            },
            vault = new { hasPin = vault.HasPin, isLocked = vault.IsLocked },
            timestamp = DateTime.UtcNow
        });
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        var port = await _db.GetSetting("ServerPort", "5200");
        return Ok(new { port });
    }

    // ── On-Demand Local Sovereign Engine Control (haven-cpp, haven-diffusion, haven-voice) ──
    [HttpPost("engines/{engine}/start")]
    public async Task<IActionResult> StartLocalEngine(string engine, System.Threading.CancellationToken ct)
    {
        var key = (engine ?? "").Trim().ToLowerInvariant();
        SanctuaryEngineActionResult result = key switch
        {
            "llm" or "haven-cpp" or "haven_cpp" or "haven-server" => await _ai.StartHavenCppOnDemandAsync(ct),
            "diffusion" or "haven-diffusion" or "haven_diffusion" or "haven-diff-server" => await _sd.StartHavenDiffusionOnDemandAsync(ct),
            "voice" or "haven-voice" or "haven_voice" or "haven-voice-server" => await _voice.StartHavenVoiceOnDemandAsync(ct),
            _ => new SanctuaryEngineActionResult(false, false, false, false, false, key, "", null,
                $"Unknown engine '{engine}'. Expected 'llm' (haven-cpp), 'diffusion' (haven-diffusion), or 'voice' (haven-voice).")
        };

        var isKnown = key is "llm" or "haven-cpp" or "haven_cpp" or "haven-server"
            or "diffusion" or "haven-diffusion" or "haven_diffusion" or "haven-diff-server"
            or "voice" or "haven-voice" or "haven_voice" or "haven-voice-server";
        var statusCode = result.Ok ? 200 : (!result.Installed && isKnown ? 404 : 400);
        return StatusCode(statusCode, new
        {
            ok = result.Ok,
            online = result.Online,
            installed = result.Installed,
            alreadyRunning = result.AlreadyRunning,
            managed = result.Managed,
            engine = result.Engine,
            endpoint = result.Endpoint,
            message = result.Message,
            error = result.Ok ? null : result.Message
        });
    }

    [HttpPost("engines/{engine}/stop")]
    public IActionResult StopLocalEngine(string engine)
    {
        var key = (engine ?? "").Trim().ToLowerInvariant();
        SanctuaryEngineActionResult result = key switch
        {
            "llm" or "haven-cpp" or "haven_cpp" or "haven-server" => _ai.StopManagedHavenCpp(),
            "diffusion" or "haven-diffusion" or "haven_diffusion" or "haven-diff-server" => _sd.StopManagedHavenDiffusion(),
            "voice" or "haven-voice" or "haven_voice" or "haven-voice-server" => _voice.StopManagedHavenVoice(),
            _ => new SanctuaryEngineActionResult(false, false, false, false, false, key, "", null,
                $"Unknown engine '{engine}'. Expected 'llm' (haven-cpp), 'diffusion' (haven-diffusion), or 'voice' (haven-voice).")
        };

        return StatusCode(result.Ok ? 200 : 409, new
        {
            ok = result.Ok,
            online = result.Online,
            installed = result.Installed,
            managed = result.Managed,
            engine = result.Engine,
            endpoint = result.Endpoint,
            message = result.Message,
            error = result.Ok ? null : result.Message
        });
    }

    [HttpGet("cards")]
    public async Task<IActionResult> GetCards()
    {
        var cards = await _db.GetCards();
        return Ok(cards);
    }

    [HttpPost("cards")]
    public async Task<IActionResult> SaveCard([FromBody] Models.CharacterCard card)
    {
        if (string.IsNullOrWhiteSpace(card.Id)) card.Id = Guid.NewGuid().ToString("N");
        await _db.SaveCard(card);
        return Ok(new { ok = true, card });
    }

    [HttpPost("cards/import-json")]
    public async Task<IActionResult> ImportCardJson([FromBody] JsonElement payload)
    {
        var rawJson = payload.GetRawText();
        var card = await TavernImportEngine.ImportFromJsonAsync(rawJson, _db);
        if (card != null)
            return Ok(new { ok = true, card });
        return BadRequest(new { ok = false, error = "Failed to parse character card JSON." });
    }

    [HttpPost("cards/upload")]
    public async Task<IActionResult> UploadCardFile(IFormFile file)
    {
        if (file == null || file.Length == 0) return BadRequest("File is empty.");

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();

        Models.CharacterCard card;
        if (file.FileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            card = Cards.CardParser.ParsePng(bytes);
            var safeId = Regex.Replace(card.Id, @"[^a-zA-Z0-9_\-]", "_");
            var avatarDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "avatars");
            Directory.CreateDirectory(avatarDir);
            var avatarFile = Path.Combine(avatarDir, $"{safeId}.png");
            await System.IO.File.WriteAllBytesAsync(avatarFile, bytes);
            card.AvatarPath = $"/avatars/{safeId}.png";
        }
        else
        {
            var json = Encoding.UTF8.GetString(bytes);
            card = Cards.CardParser.ParseJson(json);
        }

        await _db.SaveCard(card);
        return Ok(new { ok = true, card });
    }

    [HttpDelete("cards/{id}")]
    public async Task<IActionResult> DeleteCard(string id)
    {
        var success = await _db.DeleteCard(id);
        return Ok(new { ok = success, message = success ? "Card deleted successfully." : "Card not found." });
    }

    [HttpPost("cards/{id}/clone")]
    public async Task<IActionResult> CloneCard(string id)
    {
        var clone = await _db.CloneCard(id);
        if (clone != null) return Ok(new { ok = true, card = clone });
        return NotFound(new { ok = false, error = "Card not found." });
    }

    [HttpGet("cards/{id}/export-json")]
    public async Task<IActionResult> ExportCardJson(string id)
    {
        var card = await _db.GetCard(id);
        if (card == null) return NotFound(new { ok = false, error = "Card not found." });

        var tavernV2 = new
        {
            spec = "chara_card_v2",
            spec_version = "2.0",
            data = new
            {
                name = card.Name,
                description = card.Description,
                personality = card.Personality,
                scenario = card.Scenario,
                first_mes = card.FirstMsg,
                mes_example = card.MesExample ?? "",
                creator_notes = "Exported from Sanctuary Sovereign Studio v2.0",
                system_prompt = card.SystemPrompt ?? "",
                post_history_instructions = card.PostHistoryInstructions ?? "",
                tags = new[] { "Sanctuary", "Companion", "Sovereign" },
                creator = "Sanctuary Server",
                character_version = "2.0",
                alternate_greetings = card.AlternateGreetings ?? new System.Collections.Generic.List<string>(),
                extensions = new
                {
                    visual_anchor = card.VisualAnchor,
                    voice_model = card.VoiceModel
                }
            }
        };

        var safeName = Regex.Replace(card.Name ?? "Companion", @"[^a-zA-Z0-9_\-]", "_");
        var jsonBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(tavernV2, new JsonSerializerOptions { WriteIndented = true }));
        return File(jsonBytes, "application/json", $"{safeName}_TavernV2.json");
    }

    // Per-companion 64-bit HMB cognitive memory CRUD & semantic search
    public record AddMemoryDto(string Fact, string? Category = "EPISODIC", string? Concept = null);

    [HttpGet("hmb/stats")]
    public IActionResult GetHmbStats()
    {
        var s = _db.GetHmbStats();
        return Ok(new
        {
            ok = true,
            format = s.Format,
            embeddingDim = s.EmbeddingDim,
            totalRecords = s.TotalRecords,
            cognitiveAnchors = s.CognitiveAnchorCount,
            binaryBytes = s.BinaryBytes,
            vaultFile = Path.GetFileName(s.VaultPath),
            partitions = s.PartitionCounts
        });
    }

    [HttpGet("hmb/search")]
    public IActionResult SearchHmb([FromQuery] string q, [FromQuery] string? cardId = null, [FromQuery] int topK = 8)
    {
        var prefix = string.IsNullOrWhiteSpace(cardId) ? null : $"{cardId}::";
        var hits = _db.Vault.SearchCognitiveTopK(q ?? "", conceptPrefix: prefix, topK: Math.Clamp(topK, 1, 32), minSimilarity: 0.05);
        return Ok(new
        {
            ok = true,
            query = q ?? "",
            count = hits.Count,
            matches = hits.ConvertAll(h => new
            {
                id = (long)h.Anchor.Id,
                category = h.Anchor.Category,
                concept = h.Anchor.ConceptName,
                content = h.Anchor.TextContent,
                salience = h.Anchor.Weight,
                score = Math.Round(h.Score, 4),
                similarity = Math.Round(h.Similarity, 4)
            })
        });
    }

    [HttpGet("memories/{cardId}")]
    public async Task<IActionResult> GetCardMemories(string cardId)
    {
        var items = await _db.GetMemoryEntries(cardId);
        return Ok(new { ok = true, cardId, storage = "64-bit HMB", count = items.Count, memories = items });
    }

    [HttpPost("memories/{cardId}")]
    public async Task<IActionResult> AddCardMemory(string cardId, [FromBody] AddMemoryDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Fact))
            return BadRequest(new { ok = false, error = "Memory fact is required." });

        var cat = HmbVaultEngine.NormalizeCognitiveCategory(dto.Category);
        await _db.AddMemoryIfUnique(cardId, dto.Fact.Trim(), cat, dto.Concept ?? cat);
        var items = await _db.GetMemoryEntries(cardId);
        return Ok(new { ok = true, count = items.Count, memories = items });
    }

    [HttpDelete("memories/{id:int}")]
    public async Task<IActionResult> DeleteCardMemory(int id)
    {
        var ok = await _db.DeleteMemory(id);
        return ok ? Ok(new { ok = true }) : NotFound(new { ok = false, error = "Memory anchor not found." });
    }

    [HttpGet("database/stats")]
    public async Task<IActionResult> GetDatabaseStats()
    {
        var stats = await _db.GetDatabaseStats();
        return Ok(new { ok = true, storage = "64-bit HMB", stats });
    }

    [HttpGet("database/table/{tableName}")]
    public async Task<IActionResult> GetTableData(string tableName, [FromQuery] int limit = 100, [FromQuery] int offset = 0)
    {
        var clampedLimit = Math.Clamp(limit, 1, 500);
        var clampedOffset = Math.Max(0, offset);
        var rows = await _db.GetTableRows(tableName, clampedLimit, clampedOffset);
        return Ok(new { ok = true, table = tableName, storage = "64-bit HMB", count = rows.Count, rows });
    }

    [HttpGet("database/backup")]
    public IActionResult DownloadDatabaseBackup()
    {
        _db.Vault.Flush();
        if (!System.IO.File.Exists(_db.DbPath)) return NotFound("64-bit HMB vault file not found.");
        var bytes = System.IO.File.ReadAllBytes(_db.DbPath);
        return File(bytes, "application/octet-stream", $"sanctuary_vault_{DateTime.UtcNow:yyyyMMdd_HHmmss}.hmb");
    }

    public record GenerateFantasyRequestDto(
        string Concept,
        string? RpMode = null,
        string? VoiceModel = null,
        string? LoraModel = null,
        float LoraWeight = 0.8f,
        bool GeneratePortrait = true);

    [HttpPost("cards/generate-fantasy")]
    public async Task<IActionResult> GenerateFantasy([FromBody] GenerateFantasyRequestDto req, System.Threading.CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Concept)) return BadRequest(new { ok = false, error = "Concept is required." });
        var generator = new FantasyCompanionGenerator(_ai, _db, _sdGen, _voice);
        var result = await generator.ForgeCompleteFantasyAsync(
            new FantasyForgeOptions(req.Concept, req.RpMode, req.VoiceModel, req.LoraModel, req.LoraWeight, req.GeneratePortrait),
            ct);
        return Ok(new
        {
            ok = true,
            card = result.Card,
            rpConfig = result.RoleplayConfig,
            lorebooks = result.Lorebooks,
            portraitUrl = result.PortraitUrl
        });
    }

    [HttpGet("loras")]
    public async Task<IActionResult> GetInstalledLoras()
    {
        string? activeFamily = null;
        try
        {
            var (_, fam, _) = await _sdGen.ProbeHavenDiffusionStateAsync();
            activeFamily = fam;
        }
        catch { }
        var loras = LoraRegistry.GetInstalledLoras(activeFamily);
        return Ok(loras);
    }

    public record DownloadLoraRequestDto(string Url, string? CustomName = null);

    [HttpPost("loras/download")]
    public async Task<IActionResult> DownloadLora([FromBody] DownloadLoraRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.Url)) return BadRequest(new { ok = false, error = "URL is required." });
        var (success, path, error) = await ModelDownloaderEngine.DownloadLoraAsync(req.Url, req.CustomName);
        if (success)
            return Ok(new { ok = true, message = "LoRA downloaded successfully!", path });
        return BadRequest(new { ok = false, error });
    }

    [HttpGet("sd/models")]
    public IActionResult GetSdModels()
    {
        var models = _sd.GetAvailableBaseModels();
        return Ok(new
        {
            activeModel = _sd.ActiveModelFileName,
            activeEngine = _sd.ActiveEngine,
            models
        });
    }

    public record SwitchSdModelRequestDto(string ModelFileName);

    [HttpPost("sd/switch-model")]
    public async Task<IActionResult> SwitchSdModel([FromBody] SwitchSdModelRequestDto req)
    {
        if (string.IsNullOrWhiteSpace(req.ModelFileName)) return BadRequest(new { ok = false, error = "Model file name is required." });
        var success = await _sd.SwitchBaseModelAsync(req.ModelFileName);
        if (success)
            return Ok(new { ok = true, activeModel = _sd.ActiveModelFileName, message = $"Successfully switched base diffusion model to {_sd.ActiveModelFileName}!" });
        return StatusCode(500, new { ok = false, error = $"Failed to hot-swap to model {req.ModelFileName}." });
    }
}
