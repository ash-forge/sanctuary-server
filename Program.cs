using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

var builder = WebApplication.CreateBuilder(args);

var hostStr = builder.Configuration.GetValue<string>("Sanctuary:ServerHost") ?? "127.0.0.1";
var port = builder.Configuration.GetValue<int>("Sanctuary:ServerPort", 5200);

builder.WebHost.ConfigureKestrel(options =>
{
    // 1. Always bind to localhost for desktop apps & local tools
    options.Listen(System.Net.IPAddress.Loopback, port);

    // 2. Bind to configured ServerHost (0.0.0.0, mesh IP, or custom LAN IP)
    if (hostStr == "0.0.0.0")
    {
        options.Listen(System.Net.IPAddress.Any, port);
    }
    else if (System.Net.IPAddress.TryParse(hostStr, out var configuredIp) && !configuredIp.Equals(System.Net.IPAddress.Loopback))
    {
        try
        {
            options.Listen(configuredIp, port);
            Console.WriteLine($"[Security] Bound to configured network interface: {configuredIp}:{port}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Security Warning] Could not bind to {configuredIp}: {ex.Message}");
        }
    }
});

builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<LocalInferenceEngine>();
builder.Services.AddSingleton<SdImageGenerator>();
builder.Services.AddSingleton<SdSidecarManager>();
builder.Services.AddSingleton<NeuralVoiceService>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
    });
});
builder.Services.AddControllers();

var app = builder.Build();

app.UseCors();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();

var ai = app.Services.GetRequiredService<LocalInferenceEngine>();
await ai.StartAsync();

var sdSidecar = app.Services.GetRequiredService<SdSidecarManager>();
await sdSidecar.StartAsync();

app.Lifetime.ApplicationStopping.Register(() =>
{
    ai.Stop();
    sdSidecar.Stop();
});

Console.WriteLine("=================================================");
Console.WriteLine("  🏛️ PROJECT SANCTUARY SERVER - ONLINE");
Console.WriteLine($"  Web UI: http://{hostStr}:{port}");
Console.WriteLine("  100% Offline & Self-Hosted Privacy Engine");
Console.WriteLine("=================================================");

app.Run();
