using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

public record NetworkAdapterInfo(string InterfaceName, string IpAddress, string Type, string FullUrl);

[ApiController]
[Route("api/network")]
public class NetworkController : ControllerBase
{
    [HttpGet("info")]
    public IActionResult GetNetworkInfo()
    {
        var adapters = new List<NetworkAdapterInfo>();
        var localIps = new List<string>();

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;

                var props = ni.GetIPProperties();
                foreach (var ip in props.UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip.Address))
                    {
                        var ipStr = ip.Address.ToString();
                        var name = ni.Name.ToLower();
                        string type = "Local Wi-Fi / LAN";

                        // Detect Netbird, Tailscale & Mesh VPN Networks
                        if (name.Contains("netbird") || name.Contains("wt0"))
                        {
                            type = "Netbird Mesh VPN 🦅";
                        }
                        else if (ipStr.StartsWith("100.") || name.Contains("tailscale"))
                        {
                            type = "Tailscale Mesh VPN 🚀";
                        }
                        else if (ipStr.StartsWith("10.") || name.Contains("zerotier") || name.Contains("wireguard"))
                        {
                            type = "WireGuard / ZeroTier Mesh VPN 🔐";
                        }
                        else if (ipStr.StartsWith("172."))
                        {
                            type = "Private Mesh Network 🛡️";
                        }

                        var fullUrl = $"http://{ipStr}:5200";
                        adapters.Add(new NetworkAdapterInfo(ni.Name, ipStr, type, fullUrl));
                        localIps.Add(fullUrl);
                    }
                }
            }
        }
        catch { }

        if (localIps.Count == 0) localIps.Add("http://10.0.2.2:5200");

        return Ok(new
        {
            ok = true,
            serverPort = 5200,
            emulatorAlias = "http://10.0.2.2:5200",
            adapters = adapters,
            recommendedUrl = localIps.Count > 0 ? localIps[0] : "http://10.0.2.2:5200",
            instructions = "Connect your Android app via Wi-Fi, Netbird 🦅, or Tailscale/WireGuard Mesh VPN."
        });
    }
}
