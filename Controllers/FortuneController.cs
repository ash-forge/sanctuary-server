using System;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/partner/fortune")]
public class FortuneController : ControllerBase
{
    private static readonly string[] Fortunes = new[]
    {
        "Today is going to bring unexpected good news. Keep your eyes open! 🌟",
        "A great idea is going to hit you today—write it down! 💡",
        "You're going to crush whatever tech project you touch today! 🚀",
        "Take a short break today and grab a cool drink. You deserve it! ☕",
        "Something fun and surprising is heading your way tonight! ✨"
    };

    [HttpGet]
    public IActionResult GetDailyFortune()
    {
        var rand = new Random(DateTime.Now.DayOfYear);
        var fortune = Fortunes[rand.Next(Fortunes.Length)];
        var luckyNum = rand.Next(1, 99);

        return Ok(new
        {
            ok = true,
            partnerMessage = $"Here's your daily fortune from me babe! ❤️",
            fortune = fortune,
            luckyNumber = luckyNum,
            todayMood = "Optimistic & Cheerful ☀️"
        });
    }
}
