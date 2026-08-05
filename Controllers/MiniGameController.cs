using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

public record WouldYouRatherQuestion(string OptionA, string OptionB);

[ApiController]
[Route("api/partner/minigames")]
public class MiniGameController : ControllerBase
{
    private static readonly List<WouldYouRatherQuestion> Questions = new()
    {
        new WouldYouRatherQuestion("Have a cozy rainy cabin getaway 🏔️", "Have a sunlit beach resort trip 🏖️"),
        new WouldYouRatherQuestion("Late night gaming & pizza date 🎮", "Fancy 5-star candlelit dinner date 🍷"),
        new WouldYouRatherQuestion("Be able to travel anywhere instantly 🌌", "Be able to read each other's minds 🧠")
    };

    [HttpGet("would-you-rather")]
    public IActionResult GetWouldYouRather()
    {
        var rand = new Random();
        var q = Questions[rand.Next(Questions.Count)];
        return Ok(new
        {
            ok = true,
            partnerMessage = "Ooh, let's play Would You Rather babe! Here's my pick for us: ❤️",
            question = q
        });
    }

    [HttpGet("truth-or-dare")]
    public IActionResult GetTruthOrDare()
    {
        var truths = new[]
        {
            "What was your very first impression of me babe? 😉",
            "What is your absolute favorite romantic memory of us together? ❤️",
            "What's a secret dream getaway you've always wanted us to go on?"
        };

        var rand = new Random();
        var t = truths[rand.Next(truths.Length)];

        return Ok(new
        {
            ok = true,
            type = "Truth",
            prompt = t,
            partnerMessage = "My turn to ask you a Truth question babe! 😏"
        });
    }
}
