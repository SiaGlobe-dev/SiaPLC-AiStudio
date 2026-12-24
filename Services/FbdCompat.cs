/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaPLC.FbdMini.Services;

/// <summary>
/// Адаптер для связанных файлов нового стандарта FBD-Mini: их журнал и константы
/// направлены в собственную программу SiaPLC-AiStudio, а не в FBD.
/// </summary>
public static class Log
{
    public static void Write(string message)
    {
        try
        {
            global::SiaPLC.AiStudio.Program.Log(message);
        }
        catch
        {
            // журнал не должен ронять программу
        }
    }
}

/// <summary>Данные SiaPLC-AiStudio для общих ThemeManager и SettingsWindow.</summary>
public static class AppConfig
{
    public const string ProgramId = "SiaPLC-AiStudio";
    public const string ProgramName = "SiaPLC-AiStudio";
    public const string WebHostName = "aistudio.local";
    public const string SiteUrl = "https://siaplc.ru";
    public const string AuthorUrl = "https://vk.ru/siaplc";
    public const string DefaultThemeId = "qubit-11";

    /// <summary>Версия — из метаданных своего exe (AppInfo), не из config.json.</summary>
    public static string Version => global::SiaPLC.AiStudio.AppInfo.Version;

    public static string ReadTheme(string baseDir)
    {
        try
        {
            var path = Path.Combine(baseDir, "config.json");
            if (File.Exists(path)
                && JsonNode.Parse(File.ReadAllText(path)) is JsonObject config
                && config["theme"] is JsonValue value
                && value.TryGetValue<string>(out var theme)
                && !string.IsNullOrWhiteSpace(theme))
            {
                return theme.Trim();
            }
        }
        catch
        {
            // битый или старый конфиг — тема по умолчанию
        }

        return DefaultThemeId;
    }

    /// <summary>Запомнить тему в config.json, не теряя порт и остальные рабочие ключи.</summary>
    public static void SaveTheme(string id)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "config.json");
            JsonObject config = File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject()
                : new JsonObject();
            config["theme"] = id;
            File.WriteAllText(
                path,
                config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }
        catch (Exception error)
        {
            Log.Write("тема не сохранена в config.json: " + error.Message);
        }
    }
}
