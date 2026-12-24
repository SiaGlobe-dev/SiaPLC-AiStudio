/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Models;
namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Чтение шаблонов конфигурации программ из Standards/Templates и сохранение
/// выбора «Хочу такой» в проект (projects/&lt;id&gt;/programs.json).
///
/// programs.json — не просто галочка: в него кладётся весь выбранный шаблон
/// (поля, программы, профили продувки, настройки, этапы, очередь). По этому файлу
/// ИИ строит логику и интерфейс, а buildGate решает, можно ли собирать прошивку.
/// </summary>
public sealed class ProgramsDemoService
{
    public const string FileName = "programs.json";
    public const string ArtifactFormat = "siaplc/programs/2";
    public const string ArtifactFormatLegacy = "siaplc/programs/1";
    public const int ArtifactSchemaVersion = 2;
    public const string ArtifactStatusApproved = "approved";
    public const string ArtifactStatusCancelled = "cancelled";
    public const string ArtifactStatusStale = "stale";
    public const string ApprovedBy = "SiaPLC-AiStudio.UI";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    /// <summary>Папка шаблонов: Standards/Templates рядом с выбранными паспортами, иначе рядом с exe.</summary>
    public string ResolveTemplatesDirectory()
    {
        try
        {
            var passports = App.Settings?.Paths?.PassportsDirectory ?? string.Empty;
            if (passports.Length > 0)
            {
                var standards = Path.GetDirectoryName(passports.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(standards))
                {
                    var dir = Path.Combine(standards, "Templates");
                    if (Directory.Exists(dir))
                    {
                        return dir;
                    }
                }
            }

            var local = Path.Combine(AppContext.BaseDirectory, "Standards", "Templates");
            return Directory.Exists(local) ? local : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public IReadOnlyList<ProgramsDemoTemplate> LoadAll()
    {
        var result = new List<ProgramsDemoTemplate>();
        var dir = ResolveTemplatesDirectory();
        if (dir.Length == 0 || !Directory.Exists(dir))
        {
            return result;
        }

        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                var json = File.ReadAllText(file);
                var template = JsonSerializer.Deserialize<ProgramsDemoTemplate>(json, JsonOptions);
                if (template is not null && template.Id.Length > 0)
                {
                    template.SourceFile = Path.GetFileName(file);
                    result.Add(template);
                }
            }
            catch
            {
                // Битый шаблон не должен ронять страницу: пропускаем.
            }
        }

        result.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return result;
    }

    /// <summary>
    /// Тип устройства текущего проекта. Сначала явное поле в IR
    /// (`deviceKind` / `deviceType`), иначе — по id/названию проекта (старые проекты
    /// такого поля не несут). Нужен, чтобы не показывать шаблоны автоклава теплице.
    /// </summary>
    public string ResolveProjectKind() => ResolveProjectKind(App.Passports?.ProjectId ?? string.Empty);

