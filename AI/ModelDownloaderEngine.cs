using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SanctuaryServer.AI;

public static class ModelDownloaderEngine
{
    private static readonly HttpClient _httpClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5
    })
    {
        Timeout = TimeSpan.FromHours(2)
    };

    private static readonly Regex SafeNameRegex = new(@"[^a-zA-Z0-9._\-]", RegexOptions.Compiled);

    public static async Task<(bool success, string? savedPath, string? error)> DownloadLoraAsync(string url, string? customName = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url))
                return (false, null, "URL is required.");

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return (false, null, "Only HTTPS download URLs are permitted.");
            }

            var (hostAllowed, hostReason) = await ValidatePublicHostAsync(uri.Host);
            if (!hostAllowed)
                return (false, null, hostReason);

            var loraDir = Path.GetFullPath(LoraRegistry.GetPrimaryLoraDirectory());
            Directory.CreateDirectory(loraDir);

            var rawName = !string.IsNullOrWhiteSpace(customName)
                ? Path.GetFileName(customName.Trim())
                : Path.GetFileName(uri.LocalPath);

            var fileName = SafeNameRegex.Replace(rawName ?? "", "_").Trim('.', '_');
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length < 3 || fileName.Contains(".."))
                fileName = $"lora_{Guid.NewGuid().ToString("N")[..8]}";

            if (!fileName.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase) &&
                !fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            {
                fileName += ".safetensors";
            }

            var destPath = Path.GetFullPath(Path.Combine(loraDir, fileName));
            var dirPrefix = loraDir.EndsWith(Path.DirectorySeparatorChar) ? loraDir : loraDir + Path.DirectorySeparatorChar;
            if (!destPath.StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
                return (false, null, "Invalid target filename.");

            using var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var tempPath = destPath + ".part";
            await using (var stream = await response.Content.ReadAsStreamAsync())
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                await stream.CopyToAsync(fileStream);
            }

            File.Move(tempPath, destPath, overwrite: true);
            return (true, destPath, null);
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    public static async Task<(bool Allowed, string Reason)> ValidatePublicHostAsync(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
            return (false, "Missing host.");

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Blocked private/local host for download security.");
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host);
            if (addresses.Length == 0)
                return (false, "Host did not resolve.");

            foreach (var ip in addresses)
            {
                if (IsPrivateOrLoopback(ip))
                    return (false, $"Blocked non-public IP address ({ip}) for download security.");
            }
            return (true, "OK");
        }
        catch
        {
            return (false, "Unable to resolve download host.");
        }
    }

    public static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10) return true; // 10.0.0.0/8
            if (b[0] == 127) return true; // 127.0.0.0/8
            if (b[0] == 169 && b[1] == 254) return true; // link-local / cloud metadata
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true; // 172.16.0.0/12
            if (b[0] == 192 && b[1] == 168) return true; // 192.168.0.0/16
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // CGNAT / Mesh VPN
            if (b[0] == 0) return true;
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return true;
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return true; // fc00::/7 ULA
        }

        return false;
    }
}
