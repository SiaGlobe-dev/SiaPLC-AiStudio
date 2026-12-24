/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Secrets.json по выбранному в «Путях» месту: если выбрана папка — файл secrets.json
/// внутри неё, если выбран файл — он сам. Формат siaplc/studio/secrets/1.
/// Файл не создаётся, пока пользователь не нажал «Сохранить».
/// </summary>
public sealed class SecretsService : ISecretsService
{
    public const string FileFormat = "siaplc/studio/secrets/1";

    private static readonly (string Id, string Title, bool Secret)[] Defaults =
    {
        ("wifi.ap.password", "Пароль точки доступа (AP)", true),
        ("wifi.sta.ssid", "Сеть WiFi для подключения (SSID)", true),
        ("wifi.sta.password", "Пароль WiFi (STA)", true),
        ("mqtt.login", "Логин MQTT", false),
        ("mqtt.password", "Пароль MQTT", true),
        ("device.key", "Ключ устройства", true)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IStudioSettingsService _settings;

    public SecretsService(IStudioSettingsService settings)
    {
        _settings = settings;
        SecretsFile = ResolveFile(settings.Paths.SecretsPath);
    }

    public string SecretsFile { get; }

    public bool IsConfigured => SecretsFile.Length > 0;

    public bool Exists => IsConfigured && File.Exists(SecretsFile);

    public string LastError { get; private set; } = string.Empty;

    public IReadOnlyList<SecretEntry> Load()
    {
        LastError = string.Empty;

        if (!IsConfigured)
        {
            LastError = "место для секретов не выбрано";
            return DefaultEntries();
        }

        if (!File.Exists(SecretsFile))
        {
            return DefaultEntries();
        }

        try
        {
            var text = File.ReadAllText(SecretsFile, Encoding.UTF8);
            var dto = JsonSerializer.Deserialize<SecretsDto>(text, JsonOptions);
            if (dto is null)
            {
                LastError = "файл секретов пуст";
                return DefaultEntries();
            }

            if (!string.Equals(dto.Format, FileFormat, StringComparison.Ordinal))
            {
                LastError = "неизвестный формат файла секретов: " + dto.Format;
                return DefaultEntries();
            }

            var entries = new List<SecretEntry>();
            foreach (var item in dto.Entries ?? new List<EntryDto>())
            {
                if (string.IsNullOrWhiteSpace(item.Id))
                {
                    continue;
                }

                entries.Add(new SecretEntry
                {
                    Id = item.Id!,
                    Title = string.IsNullOrWhiteSpace(item.Title) ? item.Id! : item.Title!,
                    // Имя домашней сети — приватное, как пароль: в старых файлах у него
                    // мог стоять secret=false, поэтому маску включаем принудительно.
                    IsSecret = item.Secret || item.Id!.Equals("wifi.sta.ssid", StringComparison.OrdinalIgnoreCase),
                    Value = item.Value ?? string.Empty
                });
            }

            // Новые штатные записи добавляем, даже если файл старый.
            foreach (var (id, title, secret) in Defaults)
            {
                if (entries.All(entry => !entry.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
                {
                    entries.Add(new SecretEntry { Id = id, Title = title, IsSecret = secret });
                }
            }

            return entries;
        }
        catch (Exception exception)
        {
            LastError = "секреты не прочитаны: " + exception.Message;
            return DefaultEntries();
        }
    }

    public bool Save(IReadOnlyList<SecretEntry> entries)
    {
        LastError = string.Empty;

        if (!IsConfigured)
        {
            LastError = "место для секретов не выбрано";
            return false;
        }

        var dto = new SecretsDto
        {
            Format = FileFormat,
            Entries = entries
                .Select(entry => new EntryDto
                {
                    Id = entry.Id,
                    Title = entry.Title,
                    Secret = entry.IsSecret,
                    Value = entry.Value
                })
                .ToList()
        };

        try
        {
            var directory = Path.GetDirectoryName(SecretsFile);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var text = JsonSerializer.Serialize(dto, JsonOptions);
            var temp = SecretsFile + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, SecretsFile, overwrite: true);
            return true;
        }
        catch (Exception exception)
        {
            LastError = "секреты не сохранены: " + exception.Message;
            return false;
        }
    }

    private static string ResolveFile(string? secretsPath)
    {
        if (string.IsNullOrWhiteSpace(secretsPath))
        {
            return string.Empty;
        }

        var value = secretsPath.Trim();
        return value.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? value
            : Path.Combine(value, "secrets.json");
    }

    private static IReadOnlyList<SecretEntry> DefaultEntries() =>
        Defaults.Select(item => new SecretEntry
        {
            Id = item.Id,
            Title = item.Title,
            IsSecret = item.Secret
        }).ToList();

    private sealed class SecretsDto
    {
        [JsonPropertyName("format")]
        public string Format { get; set; } = string.Empty;

        [JsonPropertyName("entries")]
        public List<EntryDto>? Entries { get; set; }
    }

    private sealed class EntryDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("secret")]
        public bool Secret { get; set; }

        [JsonPropertyName("value")]
        public string? Value { get; set; }
    }
}
