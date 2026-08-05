using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SanctuaryServer.Models;

namespace SanctuaryServer.Cards;

public static class CardParser
{
    public static CharacterCard ParseJson(string jsonText)
    {
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;

        // Check if Tavern V2 format ("data" wrapper)
        var target = root.TryGetProperty("data", out var dataEl) ? dataEl : root;

        var card = new CharacterCard
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = GetString(target, "name", "Unnamed Companion"),
            Tagline = GetString(target, "creator_notes", GetString(target, "tagline", "")),
            Description = GetString(target, "description", ""),
            Personality = GetString(target, "personality", ""),
            Scenario = GetString(target, "scenario", ""),
            FirstMsg = GetString(target, "first_mes", GetString(target, "first_msg", ""))
        };

        return card;
    }

    public static CharacterCard ParsePng(byte[] pngBytes)
    {
        // Simple tEXt chunk extractor for Tavern PNG metadata
        var text = ExtractPngTextChunk(pngBytes);
        if (string.IsNullOrEmpty(text))
        {
            throw new InvalidOperationException("No Tavern character card metadata found in PNG.");
        }

        // Decode Base64 if needed
        try
        {
            var rawJson = Encoding.UTF8.GetString(Convert.FromBase64String(text));
            return ParseJson(rawJson);
        }
        catch
        {
            return ParseJson(text);
        }
    }

    private static string GetString(JsonElement el, string propertyName, string defaultValue)
    {
        if (el.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString() ?? defaultValue;
        }
        return defaultValue;
    }

    private static string ExtractPngTextChunk(byte[] bytes)
    {
        // Simple PNG tEXt reader scanning for "chara" keyword
        var keyword = Encoding.ASCII.GetBytes("chara");
        for (int i = 0; i < bytes.Length - keyword.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < keyword.Length; j++)
            {
                if (bytes[i + j] != keyword[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
            {
                int start = i + keyword.Length + 1; // skip keyword and null separator
                if (start < bytes.Length)
                {
                    int end = Array.IndexOf(bytes, (byte)0, start);
                    if (end < 0) end = Math.Min(start + 4096, bytes.Length);
                    return Encoding.UTF8.GetString(bytes, start, end - start);
                }
            }
        }
        return "";
    }
}
