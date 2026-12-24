/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SiaPLC.AiStudio.Inspector;

public sealed class DeviceSizes
{
    public int[] Tablet { get; set; } = { 1024, 700 };

    public int[] Phone { get; set; } = { 390, 844 };
}

/// <summary>
/// Рабочие настройки инспектора: %LOCALAPPDATA%\SiaWidgetInspector\settings.json.
/// Читается при старте, пишется атомарно (temp + rename). Битый JSON не роняет
/// программу: файл переименовывается в settings.json.broken и создаётся заново.
/// </summary>
public sealed class InspectorSettings
{
    public string Root { get; set; } = string.Empty;

    /// <summary>
    /// true — папку выбирали руками (её помним); false — действует папка
    /// по умолчанию, <exe>\widgets. Старые settings.json поля не имеют — значит false.
    /// </summary>
    public bool RootManual { get; set; }

    public List<string> RecentRoots { get; set; } = new();

    public int Cell { get; set; } = 43;

    /// <summary>0 — порт берётся из config.json рядом с EXE.</summary>
    public int Port { get; set; }

    public string Token { get; set; } = string.Empty;

    public bool Watch { get; set; } = true;

    public Dictionary<string, double> Thresholds { get; set; } = new()
    {
        ["R01.whiteShare"] = 0.20,
        ["R02.inkShare"] = 0.15,
        ["R07.minFontPx"] = 9,
        ["R07.minContrast"] = 3.0
    };

    /// <summary>Пусто — включены все правила R01–R11 и P01–P06.</summary>
    public List<string> EnabledRules { get; set; } = new();

    public DeviceSizes Device { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static string FilePath() => Path.Combine(AppPaths.LocalDataRoot(), "settings.json");

    /// <summary>
    /// Настройки живут в двух местах и всегда синхронизируются: рядом с exe
    /// (data\settings.json — работает при любом способе запуска, в т.ч. из SiaPublish)
    /// и в профиле пользователя (%LOCALAPPDATA%\SiaWidgetInspector\settings.json).
    /// Читаются оба, побеждает более свежий корень; пишутся оба.
    /// </summary>
    private static IEnumerable<string> AllPaths()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "data", "settings.json");
        yield return FilePath();

        // Явный путь в профиле пользователя: при «служебном» запуске
        // LocalDataRoot падает в data\ — и профиль не обновлялся бы никогда.
        string profilePath;
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                profilePath = Path.Combine(local, "SiaWidgetInspector", "settings.json");
            }
            else
            {
                profilePath = ProfileFromEnvironment();
            }
        }
        catch
        {
            profilePath = ProfileFromEnvironment();
        }

        if (profilePath.Length > 0)
        {
            yield return profilePath;
        }
    }

    /// <summary>Запасной путь профиля, когда GetFolderPath не отвечает (служба).</summary>
    private static string ProfileFromEnvironment()
    {
        try
        {
            var profile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrWhiteSpace(profile)
                && !profile.Contains("systemprofile", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(profile, "AppData", "Local", "SiaWidgetInspector", "settings.json");
            }
        }
        catch
        {
            // профиль недоступен
        }

        return string.Empty;
    }

    /// <summary>Папка виджетов по умолчанию — там, где программа: &lt;exe&gt;\widgets.</summary>
    public static string DefaultWidgetsRoot()
    {
        var local = Path.Combine(AppContext.BaseDirectory, "widgets");
        return Directory.Exists(local) ? local : string.Empty;
    }

    public static InspectorSettings Load()
    {
        // Читаем по порядку: сначала settings.json рядом с программой (хозяин),
        // затем профиль. Первый целый файл и побеждает: «самый свежий корень»
        // из чужого профиля больше не подменяет папку программы.
        foreach (var file in AllPaths())
        {
            try
            {
                if (!File.Exists(file))
                {
                    continue;
                }

                var parsed = JsonSerializer.Deserialize<InspectorSettings>(File.ReadAllText(file), JsonOptions);
                if (parsed is null)
                {
                    continue;
                }

                parsed.MarkSource(file);
                parsed.NormalizeRoot();
                parsed.Save();
                return parsed;
            }
            catch (Exception ex)
            {
                try
                {
                    File.Move(file, file + ".broken", overwrite: true);
                    Program.Log("настройки: битый JSON → " + file + ".broken (" + ex.Message + ")");
                }
                catch
                {
                    // файл не двигается — не страшно
                }
            }
        }

        var fresh = new InspectorSettings();
        fresh.NormalizeRoot();
        fresh.Save();
        return fresh;
    }

    /// <summary>
    /// Папка по умолчанию — папка программы. Пропавшую папку (или чужой путь,
    /// приехавший вместе с профилем) заменяем ею; ручной выбор не трогаем.
    /// </summary>
    private void NormalizeRoot()
    {
        if (!string.IsNullOrWhiteSpace(Root) && Directory.Exists(Root))
        {
            return;
        }

        var fallback = DefaultWidgetsRoot();
        if (fallback.Length > 0)
        {
            Root = fallback;
            RootManual = false;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    internal string SourcePath { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonIgnore]
    internal DateTime LastWrite { get; set; } = DateTime.MinValue;

    private void MarkSource(string file)
    {
        SourcePath = file;
        try
        {
            LastWrite = File.GetLastWriteTimeUtc(file);
        }
        catch
        {
            LastWrite = DateTime.MinValue;
        }
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(this, JsonOptions);
        var writtenAny = false;
        foreach (var file in AllPaths())
        {
            try
            {
                var folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                var temp = file + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, file, overwrite: true);
                writtenAny = true;
            }
            catch (Exception ex)
            {
                Program.Log("настройки (" + file + "): " + ex.Message);
            }
        }

        if (!writtenAny)
        {
            Program.Log("настройки: не удалось записать ни в одно место");
        }
    }

    /// <summary>Последний выбранный корень — в начало списка недавних (до 10).</summary>
    public void RememberRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        Root = root;
        RootManual = true;
        RecentRoots.RemoveAll(existing =>
            existing.Equals(root, StringComparison.OrdinalIgnoreCase));
        RecentRoots.Insert(0, root);
        if (RecentRoots.Count > 10)
        {
            RecentRoots.RemoveRange(10, RecentRoots.Count - 10);
        }

        Save();
    }

    public double Threshold(string key, double fallback) =>
        Thresholds.TryGetValue(key, out var value) ? value : fallback;

    public bool IsRuleEnabled(string ruleId) =>
        EnabledRules.Count == 0 || EnabledRules.Contains(ruleId, StringComparer.OrdinalIgnoreCase);
}
