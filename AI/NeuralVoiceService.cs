using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public class NeuralVoiceService
{
    private readonly string _pythonExe = @"C:\Users\admin\AppData\Local\Python\bin\python.exe";
    private readonly string _synthScript;
    private readonly string _uploadsDir;

    public NeuralVoiceService()
    {
        _uploadsDir = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads");
        if (!Directory.Exists(_uploadsDir))
        {
            Directory.CreateDirectory(_uploadsDir);
        }
        _synthScript = Path.Combine(Directory.GetCurrentDirectory(), "AI", "synth_voice.py");
    }

    public string MapCompanionVoice(string? voiceId, string? cardId)
    {
        if (!string.IsNullOrWhiteSpace(voiceId))
        {
            var v = voiceId.ToLower();
            if (v.Contains("bella") || v.Contains("playful") || v.Contains("tomboy")) return "af_bella";
            if (v.Contains("nicole") || v.Contains("gentle") || v.Contains("soft")) return "af_nicole";
            if (v.Contains("sarah") || v.Contains("calm") || v.Contains("mature")) return "af_sarah";
            if (v.Contains("ava") || v.Contains("seductive") || v.Contains("succubus") || v.Contains("vampire")) return "en-US-AvaMultilingualNeural";
            if (v.Contains("emma") || v.Contains("sweet") || v.Contains("heart")) return "en-US-EmmaMultilingualNeural";
            if (v.Contains("sonia") || v.Contains("british") || v.Contains("noble")) return "en-GB-SoniaNeural";
            if (v.Contains("adam") || v.Contains("michael") || v.Contains("male")) return "am_adam";
            return voiceId;
        }

        if (!string.IsNullOrWhiteSpace(cardId))
        {
            var cid = cardId.ToLower();
            if (cid.Contains("twins") || cid.Contains("elysia") || cid.Contains("chloe")) return "en-US-EmmaMultilingualNeural";
            if (cid.Contains("riley") || cid.Contains("tomboy")) return "af_bella";
            if (cid.Contains("lilith") || cid.Contains("valeria") || cid.Contains("morrigan")) return "en-US-AvaMultilingualNeural";
            if (cid.Contains("elena") || cid.Contains("cynthia") || cid.Contains("astraea")) return "af_sarah";
            if (cid.Contains("selena") || cid.Contains("yuki")) return "af_nicole";
        }

        return "af_bella";
    }

    public async Task<string?> SynthesizeSpeechAsync(string text, string? voiceId = null, string? cardId = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var selectedVoice = MapCompanionVoice(voiceId, cardId);
        var ext = selectedVoice.StartsWith("af_") || selectedVoice.StartsWith("am_") || selectedVoice.StartsWith("bf_") || selectedVoice.StartsWith("bm_") ? "wav" : "mp3";
        var fileName = $"voice_{Guid.NewGuid():N}.{ext}";
        var outputPath = Path.Combine(_uploadsDir, fileName);

        // Escape double quotes and backslashes for command line arguments
        var safeText = text.Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");

        var psi = new ProcessStartInfo
        {
            FileName = _pythonExe,
            Arguments = $"\"{_synthScript}\" --voice \"{selectedVoice}\" --text \"{safeText}\" --output \"{outputPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                await proc.WaitForExitAsync();
                if (proc.ExitCode == 0 && File.Exists(outputPath))
                {
                    return $"/uploads/{fileName}";
                }
                else
                {
                    var err = await proc.StandardError.ReadToEndAsync();
                    Console.Error.WriteLine($"[neural-voice] Synthesis error: {err}");
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[neural-voice] Exception: {ex.Message}");
        }

        return null;
    }
}
