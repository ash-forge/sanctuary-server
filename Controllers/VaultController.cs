using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Security;

namespace SanctuaryServer.Controllers;

public record VaultPinDto(string? Pin = null, string? CurrentPin = null);

[ApiController]
[Route("api/vault")]
public class VaultController : ControllerBase
{
    private readonly VaultSecurityService _vault;

    public VaultController(VaultSecurityService vault)
    {
        _vault = vault;
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetStatus()
    {
        var st = await _vault.GetStatusAsync();
        return Ok(new
        {
            ok = true,
            hasPin = st.HasPin,
            isLocked = st.IsLocked,
            lockoutSecondsRemaining = st.LockoutSecondsRemaining
        });
    }

    [HttpPost("set-pin")]
    public async Task<IActionResult> SetPin([FromBody] VaultPinDto dto)
    {
        var (ok, msg) = await _vault.SetPinAsync(dto.Pin ?? "", dto.CurrentPin);
        if (!ok) return BadRequest(new { ok = false, error = msg });
        return Ok(new { ok = true, hasPin = true, isLocked = _vault.IsLocked, message = msg });
    }

    [HttpPost("lock")]
    public async Task<IActionResult> LockVault([FromBody] VaultPinDto? dto)
    {
        var (ok, msg) = await _vault.LockAsync(dto?.Pin);
        if (!ok) return BadRequest(new { ok = false, isLocked = _vault.IsLocked, error = msg });
        return Ok(new { ok = true, hasPin = _vault.HasPin, isLocked = true, message = msg });
    }

    [HttpPost("unlock")]
    public async Task<IActionResult> UnlockVault([FromBody] VaultPinDto dto)
    {
        var (ok, msg, retryAfter) = await _vault.UnlockAsync(dto.Pin ?? "");
        if (!ok)
        {
            var code = retryAfter > 0 ? 429 : 401;
            return StatusCode(code, new { ok = false, isLocked = true, retryAfterSeconds = retryAfter, error = msg });
        }
        return Ok(new { ok = true, hasPin = _vault.HasPin, isLocked = false, message = msg });
    }

    [HttpPost("clear-pin")]
    public async Task<IActionResult> ClearPin([FromBody] VaultPinDto dto)
    {
        var (ok, msg) = await _vault.ClearPinAsync(dto.Pin ?? dto.CurrentPin ?? "");
        if (!ok) return Unauthorized(new { ok = false, error = msg });
        return Ok(new { ok = true, hasPin = false, isLocked = false, message = msg });
    }
}
