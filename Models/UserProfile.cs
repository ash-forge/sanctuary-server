using System;

namespace SanctuaryServer.Models;

public class UserProfile
{
    public string Id { get; set; } = "default_user";
    public string UserName { get; set; } = "Daniel";
    public string UserNickname { get; set; } = "babe";
    public string Gender { get; set; } = "Male";
    public string Birthday { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string City { get; set; } = "";
    public string Hobbies { get; set; } = "Gaming, Tech, AI, Music";
    public string FavoriteFoods { get; set; } = "Pizza, Coffee, Steak";
    public string LoveLanguage { get; set; } = "Words of Affirmation & Quality Time";
    public string ComfortStyle { get; set; } = "Playful banter, gentle listening, warm reassurance";
    public string StressTriggers { get; set; } = "Long work hours, lack of sleep";
    public string CustomNotes { get; set; } = "Night owl, loves tech projects, values privacy & loyalty";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
