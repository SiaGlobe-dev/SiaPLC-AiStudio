/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Значения из вкладки «Секреты» студии (local.json → paths.secrets → secrets.json).
/// Нужны только для проверки утечек: в файлы проекта они попадать не должны.
/// </summary>
public static class SecretsInventory
{
    private static readonly HashSet<string> SensitiveIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "wifi.sta.ssid",
        "wifi.sta.password"
    };

    /// <summary>Пары id → значение (только непустые, только чувствительные ids).</summary>
    public static IReadOnlyDictionary<string, string> Values()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var settingsFile = FindSettingsFile();
            if (settingsFile is null)
            {
                return result;
            }

            var settings = JsonNode.Parse(File.ReadAllText(settingsFile, Encoding.UTF8));
            var secretsPath = Text(settings?["paths"], "secrets");
            if (secretsPath.Length == 0)
            {
                return result;
            }

            var file = secretsPath;
            if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                file = Path.Combine(file, "secrets.json");
            }

            if (!File.Exists(file))
            {
                return result;
            }

            if (JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8))?["entries"] is not JsonArray entries)
            {
                return result;
            }

            foreach (var entry in entries)
            {
                var id = Text(entry, "id");
                var value = Text(entry, "value");
                if (id.Length > 0 && value.Length >= 5 && SensitiveIds.Contains(id))
                {
                    result[id] = value.Trim();
                }
            }
        }
        catch
        {
            // секреты недоступны — проверять нечего
        }

        return result;
    }

    private static string? FindSettingsFile()
    {
        var candidate = Path.Combine(AppContext.BaseDirectory, "local.json");
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SiaGlobe", "SiaPLC-AiStudio", "local.json");
        return File.Exists(fallback) ? fallback : null;
    }

    private static string Text(JsonNode? node, string name) =>
        node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) && value is not null
            ? (value.GetValue<string>() ?? string.Empty)
            : string.Empty;
}
