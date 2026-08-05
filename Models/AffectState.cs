using System;

namespace SanctuaryServer.Models;

public class AffectState
{
    public string CardId { get; set; } = "";
    public string PrimaryMood { get; set; } = "Playful";
    public double Valence { get; set; } = 0.5;   // -1.0 (Sad/Angry) to +1.0 (Happy/Ecstatic)
    public double Arousal { get; set; } = 0.5;   // 0.0 (Calm/Sleepy) to 1.0 (Excited/Passionate)
    public double Dominance { get; set; } = 0.0; // -1.0 (Submissive) to +1.0 (Dominant)
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
