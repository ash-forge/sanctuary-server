using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SanctuaryServer.AI;
using SanctuaryServer.Data;

var builder = WebApplication.CreateBuilder(args);

var host = builder.Configuration.GetValue<string>("Sanctuary:ServerHost", "0.0.0.0");
var port = builder.Configuration.GetValue<int>("Sanctuary:ServerPort", 5200);
builder.WebHost.UseUrls($"http://{host}:{port}");

builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<LocalInferenceEngine>();
builder.Services.AddSingleton<SdImageGenerator>();
builder.Services.AddSingleton<SdSidecarManager>();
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
Console.WriteLine("  Web UI: http://localhost:5200");
Console.WriteLine("  100% Offline & Self-Hosted Privacy Engine");
Console.WriteLine("=================================================");

app.Run("http://0.0.0.0:5200");
