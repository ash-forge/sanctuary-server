using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public static class ModelDownloaderEngine
{
    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromHours(2) };

    public static async Task<(bool success, string? savedPath, string? error)> DownloadLoraAsync(string url, string? customName = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url)) return (false, null, "URL is required");

            var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var loraDir = Path.Combine(userHome, "stable-diffusion-cpp", "models", "lora-models");
            Directory.CreateDirectory(loraDir);

            var fileName = !string.IsNullOrWhiteSpace(customName) ? customName.Trim() : Path.GetFileName(new Uri(url).LocalPath);
            if (string.IsNullOrWhiteSpace(fileName) || fileName == "/" || fileName.Length < 3)
            {
                fileName = $"lora_{Guid.NewGuid():N}[..8]";
            }

            if (!fileName.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase) && !fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".safetensors";
            }

            var destPath = Path.Combine(loraDir, fileName);

            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            using var stream = await response.Content.ReadAsStreamAsync();
            using var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

            await stream.CopyToAsync(fileStream);

            return (true, destPath, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }
}
