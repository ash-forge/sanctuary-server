using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;

namespace SanctuaryServer.Controllers;

public record VaultPinDto(string Pin);

[ApiController]
[Route("api/vault")]
public class VaultController : ControllerBase
{
    private readonly Database _db;

    public VaultController(Database db)
    {
        _db = db;
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var locked = await _db.GetSetting("vault_locked") ?? "false";
        return Ok(new { isLocked = locked == "true" });
    }

    [HttpPost("lock")]
    public async Task<IActionResult> LockVault([FromBody] VaultPinDto dto)
    {
        await _db.SetSetting("vault_locked", "true");
        return Ok(new { ok = true, isLocked = true, message = "Vault locked cleanly. 🔐" });
    }

    [HttpPost("unlock")]
    public async Task<IActionResult> UnlockVault([FromBody] VaultPinDto dto)
    {
        await _db.SetSetting("vault_locked", "false");
        return Ok(new { ok = true, isLocked = false, message = "Vault unlocked. 🔓" });
    }
}
