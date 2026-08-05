using System;

namespace SanctuaryServer.Models;

public class EnvironmentState
{
    public string CardId { get; set; } = "default_card";
    public string Location { get; set; } = "Cozy Living Room";
    public string CurrentOutfit { get; set; } = "Faded band tee & denim cutoffs";
    public string TimeOfDay { get; set; } = "Evening";
    public string Activity { get; set; } = "Relaxing on the couch";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
