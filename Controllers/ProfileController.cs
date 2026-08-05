using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Data;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/profile")]
public class ProfileController : ControllerBase
{
    private readonly Database _db;

    public ProfileController(Database db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetProfile()
    {
        var profile = await _db.GetUserProfile();
        return Ok(profile);
    }

    [HttpPost]
    public async Task<IActionResult> SaveProfile([FromBody] UserProfile profile)
    {
        if (profile == null) return BadRequest("Profile payload is required.");
        await _db.SaveUserProfile(profile);
        return Ok(new { ok = true, profile });
    }
}
