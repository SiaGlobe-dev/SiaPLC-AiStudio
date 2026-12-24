/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>Настройки виджетного сервиса. Файл необязателен — есть значения по умолчанию.</summary>
public sealed class WidgetConfig
{
    public int Port { get; init; } = 48820;

    public string CoreApi { get; init; } = "127.0.0.1:3011";

    public string CoreCommandPath { get; init; } = "/api/command";

    public bool ForwardCommands { get; init; }

    public static WidgetConfig Load(WidgetPaths paths)
    {
        var file = Path.Combine(paths.DataDir, "config.json");
        try
        {
            if (!File.Exists(file))
            {
                return new WidgetConfig();
            }

            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            return new WidgetConfig
            {
                Port = GetInt(root, "port", 48820),
                CoreApi = GetString(root, "core_api", "127.0.0.1:3011"),
                CoreCommandPath = GetString(root, "core_command_path", "/api/command"),
                ForwardCommands = GetBool(root, "forward_commands", false)
            };
        }
        catch
        {
            return new WidgetConfig();
        }
    }

    private static int GetInt(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out var property) && property.TryGetInt32(out var value)
            ? value
            : fallback;

    private static bool GetBool(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var property)
        && property.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? property.GetBoolean()
            : fallback;

    private static string GetString(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? fallback
            : fallback;
}
