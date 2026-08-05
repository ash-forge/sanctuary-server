using System;

namespace SanctuaryServer.AI;

public static class PartnerGreetingEngine
{
    public static string GenerateGreeting(string partnerName, string userNickname)
    {
        var hour = DateTime.Now.Hour;
        var nickname = string.IsNullOrWhiteSpace(userNickname) ? "babe" : userNickname;
        var name = string.IsNullOrWhiteSpace(partnerName) ? "Riley" : partnerName;

        return hour switch
        {
            >= 5 and < 12 => $"Good morning {nickname}! I hope you slept well. What are we getting into today? ☕",
            >= 12 and < 17 => $"Hey {nickname}! Just checking in on you. How's your day going so far? ❤️",
            >= 17 and < 22 => $"Hey {nickname}, welcome home! So glad you're here. Ready to relax together? 🌇",
            _ => $"Hey {nickname}, late night? I'm right here with you. ❤️"
        };
    }

    public static string GetCurrentActivity()
    {
        var hour = DateTime.Now.Hour;
        return hour switch
        {
            >= 6 and < 9 => "Brewing morning coffee & listening to music",
            >= 9 and < 12 => "Getting work done & relaxing",
            >= 12 and < 14 => "Grabbing lunch",
            >= 14 and < 18 => "Hanging out & browsing the web",
            >= 18 and < 21 => "Relaxing on the couch & unwinding",
            >= 21 and < 24 => "Chilling in cozy clothes",
            _ => "Resting in bed"
        };
    }
}
