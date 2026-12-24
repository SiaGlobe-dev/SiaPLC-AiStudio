/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Живые JSON-данные проекта: программы, группы, очередь, настройки устройства.
/// Источник на этапе отладки — папка SiaPLC-AiStudio-TemplateBuilder\Templates\projects\&lt;case&gt;,
/// запасной — папка проекта студии. Набор файлов у каждого проекта свой (1…N), поэтому
/// генератор, демо-сервер и панель работают по списку IR `templates.files` или по всем *.json папки,
/// а тип файла определяется его полем `format`, а не именем.
/// </summary>
public static class ExternalJsonService
{
    public const string BuilderProgramName = "SiaPLC-AiStudio-TemplateBuilder";

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Папка с живыми JSON проекта (пусто — файлов нет).</summary>
    public static string ResolveSourceDirectory(string caseId)
    {
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return string.Empty;
        }

        foreach (var candidate in Candidates(caseId))
        {
            if (Directory.Exists(candidate) && ListFiles(candidate).Count > 0)
            {
                return candidate;
            }
        }

        return string.Empty;
    }

    /// <summary>Сначала песочница TemplateBuilder, потом папка проекта студии.</summary>
    public static IReadOnlyList<string> Candidates(string caseId)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return list;
        }

        foreach (var builderRoot in BuilderRoots())
        {
            list.Add(Path.Combine(builderRoot, "Templates", "projects", caseId));
        }

        try
        {
            list.Add(Path.Combine(ProjectRegistry.ProjectsRoot, caseId));
        }
        catch
        {
            // нет реестра — останутся только кандидаты песочницы
        }

        return list;
    }

    private static IEnumerable<string> BuilderRoots()
    {
        string? projectsRoot = null;
        try
        {
            projectsRoot = Path.GetDirectoryName(ProjectRegistry.ProjectsRoot.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }
        catch
        {
            // ниже попробуем от папки программы
        }

        if (projectsRoot is not null)
        {
            var debugRoot = Path.GetDirectoryName(projectsRoot);
            if (debugRoot is not null)
            {
                var sibling = Path.Combine(debugRoot, BuilderProgramName);
                if (Directory.Exists(sibling))
                {
                    yield return sibling;
                }
            }
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 4 && dir is not null; i++, dir = dir.Parent)
        {
            var sibling = Path.Combine(dir.FullName, BuilderProgramName);
            if (Directory.Exists(sibling))
            {
                yield return sibling;
            }
        }
    }

    /// <summary>Имена JSON-файлов проекта (у каждого проекта свой набор).</summary>
    public static IReadOnlyList<string> ListFiles(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*.json")
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()!;
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>Статус и сводка по всем файлам проекта — для контрольной вкладки «JSON».</summary>
    public static JsonObject Status(string caseId)
    {
        var dir = ResolveSourceDirectory(caseId);
        var filesJson = new JsonArray();
        foreach (var name in ListFiles(dir))
        {
            filesJson.Add(Describe(Path.Combine(dir, name)));
        }

        return new JsonObject
        {
            ["ok"] = true,
            ["case"] = caseId,
            ["source"] = dir,
            ["sandbox"] = dir.Length > 0 && dir.Contains(BuilderProgramName, StringComparison.OrdinalIgnoreCase),
            ["files"] = filesJson
        };
    }

    private static JsonObject Describe(string path)
    {
        var info = new JsonObject
        {
            ["name"] = Path.GetFileName(path),
            ["path"] = path,
            ["exists"] = File.Exists(path)
        };

        if (!File.Exists(path))
        {
            return info;
        }

        try
        {
            var file = new FileInfo(path);
            var text = File.ReadAllText(path, Encoding.UTF8);
            info["bytes"] = file.Length;
            info["modified"] = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");

            if (JsonNode.Parse(text) is JsonObject root)
            {
                info["format"] = Text(root["format"]);
                info["schemaVersion"] = Number(root["schemaVersion"]);
                info["title"] = Text(root["name"]);
                info["devices"] = root["devices"] is JsonArray devices ? devices.Count : 0;

                var counts = new JsonObject();
                foreach (var key in new[] { "programs", "groups", "queue", "purgeProfiles", "settings", "fields", "steps" })
                {
                    var count = Count(root[key]);
                    if (count > 0)
                    {
                        counts[key] = count;
                    }
                }

                info["counts"] = counts;
            }
            else
            {
                info["error"] = "корень JSON — не объект";
            }
        }
        catch (Exception exception)
        {
            info["error"] = exception.Message;
        }

        return info;
    }

    /// <summary>Список живых JSON для GET /api/templates: имя, путь, размер, источник.</summary>
    public static JsonObject TemplatesIndex(string caseId)
    {
        var dir = ResolveSourceDirectory(caseId);
        var files = new JsonArray();
        foreach (var name in ListFiles(dir))
        {
            var path = Path.Combine(dir, name);
            var info = new FileInfo(path);
            files.Add(new JsonObject
            {
                ["name"] = name,
                ["path"] = "Demo-FS: " + path,
                ["fsPath"] = "LittleFS:/templates/" + name,
                ["bytes"] = info.Length,
                ["source"] = "Demo-FS",
                ["modified"] = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss")
            });
        }

        return new JsonObject
        {
            ["ok"] = true,
            ["case"] = caseId,
            ["source"] = "Demo-FS",
            ["folder"] = dir,
            ["files"] = files
        };
    }

    /// <summary>Путь, где искали файл: для честного сообщения «не найден».</summary>
    public static string BoardPath(string name) => "LittleFS:/templates/" + name;

    /// <summary>
    /// Выбор файлов по декларации IR: `templates.files`. Пусто — берём все *.json папки.
    /// Тип файла определяется его `format`, а не именем: у других проектов файлов 1 или 10.
    /// </summary>
    public static TemplateSelection SelectTemplates(string caseId, JsonNode? templatesBlock)
    {
        var dir = ResolveSourceDirectory(caseId);
        var declared = new List<string>();
        if (templatesBlock?["files"] is JsonArray declaredArray)
        {
            foreach (var node in declaredArray)
            {
                var name = Text(node);
                if (name.Length > 0 && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && !declared.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    declared.Add(name);
                }
            }
        }

        var available = ListFiles(dir);
        var selected = declared.Count > 0 ? declared : available.ToList();
        var missing = selected
            .Where(name => !available.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var formats = new List<string>();
        foreach (var name in selected)
        {
            if (missing.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var format = ReadFormat(Path.Combine(dir, name));
            formats.Add(name + " → " + (format.Length > 0 ? format : "(без format)"));
        }

        return new TemplateSelection(selected, missing, formats, dir);
    }

    private static string ReadFormat(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))?["format"] is JsonValue value
                   && value.TryGetValue<string>(out var format)
                ? format.Trim()
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Отформатированный текст файла проекта (null — файла нет).</summary>
    public static string? ReadText(string caseId, string name)
    {
        if (string.IsNullOrWhiteSpace(name)
            || !string.Equals(Path.GetFileName(name), name, StringComparison.OrdinalIgnoreCase)
            || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var dir = ResolveSourceDirectory(caseId);
        if (dir.Length == 0)
        {
            return null;
        }

        var path = Path.Combine(dir, name);
        if (!File.Exists(path))
        {
            return null;
        }

        var text = File.ReadAllText(path, Encoding.UTF8);
        try
        {
            return JsonNode.Parse(text)?.ToJsonString(WriteOptions) ?? text;
        }
        catch
        {
            return text;
        }
    }

    /// <summary>JSON-файл проекта как объект (null — файла нет или он битый).</summary>
    public static JsonObject? ReadJson(string caseId, string name)
    {
        var dir = ResolveSourceDirectory(caseId);
        if (dir.Length == 0)
        {
            return null;
        }

        var path = Path.Combine(dir, name);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
        }
        catch
        {
            return null;
        }
    }
    /// <summary>
    /// Сохраняет правку программ/групп/очереди в programs.json проекта (демо-режим).
    /// Температура и выдержка зажимаются пределами safetyLimits из project.ir.json.
    /// </summary>
    public static (bool Ok, string Message, bool Clamped) SaveProgramsPatch(string caseId, JsonObject patch)
    {
        var dir = ResolveSourceDirectory(caseId);
        if (dir.Length == 0)
        {
            return (false, "папка проекта с programs.json не найдена", false);
        }

        var path = Path.Combine(dir, "programs.json");
        if (!File.Exists(path))
        {
            return (false, "programs.json не найден", false);
        }

        var maxTemperature = 140.0;
        var maxDuration = 600.0;
        try
        {
            var ir = CaseRepository.Load(caseId).Ir;
            if (ir?["safetyLimits"] is JsonObject limits)
            {
                maxTemperature = NumOr(limits["maxTemperatureC"], maxTemperature);
                maxDuration = NumOr(limits["maxDurationMinutes"], maxDuration);
            }
        }
        catch
        {
            // без IR остаются значения по умолчанию
        }

        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject
                   ?? throw new InvalidOperationException("корень не объект");
        }
        catch (Exception exception)
        {
            return (false, "programs.json не прочитан: " + exception.Message, false);
        }

        var clamped = false;
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in (root["purgeProfiles"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            profiles.Add(Text(profile["id"]));
        }

        if (patch["programs"] is JsonArray programs)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in programs.OfType<JsonObject>())
            {
                var id = Text(entry["id"]);
                if (id.Length == 0 || !ids.Add(id))
                {
                    return (false, "у программ должны быть уникальные id", false);
                }

                if (Text(entry["name"]).Length == 0)
                {
                    return (false, "у программы " + id + " нет названия", false);
                }

                var temperature = NumOr(entry["temp"], 0);
                if (temperature > maxTemperature)
                {
                    entry["temp"] = maxTemperature;
                    clamped = true;
                }
                else if (temperature < 0)
                {
                    entry["temp"] = 0;
                    clamped = true;
                }

                var hold = NumOr(entry["holdMin"], 0);
                if (hold > maxDuration)
                {
                    entry["holdMin"] = maxDuration;
                    clamped = true;
                }
                else if (hold < 0)
                {
                    entry["holdMin"] = 0;
                    clamped = true;
                }

                var purge = Text(entry["purge"]);
                if (purge.Length > 0 && profiles.Count > 0 && !profiles.Contains(purge))
                {
                    return (false, "программа " + id + ": нет профиля продувки " + purge, false);
                }
            }

            root["programs"] = programs.DeepClone();
        }

        var knownIds = new HashSet<string>(
            (root["programs"] as JsonArray)?.OfType<JsonObject>().Select(item => Text(item["id"]))
            ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        if (patch["groups"] is JsonArray groups)
        {
            foreach (var group in groups.OfType<JsonObject>())
            {
                if (Text(group["name"]).Length == 0)
                {
                    return (false, "у группы должно быть название", false);
                }

                if (group["programIds"] is JsonArray references)
                {
                    foreach (var reference in references)
                    {
                        var programId = Text(reference);
                        if (!knownIds.Contains(programId))
                        {
                            return (false, "группа " + Text(group["name"]) + ": нет программы " + programId, false);
                        }
                    }
                }
            }

            root["groups"] = groups.DeepClone();
        }

        if (patch["queue"] is JsonArray queue)
        {
            foreach (var step in queue.OfType<JsonObject>())
            {
                if (Text(step["kind"]) != "program")
                {
                    return (false, "в очереди допустимы только программы (продувка входит в программу)", false);
                }

                if (!knownIds.Contains(Text(step["programId"])))
                {
                    return (false, "очередь: нет программы " + Text(step["programId"]), false);
                }
            }

            root["queue"] = queue.DeepClone();
        }

        try
        {
            File.WriteAllText(path, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            return (false, "не удалось записать programs.json: " + exception.Message, false);
        }

        var message = clamped
            ? "Сохранено; значения зажаты пределом " + maxTemperature.ToString("0.#", CultureInfo.InvariantCulture) + " °C"
            : "Сохранено в programs.json";
        return (true, message, clamped);
    }
    /// <summary>Копирует выбранные JSON в data/templates — образ LittleFS платы.</summary>
    public static IReadOnlyList<string> CopyToDataDirectory(
        string caseId, string projectDirectory, IReadOnlyList<string>? onlyFiles = null)
    {
        var copied = new List<string>();
        var dir = ResolveSourceDirectory(caseId);
        if (dir.Length == 0 || string.IsNullOrWhiteSpace(projectDirectory))
        {
            return copied;
        }

        var dataDir = Path.Combine(projectDirectory, "data", "templates");
        Directory.CreateDirectory(dataDir);
        var files = onlyFiles is { Count: > 0 } ? onlyFiles : ListFiles(dir);
        foreach (var name in files)
        {
            var target = Path.Combine(dataDir, name);
            File.Copy(Path.Combine(dir, name), target, overwrite: true);
            copied.Add(target);
        }

        return copied;
    }

    /// <summary>Сохраняет значения настроек в device-settings.json проекта (демо-режим).</summary>
    public static bool UpdateSettingValues(string caseId, JsonObject values)
    {
        var dir = ResolveSourceDirectory(caseId);
        if (dir.Length == 0)
        {
            return false;
        }

        var path = Path.Combine(dir, "device-settings.json");
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is not JsonObject root
                || root["settings"] is not JsonArray settings)
            {
                return false;
            }

            foreach (var entry in settings)
            {
                if (entry is not JsonObject item)
                {
                    continue;
                }

                var tag = Text(item["tag"]);
                if (tag.Length == 0 || !values.TryGetPropertyValue(tag, out var posted) || posted is null)
                {
                    continue;
                }

                // Число остаётся числом, даже если форма прислала строку.
                if (item["value"] is JsonValue current && current.TryGetValue<double>(out _)
                    && posted is JsonValue postedValue && postedValue.TryGetValue<string>(out var postedText)
                    && double.TryParse(postedText, NumberStyles.Any, CultureInfo.InvariantCulture, out var number))
                {
                    item["value"] = number;
                }
                else
                {
                    item["value"] = posted.DeepClone();
                }
            }

            File.WriteAllText(path, root.ToJsonString(WriteOptions), new UTF8Encoding(false));
            return true;
        }
        catch
        {
            return false;
        }
    }
    private static double NumOr(JsonNode? node, double fallback) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) ? number : fallback;

    private static int Count(JsonNode? node) => node is JsonArray array ? array.Count : 0;

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    private static int Number(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return 0;
        }

        return value.TryGetValue<int>(out var integer) ? integer : 0;
    }
}

/// <summary>Что генератор берёт в образ: файлы, отсутствующие, форматы и папка-источник.</summary>
public sealed record TemplateSelection(
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Formats,
    string Directory);
