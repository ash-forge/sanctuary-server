using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SanctuaryServer.AI;
using SanctuaryServer.Chat;
using SanctuaryServer.Data;
using SanctuaryServer.Security;

var openBrowser = args.Any(a => a.Equals("--open", StringComparison.OrdinalIgnoreCase));
var filteredArgs = args.Where(a => !a.Equals("--open", StringComparison.OrdinalIgnoreCase)).ToArray();

var baseDir = AppContext.BaseDirectory;
var cwdIsProject = File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "sanctuary-server.csproj"));
var publishedWwwRoot = Path.Combine(baseDir, "wwwroot");
var publishedIndex = Path.Combine(publishedWwwRoot, "index.html");
var webOptions = (!cwdIsProject && File.Exists(publishedIndex))
    ? new WebApplicationOptions
    {
        Args = filteredArgs,
        ContentRootPath = baseDir,
        WebRootPath = publishedWwwRoot
    }
    : new WebApplicationOptions { Args = filteredArgs };

var builder = WebApplication.CreateBuilder(webOptions);

var hostStr = builder.Configuration.GetValue<string>("Sanctuary:ServerHost") ?? "127.0.0.1";
var port = builder.Configuration.GetValue<int>("Sanctuary:ServerPort", 5200);
var envUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");

if (string.IsNullOrWhiteSpace(envUrls))
{
    builder.WebHost.ConfigureKestrel(options =>
    {
        // 1. Always bind to localhost for desktop apps & local tools
        options.Listen(IPAddress.Loopback, port);

        // 2. Bind to configured ServerHost (0.0.0.0, mesh IP, or custom LAN IP)
        if (hostStr == "0.0.0.0")
        {
            options.Listen(IPAddress.Any, port);
        }
        else if (IPAddress.TryParse(hostStr, out var configuredIp) && !configuredIp.Equals(IPAddress.Loopback))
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
}

builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<VaultSecurityService>();
builder.Services.AddSingleton<LocalInferenceEngine>();
builder.Services.AddSingleton<SdSidecarManager>();
builder.Services.AddSingleton<SdImageGenerator>();
builder.Services.AddSingleton<AsyncSceneRenderer>();
builder.Services.AddSingleton<InflightGenerationTracker>();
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

// Zero-telemetry privacy & hardening headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "geolocation=(), camera=(), interest-cohort=()";
    context.Response.Headers["X-Sanctuary-Privacy"] = "100%-local-zero-telemetry";
    await next();
});

app.UseCors();

// Enforce Privacy Vault PIN lock across API routes & private /uploads/ media
app.Use(async (context, next) =>
{
    var vault = context.RequestServices.GetRequiredService<VaultSecurityService>();
    if (vault.IsLocked)
    {
        var path = context.Request.Path.Value ?? "";
        var isAllowedWhileLocked =
            path.StartsWith("/api/vault", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/health", StringComparison.OrdinalIgnoreCase);

        var isProtectedPath =
            path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase);

        if (isProtectedPath && !isAllowedWhileLocked)
        {
            context.Response.StatusCode = StatusCodes.Status423Locked;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                ok = false,
                isLocked = true,
                error = "Sanctuary Privacy Vault is locked. Unlock with your PIN to access private chats and media."
            }));
            return;
        }
    }

    await next();
});

var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".apk"] = "application/vnd.android.package-archive";
contentTypes.Mappings[".glb"] = "model/gltf-binary";
contentTypes.Mappings[".vrm"] = "model/gltf-binary";

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypes });

app.MapControllers();

var ai = app.Services.GetRequiredService<LocalInferenceEngine>();
await ai.StartAsync();

var sdSidecar = app.Services.GetRequiredService<SdSidecarManager>();
await sdSidecar.StartAsync();

var neuralVoice = app.Services.GetRequiredService<NeuralVoiceService>();
await neuralVoice.StartAsync();

app.Lifetime.ApplicationStopping.Register(() =>
{
    ai.Stop();
    sdSidecar.Stop();
    neuralVoice.StopManagedHavenVoice();
});

Console.WriteLine("=================================================");
Console.WriteLine("  🏛️ PROJECT SANCTUARY SERVER v2.1.0 - ONLINE");
Console.WriteLine($"  Web UI: http://{hostStr}:{port}");
Console.WriteLine("  100% Local & Unrestricted — Zero Cloud Telemetry");
Console.WriteLine("=================================================");

if (openBrowser)
{
    var launchUrl = $"http://127.0.0.1:{port}";
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            Process.Start(new ProcessStartInfo(launchUrl) { UseShellExecute = true });
        }
        catch { /* headless environment without browser handler */ }
    });
}

app.Run();
