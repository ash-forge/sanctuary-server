using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using SanctuaryServer.Models;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/scenarios")]
public class ScenarioController : ControllerBase
{
    private static readonly List<ScenarioItem> DefaultScenarios = new()
    {
        new ScenarioItem
        {
            Id = "rainy_movie",
            Title = "Cozy Rainy Night Movie Date 🌧️🍿",
            Description = "Rain pouring outside, dim fairy lights, wrapped under a heavy blanket on the couch sharing popcorn.",
            Location = "Dimly lit living room couch",
            SuggestedOutfit = "oversized hoodie & cozy socks",
            Category = "Romantic"
        },
        new ScenarioItem
        {
            Id = "kitchen_snack",
            Title = "Late Night Kitchen Snack & Banter 🌙☕",
            Description = "It's 1 AM, sitting on the cool marble kitchen counter eating midnight snacks and talking about life.",
            Location = "Sunlit/Dim kitchen counter",
            SuggestedOutfit = "faded band tee & denim cutoffs",
            Category = "Casual"
        },
        new ScenarioItem
        {
            Id = "cabin_getaway",
            Title = "Weekend Cabin Getaway 🏔️🔥",
            Description = "A secluded pine cabin with a crackling fireplace, warm tea, and no phone service.",
            Location = "Rustic pine cabin fireplace",
            SuggestedOutfit = "flannel shirt & warm leggings",
            Category = "Romantic"
        },
        new ScenarioItem
        {
            Id = "intimate_evening",
            Title = "Private Intimate Evening 💕🔥",
            Description = "A quiet, romantic evening with candle light, soft music, and unconstrained intimacy.",
            Location = "Soft candlelit bedroom",
            SuggestedOutfit = "silk lace pajama set",
            Category = "Intimate"
        }
    };

    [HttpGet]
    public IActionResult GetScenarios()
    {
        return Ok(DefaultScenarios);
    }
}
