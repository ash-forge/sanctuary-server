using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Mvc;

namespace SanctuaryServer.Controllers;

[ApiController]
[Route("api/network")]
public class NetworkController : ControllerBase
{
    [HttpGet("info")]
    public IActionResult GetNetworkInfo()
    {
        var localIps = new List<string>();
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                {
                    localIps.Add($"http://{ip}:5200");
                }
            }
        }
        catch { }

        if (localIps.Count == 0) localIps.Add("http://192.168.1.X:5200");

        return Ok(new
        {
            ok = true,
            serverPort = 5200,
            emulatorAlias = "http://10.0.2.2:5200",
            localWifiUrls = localIps,
            recommendedUrl = localIps.Count > 0 ? localIps[0] : "http://10.0.2.2:5200",
            instructions = "Enter one of these URLs into your Sanctuary Android App settings or scan QR code to connect over Wi-Fi."
        });
    }
}
