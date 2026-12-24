/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Настройки студии в local.json: пути к паспортам, виджетам и секретам.
/// Собственной папки проектов у Аудита нет — проекты принадлежат SiaPLC-FBD-Mini.
/// Файл лежит рядом с exe; если папка недоступна для записи — в профиле пользователя.
/// Пустой файл/нет файла = ни один путь не выбран (студия пустая).
/// </summary>
public sealed class StudioSettingsService : IStudioSettingsService
{
    private const string Format = "siaplc/studio/settings/1";
    private const string FileName = "local.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public StudioSettingsService()
        : this(null)
    {
    }

    public StudioSettingsService(string? settingsFile)
    {
        SettingsFile = string.IsNullOrWhiteSpace(settingsFile) ? ResolveFile() : settingsFile!;
    }

    public StudioPaths Paths { get; private set; } = StudioPaths.Empty;

    public string SettingsFile { get; }

    public string LastError { get; private set; } = string.Empty;

    public void Load()
    {
        LastError = string.Empty;
        Paths = StudioPaths.Empty;

        try
        {
            if (!File.Exists(SettingsFile))
            {
                return;
            }

            var text = File.ReadAllText(SettingsFile, Encoding.UTF8);
            var dto = JsonSerializer.Deserialize<SettingsDto>(text, JsonOptions);
            if (dto is null)
            {
                LastError = "файл настроек пуст";
                return;
            }

            if (!string.Equals(dto.Format, Format, StringComparison.Ordinal))
            {
                LastError = "неизвестный формат настроек: " + dto.Format;
                return;
            }

            Paths = new StudioPaths
            {
                PassportsDirectory = Clean(dto.Paths?.Passports),
                WidgetsDirectory = Clean(dto.Paths?.Widgets),
                SecretsPath = Clean(dto.Paths?.Secrets)
            };
        }
        catch (Exception exception)
        {
            LastError = "настройки не прочитаны: " + exception.Message;
            Paths = StudioPaths.Empty;
        }
    }

    public bool Save(StudioPaths paths)
    {
        LastError = string.Empty;

        var dto = new SettingsDto
        {
            Format = Format,
            Paths = new PathsDto
            {
                Passports = Clean(paths.PassportsDirectory),
                Widgets = Clean(paths.WidgetsDirectory),
                Secrets = Clean(paths.SecretsPath)
            }
        };

        try
        {
            var directory = Path.GetDirectoryName(SettingsFile);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var text = JsonSerializer.Serialize(dto, JsonOptions);
            var temp = SettingsFile + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, SettingsFile, overwrite: true);

            Paths = new StudioPaths
            {
                PassportsDirectory = dto.Paths.Passports ?? string.Empty,
                WidgetsDirectory = dto.Paths.Widgets ?? string.Empty,
                SecretsPath = dto.Paths.Secrets ?? string.Empty
            };
            return true;
        }
        catch (Exception exception)
        {
            LastError = "настройки не сохранены: " + exception.Message;
            return false;
        }
    }

    private static string Clean(string? value) =>
        value is null ? string.Empty : value.Trim();

    /// <summary>local.json рядом с exe; не пишется — в профиле пользователя.</summary>
    private static string ResolveFile()
    {
        var besideExe = Path.Combine(AppContext.BaseDirectory, FileName);
        if (CanWrite(AppContext.BaseDirectory))
        {
            return besideExe;
        }

        return Path.Combine(AppPaths.LocalDataRoot(), FileName);
    }

    private static bool CanWrite(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, ".local-probe");
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed class SettingsDto
    {
        [JsonPropertyName("format")]
        public string Format { get; set; } = string.Empty;

        [JsonPropertyName("paths")]
        public PathsDto? Paths { get; set; }
    }

    private sealed class PathsDto
    {
        [JsonPropertyName("passports")]
        public string? Passports { get; set; }

        [JsonPropertyName("widgets")]
        public string? Widgets { get; set; }

        [JsonPropertyName("secrets")]
        public string? Secrets { get; set; }

    }
}