    /// <summary>Тип устройства проекта по id (пусто — определить не удалось).</summary>
    public static string ResolveProjectKind(string projectId)
    {
        try
        {
            projectId = projectId.Trim();
            if (projectId.Length == 0)
            {
                return string.Empty;
            }

            var dir = Path.Combine(ProjectRegistry.ProjectsRoot, projectId);
            var irPath = Path.Combine(dir, "project.ir.json");
            if (File.Exists(irPath)
                && JsonNode.Parse(File.ReadAllText(irPath)) is JsonObject ir)
            {
                foreach (var key in new[] { "deviceKind", "deviceType", "kind" })
                {
                    if (ir[key] is JsonValue value
                        && value.TryGetValue<string>(out var explicitKind)
                        && explicitKind.Trim().Length > 0)
                    {
                        return explicitKind.Trim().ToLowerInvariant();
                    }
                }

                if (ir["device"] is JsonValue device
                    && device.TryGetValue<string>(out var deviceText)
                    && deviceText.Trim().Length > 0)
                {
                    return deviceText.Trim().ToLowerInvariant();
                }
            }

            return KindFromText(projectId + " " + ReadProjectTitle(dir, projectId));
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>Название проекта для заголовка страницы (requirements.json → title).</summary>
    public string ResolveProjectTitle() =>
        ReadProjectTitle(
            Path.Combine(ProjectRegistry.ProjectsRoot, App.Passports?.ProjectId ?? string.Empty),
            App.Passports?.ProjectId ?? string.Empty);

    private static string ReadProjectTitle(string directory, string projectId)
    {
        try
        {
            if (projectId.Length == 0)
            {
                return string.Empty;
            }

            var requirements = Path.Combine(directory, "requirements.json");
            if (File.Exists(requirements)
                && JsonNode.Parse(File.ReadAllText(requirements)) is JsonObject root
                && root["title"] is JsonValue title
                && title.TryGetValue<string>(out var text))
            {
                return text.Trim();
            }

            return projectId;
        }
        catch
        {
            return projectId;
        }
    }

    /// <summary>Шаблон подходит проекту: универсальный или явно для этого типа устройства.</summary>
    public static bool IsForProject(ProgramsDemoTemplate template, string projectKind) =>
        template.Devices.Count == 0
        || (projectKind.Length > 0
            && template.Devices.Any(kind => string.Equals(kind, projectKind, StringComparison.OrdinalIgnoreCase)));

    private static string KindFromText(string text)
    {
        var lower = text.ToLowerInvariant();
        if (lower.Contains("автоклав") || lower.Contains("autoclave") || lower.Contains("стерилиз"))
        {
            return "autoclave";
        }

        if (lower.Contains("теплиц") || lower.Contains("greenhouse"))
        {
            return "greenhouse";
        }

        if (lower.Contains("ёлк") || lower.Contains("елк") || lower.Contains("elka") || lower.Contains("гирлянд"))
        {
            return "elka";
        }

        if (lower.Contains("clock") || (lower.Contains("час") && lower.Contains("7")))
        {
            return "clock7";
        }

        return string.Empty;
    }

    /// <summary>
    /// Файл выбора: проект (projects/&lt;id&gt;/programs.json) или профиль пользователя.
    /// Корень берём тот же, что у buildGate (ProjectRegistry.ProjectsRoot), иначе
    /// студия писала бы галочку в одну папку, а гейт искал в другой.
    /// </summary>
    public string ChoiceFile()
    {
        try
        {
            var projectId = App.Passports?.ProjectId ?? string.Empty;
            if (projectId.Length > 0)
            {
                return Path.Combine(ProjectRegistry.ProjectsRoot, projectId, FileName);
            }

            var local = AppPaths.LocalDataRoot();
            Directory.CreateDirectory(local);
            return Path.Combine(local, "programs-demo.json");
        }
        catch
        {
            return string.Empty;
        }
    }

    public string LoadApprovedId()
    {
        var choice = LoadChoice();
        return choice.Approved ? choice.TemplateId : string.Empty;
    }

    /// <summary>Что лежит в выбранном файле: для статуса на странице и для гейта.</summary>
    public ProgramsChoiceInfo LoadChoice()
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0 || !File.Exists(file))
            {
                return ProgramsChoiceInfo.Empty;
            }

            var choice = JsonSerializer.Deserialize<ProgramsDemoChoice>(File.ReadAllText(file), JsonOptions);
            if (choice is null || choice.TemplateId.Length == 0)
            {
                return new ProgramsChoiceInfo(string.Empty, string.Empty, 0, 0, false, file);
            }

            // Старый формат siaplc/programs-choice/1 писал только templateId/approvedAt
            // и означал утверждение: статуса в нём не было.
            var status = choice.Status.Length > 0 ? choice.Status : ArtifactStatusApproved;
            var approved = string.Equals(status, ArtifactStatusApproved, StringComparison.OrdinalIgnoreCase);
            return new ProgramsChoiceInfo(
                choice.TemplateId,
                choice.Name,
                choice.TemplateVersion,
                choice.SchemaVersion > 0 ? choice.SchemaVersion : 1,
                approved,
                file);
        }
        catch
        {
            return ProgramsChoiceInfo.Empty;
        }
    }

    /// <summary>Человек поставил «Хочу такой»: пишем весь шаблон в проект.</summary>
    public bool SaveApproved(ProgramsDemoTemplate template)
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0)
            {
                return false;
            }

            var folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(file, BuildArtifact(template, DateTime.Now).ToJsonString(JsonOptions));
            Program.Log("демо: «Хочу такой» → " + template.Id + " v" + template.Version + " → " + file);
            return true;
        }
        catch (Exception exception)
        {
            Program.Log("демо: не удалось сохранить выбор: " + exception);
            return false;
        }
    }

    /// <summary>
    /// Артефакт programs.json: метаданные утверждения + весь выбранный шаблон.
    /// Чистая функция без диска/настроек — так же пишет и студия, и проверки.
    /// </summary>
    public static JsonObject BuildArtifact(ProgramsDemoTemplate template, DateTime now)
    {
        var artifact = new JsonObject
        {
            ["format"] = ArtifactFormat,
            ["schemaVersion"] = ArtifactSchemaVersion,
            ["templateId"] = template.Id,
            ["templateVersion"] = template.Version,
            ["name"] = template.Name,
            ["status"] = ArtifactStatusApproved,
            ["approvedAt"] = now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["approvedBy"] = ApprovedBy
        };

        if (JsonSerializer.SerializeToNode(template, JsonOptions) is JsonObject content)
        {
            foreach (var pair in content.ToList())
            {
                if (pair.Key is "format" or "id" or "version")
                {
                    continue;
                }

                artifact[pair.Key] = pair.Value?.DeepClone();
            }
        }

        // В шаблоне `queue` — это флаг «умеет очередь», а в артефакте — сама очередь.
        artifact.Remove("queue");
        NormalizeArtifact(artifact);
        return artifact;
    }

    /// <summary>
    /// Приводит набор к формату siaplc/programs/2: у программ стабильный id, группы и очередь
    /// ссылаются только на id. Старый формат (номера `no`) переводится здесь же, поэтому
    /// утверждение любого шаблона — и старого, и нового — даёт одинаковый файл.
    /// </summary>
    public static void NormalizeArtifact(JsonObject artifact)
    {
        var idsByNo = new Dictionary<int, string>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (artifact["programs"] is JsonArray programs)
        {
            for (var index = 0; index < programs.Count; index++)
            {
                if (programs[index] is not JsonObject program)
                {
                    continue;
                }

                var id = Text(program["id"]);
                if (id.Length == 0 || !used.Add(id))
                {
                    var candidate = index + 1;
                    id = "p" + candidate;
                    while (!used.Add(id))
                    {
                        candidate++;
                        id = "p" + candidate;
                    }
                }

                program["id"] = id;
                program["no"] = index + 1;
                idsByNo[index + 1] = id;
            }
        }

        if (artifact["groups"] is JsonArray groups)
        {
            foreach (var entry in groups)
            {
                if (entry is not JsonObject group)
                {
                    continue;
                }

                var references = group["programIds"] as JsonArray;
                if (references is null || references.Count == 0)
                {
                    references = new JsonArray();
                    if (group["programs"] is JsonArray numbers)
                    {
                        foreach (var number in numbers)
                        {
                            var no = number is JsonValue value && value.TryGetValue<int>(out var parsed) ? parsed : 0;
                            if (idsByNo.TryGetValue(no, out var id))
                            {
                                references.Add(id);
                            }
                        }
                    }

                    group["programIds"] = references;
                }

                group.Remove("programs");
            }
        }

        if (artifact["queue"] is not JsonArray)
        {
            var queue = new JsonArray();
            if (artifact["queueExample"] is JsonArray example)
            {
                foreach (var entry in example)
                {
                    if (entry is not JsonObject step)
                    {
                        continue;
                    }

                    var item = new JsonObject { ["kind"] = Text(step["kind"]) };
                    if (string.Equals(Text(step["kind"]), "purge", StringComparison.OrdinalIgnoreCase))
                    {
                        item["profile"] = Text(step["profile"]);
                    }
                    else
                    {
                        var programNo = step["programNo"] is JsonValue number && number.TryGetValue<int>(out var parsed)
                            ? parsed
                            : 0;
                        if (idsByNo.TryGetValue(programNo, out var programId))
                        {
                            item["programId"] = programId;
                        }
                    }

                    queue.Add(item);
                }
            }

            artifact["queue"] = queue;
        }

        artifact.Remove("queueExample");
        artifact["format"] = ArtifactFormat;
        artifact["schemaVersion"] = ArtifactSchemaVersion;
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    /// <summary>Галочку сняли: файл остаётся, но статус аннулирует разрешение сборки.</summary>
    public bool CancelApproved(string templateId)
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0 || !File.Exists(file))
            {
                return false;
            }

            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject artifact)
            {
                artifact = new JsonObject { ["templateId"] = templateId };
            }

            artifact["format"] = ArtifactFormat;
            artifact["status"] = ArtifactStatusCancelled;
            artifact["cancelledAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            artifact.Remove("approvedAt");
            File.WriteAllText(file, artifact.ToJsonString(JsonOptions));
            Program.Log("демо: выбор отменён (" + templateId + "), buildGate снова закрыт: " + file);
            return true;
        }
        catch (Exception exception)
        {
            Program.Log("демо: не удалось отменить выбор: " + exception);
            return false;
        }
    }

    /// <summary>Артефакт проекта как JSON (null — файла нет или он битый).</summary>
    public JsonObject? LoadArtifact()
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0 || !File.Exists(file))
            {
                return null;
            }

            var node = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            if (node is not null)
            {
                // Старый файл (siaplc/programs/1) читаем как новый: id у программ, ссылки по id.
                NormalizeArtifact(node);
            }

            return node;
        }
        catch (Exception exception)
        {
            Program.Log("программы: артефакт не прочитан: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Записать отредактированный набор. Правка человеком переводит набор в «Устарело»
    /// (status=stale): сборка снова блокируется до повторного утверждения.
    /// </summary>
    public bool SaveEdited(JsonObject artifact)
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0)
            {
                return false;
            }

            artifact["status"] = ArtifactStatusStale;
            artifact["editedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            artifact.Remove("approvedAt");
            artifact.Remove("approvedBy");
            NormalizeArtifact(artifact);

            var folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(file, artifact.ToJsonString(JsonOptions));
            Program.Log("программы: набор изменён → «Устарело», buildGate закрыт: " + file);
            return true;
        }
        catch (Exception exception)
        {
            Program.Log("программы: не удалось сохранить правку: " + exception);
            return false;
        }
    }

    /// <summary>Повторное утверждение человеком отредактированного набора.</summary>
    public bool ApproveArtifact(JsonObject artifact)
    {
        try
        {
            var file = ChoiceFile();
            if (file.Length == 0)
            {
                return false;
            }

            artifact["status"] = ArtifactStatusApproved;
            artifact["approvedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            artifact["approvedBy"] = ApprovedBy;
            artifact.Remove("editedAt");
            NormalizeArtifact(artifact);

            var folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrWhiteSpace(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(file, artifact.ToJsonString(JsonOptions));
            Program.Log("программы: набор утверждён заново → " + file);
            return true;
        }
        catch (Exception exception)
        {
            Program.Log("программы: не удалось утвердить набор: " + exception);
            return false;
        }
    }
}

/// <summary>Прочитанный выбор программ из файла (пустой, если файла нет).</summary>
public sealed record ProgramsChoiceInfo(
    string TemplateId,
    string Name,
    int TemplateVersion,
    int SchemaVersion,
    bool Approved,
    string File)
{
    public static ProgramsChoiceInfo Empty { get; } = new(string.Empty, string.Empty, 0, 0, false, string.Empty);

    public bool Exists => TemplateId.Length > 0;
}
