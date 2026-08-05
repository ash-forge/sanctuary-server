using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public class SdImageGenerator
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(180) };
    public int SdPort { get; } = 7860;

    public async Task<bool> IsSdAvailableAsync()
    {
        try
        {
            using var cts = new System.Threading.CancellationTokenSource(2500);
            var resp = await _http.GetAsync($"http://127.0.0.1:{SdPort}/sdapi/v1/sd-models", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public async Task<(string? url, string? error)> GenerateImageAsync(string prompt, string negativePrompt = "", int width = 512, int height = 512)
    {
        var url = $"http://127.0.0.1:{SdPort}/sdapi/v1/txt2img";
        var payload = new
        {
            prompt = prompt + ", masterpiece, best quality, highly detailed, realistic 8k photo",
            negative_prompt = string.IsNullOrEmpty(negativePrompt) ? "worst quality, low quality, distorted, bad anatomy, deformed" : negativePrompt,
            steps = 4,
            width,
            height,
            cfg_scale = 2.0
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        try
        {
            using var resp = await _http.PostAsync(url, content);
            if (!resp.IsSuccessStatusCode)
            {
                var errBody = await resp.Content.ReadAsStringAsync();
                return (null, $"sd-server returned HTTP {resp.StatusCode}: {errBody}");
            }

            var resStr = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(resStr);
            var images = doc.RootElement.GetProperty("images");
            if (images.GetArrayLength() > 0)
            {
                var base64Str = images[0].GetString();
                if (!string.IsNullOrEmpty(base64Str))
                {
                    var imgBytes = Convert.FromBase64String(base64Str);
                    var fileName = $"sanctuary_gen_{Guid.NewGuid().ToString("N")[..8]}.png";
                    var uploadsDir = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");
                    Directory.CreateDirectory(uploadsDir);
                    var filePath = Path.Combine(uploadsDir, fileName);

                    await File.WriteAllBytesAsync(filePath, imgBytes);
                    return ($"/uploads/{fileName}", null);
                }
            }
            return (null, "No image payload in response.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[sanctuary-sd] Failed to generate image: {ex.Message}");
            return (null, ex.Message);
        }
    }
}
