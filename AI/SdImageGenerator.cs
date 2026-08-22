using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;

namespace SanctuaryServer.AI;

public class SdImageGenerator
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(600) };
    private readonly IWebHostEnvironment _env;

    public string Host { get; }
    public int SdPort { get; }

    public SdImageGenerator(IWebHostEnvironment env, Microsoft.Extensions.Configuration.IConfiguration config)
    {
        _env = env;
        Host = config.GetValue<string>("Sanctuary:SdServerHost") 
            ?? config.GetValue<string>("Sanctuary:ServerHost") 
            ?? "127.0.0.1";
        SdPort = config.GetValue<int>("Sanctuary:SdServerPort", 7860);
    }

    private async Task<string> GetActiveHostAsync()
    {
        var hosts = new[] { Host, "127.0.0.1" };
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(1500);
                var resp = await _http.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode) return h;
            }
            catch { }
        }
        return Host;
    }

    public async Task<bool> IsSdAvailableAsync()
    {
        var hosts = new[] { Host, "127.0.0.1" };
        foreach (var h in hosts)
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(2500);
                var resp = await _http.GetAsync($"http://{h}:{SdPort}/sdapi/v1/sd-models", cts.Token);
                if (resp.IsSuccessStatusCode) return true;
            }
            catch { }
        }
        return false;
    }

    public async Task<(string? url, string? error)> GenerateImageAsync(string prompt, string negativePrompt = "", int width = 512, int height = 768)
    {
        var activeHost = await GetActiveHostAsync();
        var url = $"http://{activeHost}:{SdPort}/sdapi/v1/txt2img";
        var positiveEnhancers = "raw photo, 8k uhd, dslr, high quality, film grain, Fujifilm XT3, candid selfie, natural lighting, realistic skin texture, soft shadows, sharp focus, masterpiece";
        var defaultNegatives = "(deformed, distorted, disfigured:1.3), poorly drawn, bad anatomy, wrong anatomy, extra limb, missing limb, floating limbs, (mutated hands and fingers:1.4), disconnected limbs, mutation, mutated, ugly, disgusting, blurry, amputation, watermark, signature, text, cartoon, 3d, cgi, render, illustration";

        var enrichedPrompt = LoraRegistry.AutoInjectLoras(prompt);

        var payload = new
        {
            prompt = $"{enrichedPrompt}, {positiveEnhancers}",
            negative_prompt = string.IsNullOrEmpty(negativePrompt) ? defaultNegatives : $"{negativePrompt}, {defaultNegatives}",
            steps = 6,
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
                    
                    // Save to WebHostEnvironment WebRootPath (source root) AND AppContext.BaseDirectory
                    var rootDir = !string.IsNullOrEmpty(_env.WebRootPath) ? _env.WebRootPath : Path.Combine(_env.ContentRootPath, "wwwroot");
                    var uploadsDir1 = Path.Combine(rootDir, "uploads");
                    var uploadsDir2 = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");

                    Directory.CreateDirectory(uploadsDir1);
                    Directory.CreateDirectory(uploadsDir2);

                    var filePath1 = Path.Combine(uploadsDir1, fileName);
                    var filePath2 = Path.Combine(uploadsDir2, fileName);

                    await File.WriteAllBytesAsync(filePath1, imgBytes);
                    if (filePath1 != filePath2)
                    {
                        await File.WriteAllBytesAsync(filePath2, imgBytes);
                    }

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
