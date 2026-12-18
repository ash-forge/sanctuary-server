using System;
using System.Collections.Generic;

namespace SanctuaryServer.Models;

public class CharacterCard
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Tagline { get; set; } = "";
    public string Description { get; set; } = "";
    public string Personality { get; set; } = "";
    public string Scenario { get; set; } = "";
    public string FirstMsg { get; set; } = "";
    public List<string> AlternateGreetings { get; set; } = new();
    public string SystemPrompt { get; set; } = "";
    public string MesExample { get; set; } = "";
    public string PostHistoryInstructions { get; set; } = "";
    public string AvatarPath { get; set; } = "";
    public string VisualAnchor { get; set; } = "";
    public string VoiceModel { get; set; } = "af_heart";
    public string? LoraModel { get; set; }
    public float LoraWeight { get; set; } = 0.8f;
    public string? LoraTriggers { get; set; }
    public string? SecondaryLoraModel { get; set; }
    public float SecondaryLoraWeight { get; set; } = 0.6f;
    public bool AutoMatchLoras { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastChatAt { get; set; }
    public int UserMessageCount { get; set; }
}
