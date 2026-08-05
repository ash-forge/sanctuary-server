using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api")]
public class ApiController : ControllerBase
{
    private readonly Database _db;
    private readonly LocalInferenceEngine _ai;

    public ApiController(Database db, LocalInferenceEngine ai)
    {
        _db = db;
        _ai = ai;
    }

    [HttpGet("health")]
    public async Task<IActionResult> Health()
    {
        var aiHealthy = await _ai.IsHealthyAsync();
        return Ok(new
        {
            status = "online",
            app = "Project Sanctuary Server",
            version = "1.0.0-offline",
            ai_status = aiHealthy ? "ready" : "offline_standby",
            timestamp = DateTime.UtcNow
        });
    }

    [HttpGet("settings")]
    public async Task<IActionResult> GetSettings()
    {
        var port = await _db.GetSetting("ServerPort", "8085");
        return Ok(new { port });
    }
}
