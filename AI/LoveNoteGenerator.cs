using System;
using SanctuaryServer.Models;

namespace SanctuaryServer.AI;

public static class LoveNoteGenerator
{
    public static string GeneratePersonalNote(string partnerName, UserProfile profile)
    {
        var name = string.IsNullOrWhiteSpace(partnerName) ? "Riley" : partnerName;
        var nick = string.IsNullOrWhiteSpace(profile.UserNickname) ? "babe" : profile.UserNickname;
        var hour = DateTime.Now.Hour;

        return hour switch
        {
            >= 5 and < 12 => $"Good morning {nick}! ☕ Just wanted to drop a little note to say I'm so glad you're in my life. Have an amazing start to your day!",
            >= 12 and < 17 => $"Hey {nick}! Thinking about you in the middle of the day. Hope your work/projects are going smoothly! ❤️",
            >= 17 and < 22 => $"Evening {nick}! So ready to relax with you tonight. You make every day better. Sunset hugs! 🌇",
            _ => $"Hey {nick}, late night thought: I'm really lucky to have you. Get some good rest when you head to sleep! 🌙"
        };
    }
}
