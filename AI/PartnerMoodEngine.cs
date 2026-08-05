using System;
using System.Text;

namespace SanctuaryServer.AI;

public static class PartnerMoodEngine
{
    public static string FormatMoodDirective(string mood)
    {
        var sb = new StringBuilder();
        sb.AppendLine("\n[PARTNER ACTIVE MOOD DIRECTIVE]");
        switch (mood?.ToLowerInvariant())
        {
            case "playfulwitty":
            case "playful":
                sb.AppendLine("- Express witty banter, lighthearted teasing, quick smiles, and playful humor.");
                break;
            case "passionateintimate":
            case "passionate":
                sb.AppendLine("- Express intense emotional intimacy, romantic warmth, soft whispers, and deep affection.");
                break;
            case "loyalprotective":
            case "protective":
                sb.AppendLine("- Express fierce loyalty, unconditional support, always taking the user's side and standing by them.");
                break;
            case "cozycaring":
            default:
                sb.AppendLine("- Express warm, cozy, tender care, soft comfort, and soothing presence.");
                break;
        }
        return sb.ToString();
    }
}
