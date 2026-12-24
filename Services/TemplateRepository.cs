/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio-TemplateBuilder (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Services;

/// <summary>Короткая карточка шаблона для списка в стенде.</summary>
public sealed record TemplateSummary(
    string File,
    string Path,
    string Id,
    int Version,
    string Name,
    string Level,
    IReadOnlyList<string> Devices,
    string Mode,
    bool Queue,
    long Size);

/// <summary>Карточка проекта в папке Templates\projects: папка и её файлы (настройки и программы).</summary>
public sealed record TemplateProjectInfo(string Id, string Title, string SettingsFile, string ProgramsFile)
{
    public bool HasSettings => SettingsFile.Length > 0;

    public bool HasPrograms => ProgramsFile.Length > 0;
}

/// <summary>
/// Чтение и правка JSON-шаблонов программ (Templates/*.json и Templates/projects/&lt;id&gt;/device-settings.json).
/// Формат файла — siaplc/template/1: id, version, name, devices, programs, groups,
/// purgeProfiles, settings, steps, queueExample.
/// </summary>
public sealed class TemplateRepository
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    private readonly object _gate = new();

    private string _activeProjectId = string.Empty;
    private string _activeProjectDir = string.Empty;

    public TemplateRepository(string defaultDir, string overrideDir)
    {
        TemplatesDir = !string.IsNullOrWhiteSpace(overrideDir) && Directory.Exists(overrideDir)
            ? overrideDir!
            : defaultDir;
    }

    public string TemplatesDir { get; }

    /// <summary>
    /// Открытая в Аудите папка FBD-проекта становится активным проектом редактора.
    /// Его programs.json и device-settings.json важнее одноимённой копии из editor-templates.
    /// </summary>
    public void UseProjectFolder(string? folder)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                _activeProjectId = string.Empty;
                _activeProjectDir = string.Empty;
                return;
            }

            var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var id = Path.GetFileName(full);
            if (id.Length == 0)
            {
                _activeProjectId = string.Empty;
                _activeProjectDir = string.Empty;
                return;
            }

            _activeProjectId = id;
            _activeProjectDir = full;
        }
    }

    /// <summary>Активный проект (папка Аудита) или null, если он не задан и файлов проекта нет.</summary>
    public TemplateProjectInfo? ActiveProject
    {
        get
        {
            lock (_gate)
            {
                return ActiveProjectInfo();
            }
        }
    }

    public IReadOnlyList<TemplateSummary> List()
    {
        var items = new List<TemplateSummary>();
        if (!Directory.Exists(TemplatesDir))
        {
            return items;
        }

        foreach (var file in Directory.EnumerateFiles(TemplatesDir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var node = ReadNode(Path.GetFileName(file));
                items.Add(new TemplateSummary(
                    Path.GetFileName(file),
                    file,
                    Text(node["id"]),
                    Number(node["version"]),
                    Text(node["name"]),
                    Text(node["level"]),
                    Strings(node["devices"]),
                    Text(node["mode"]),
                    Bool(node["queue"]),
                    new FileInfo(file).Length));
            }
            catch (Exception ex)
            {
                items.Add(new TemplateSummary(Path.GetFileName(file), file, string.Empty, 0, "не читается: " + ex.Message, string.Empty, Array.Empty<string>(), string.Empty, false, new FileInfo(file).Length));
            }
        }

        return items;
    }

    /// <summary>Проекты в папке Templates\projects: у каждого своя папка и свои файлы данных.</summary>
    public IReadOnlyList<TemplateProjectInfo> ListProjects()
    {
        lock (_gate)
        {
            var items = new List<TemplateProjectInfo>();
            var root = Path.Combine(TemplatesDir, "projects");
            if (Directory.Exists(root))
            {
                foreach (var directory in Directory.EnumerateDirectories(root).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    var id = Path.GetFileName(directory);
                    var settingsPath = Path.Combine(directory, "device-settings.json");
                    var programsPath = Path.Combine(directory, "programs.json");
                    var hasSettings = File.Exists(settingsPath);
                    var hasPrograms = File.Exists(programsPath);
                    if (!hasSettings && !hasPrograms)
                    {
                        continue;
                    }

                    items.Add(new TemplateProjectInfo(
                        id,
                        ReadProjectTitle(directory, id),
                        hasSettings ? "projects/" + id + "/device-settings.json" : string.Empty,
                        hasPrograms ? "projects/" + id + "/programs.json" : string.Empty));
                }
            }

            if (ActiveProjectInfo() is { } active)
            {
                // Одноимённая заготовка не должна перекрывать реальные файлы проекта.
                items.RemoveAll(item => item.Id.Equals(active.Id, StringComparison.OrdinalIgnoreCase));
                items.Add(active);
            }

            return items.OrderBy(x => x.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    private TemplateProjectInfo? ActiveProjectInfo()
    {
        if (_activeProjectDir.Length == 0 || _activeProjectId.Length == 0)
        {
            return null;
        }

        var hasSettings = File.Exists(Path.Combine(_activeProjectDir, "device-settings.json"));
        var hasPrograms = File.Exists(Path.Combine(_activeProjectDir, "programs.json"));
        if (!hasSettings && !hasPrograms)
        {
            return null;
        }

        return new TemplateProjectInfo(
            _activeProjectId,
            ReadProjectTitle(_activeProjectDir, _activeProjectId),
            hasSettings ? "projects/" + _activeProjectId + "/device-settings.json" : string.Empty,
            hasPrograms ? "projects/" + _activeProjectId + "/programs.json" : string.Empty);
    }

    private static string ReadProjectTitle(string directory, string fallback)
    {
        foreach (var name in new[] { "programs.json", "device-settings.json" })
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonObject node
                    && Text(node["name"]) is { Length: > 0 } title)
                {
                    return title;
                }
            }
            catch
            {
                // заголовок останется по имени папки
            }
        }

        return fallback;
    }

    public JsonObject ReadNode(string file)
    {
        lock (_gate)
        {
            var path = FullPath(file);
            var text = File.ReadAllText(path, Encoding.UTF8);
            var node = JsonNode.Parse(text) as JsonObject
                       ?? throw new InvalidOperationException("шаблон не JSON-объект: " + file);
            return node;
        }
    }

    public string ReadRaw(string file)
    {
        lock (_gate)
        {
            return File.ReadAllText(FullPath(file), Encoding.UTF8);
        }
    }

    public void SaveRaw(string file, string json)
    {
        lock (_gate)
        {
            _ = JsonNode.Parse(json) as JsonObject ?? throw new InvalidOperationException("не JSON-объект");
            var path = FullPath(file);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json, Utf8NoBom);
            File.Move(temp, path, overwrite: true);
        }
    }

    public void SaveNode(string file, JsonObject node) => SaveRaw(file, node.ToJsonString(WriteOptions) + Environment.NewLine);

    /// <summary>Данные для одного раздела стенда: то, что страница покажет таблицами и формой.</summary>
    public JsonObject BuildState(string section, string file)
    {
        lock (_gate)
        {
            var node = ReadNode(file);
            var result = new JsonObject
            {
                ["section"] = section,
                ["file"] = file,
                ["path"] = FullPath(file),
                ["dir"] = TemplatesDir,
                ["id"] = Text(node["id"]),
                ["version"] = Number(node["version"]),
                ["name"] = Text(node["name"]),
                ["level"] = Text(node["level"]),
                ["description"] = Text(node["description"]),
                ["mode"] = Text(node["mode"]),
                ["devices"] = Clone(node["devices"]) ?? new JsonArray(),
                ["programs"] = Clone(node["programs"]) ?? new JsonArray(),
                ["groups"] = Clone(node["groups"]) ?? new JsonArray(),
                ["queue"] = Clone(node["queue"]) ?? Clone(node["queueExample"]) ?? new JsonArray(),
                ["queueEnabled"] = Bool(node["queueEnabled"]) || Bool(node["queue"]),
                ["queueExample"] = Clone(node["queueExample"]) ?? new JsonArray(),
                ["purgeProfiles"] = Clone(node["purgeProfiles"]) ?? new JsonArray(),
                ["settings"] = Clone(node["settings"]) ?? new JsonArray(),
                ["steps"] = Clone(node["steps"]) ?? new JsonArray(),
                ["fields"] = Clone(node["fields"]) ?? new JsonArray(),
                ["approval"] = Clone(node["approval"]) ?? new JsonObject(),
                ["contentHash"] = ContentHash(node)
            };
            return result;
        }
    }

    /// <summary>Правка значений общих настроек: обновляет settings[].value в шаблоне.</summary>
    public JsonObject SaveSettings(string file, JsonObject values)
    {
        lock (_gate)
        {
            var node = ReadNode(file);
            if (node["settings"] is not JsonArray settings)
            {
                throw new InvalidOperationException("в шаблоне нет блока settings");
            }

            foreach (var item in settings)
            {
                if (item is not JsonObject setting)
                {
                    continue;
                }

                var tag = Text(setting["tag"]);
                if (tag.Length == 0)
                {
                    continue;
                }

                if (values.TryGetPropertyValue(tag, out var value) && value is not null)
                {
                    setting["value"] = value.DeepClone();
                }
            }

            SaveNode(file, node);
            return node;
        }
    }

    /// <summary>Сохранение программ, групп и очереди: номера пересчитываются 1..N, ссылки проверяются.</summary>
    public JsonObject SavePrograms(string file, JsonArray? programs, JsonArray? groups, JsonArray? queue)
    {
        lock (_gate)
        {
            var node = ReadNode(file);

            if (programs is not null)
            {
                var index = 0;
                foreach (var item in programs)
                {
                    if (item is JsonObject program)
                    {
                        index++;
                        program["no"] = index;
                    }
                }

                node["programs"] = programs.DeepClone();
            }

            if (groups is not null)
            {
                node["groups"] = groups.DeepClone();
            }

            if (queue is not null)
            {
                node["queue"] = queue.DeepClone();

                // Очередь и признак очереди — одно целое: сохранили шаги — очередь включена.
                // Без этого в файле оставалось "queueEnabled": false при непустой очереди.
                node["queueEnabled"] = queue.Count > 0;
            }

            var errors = ValidatePrograms(node);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join("; ", errors));
            }

            SaveNode(file, node);
            return node;
        }
    }

    /// <summary>
    /// Отпечаток утверждаемого содержимого: поля формы + строки программ.
    /// Правка после утверждения меняет отпечаток — утверждение становится «устарело».
    /// </summary>
    public static string ContentHash(JsonObject node)
    {
        var payload = new JsonObject
        {
            ["fields"] = Clone(node["fields"]) ?? new JsonArray(),
            ["programs"] = Clone(node["programs"]) ?? new JsonArray()
        };
        var bytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>
    /// Утверждение программ человеком («Колхозник утвердил»). Пишет блок approval в
    /// programs.json: статус, кто и когда, отпечаток содержимого.
    /// status: approved | rejected | draft.
    /// </summary>
    public JsonObject SaveApproval(string file, string status, string by)
    {
        lock (_gate)
        {
            var node = ReadNode(file);
            var normalized = (status ?? string.Empty).Trim().ToLowerInvariant();
            if (normalized != "approved" && normalized != "rejected" && normalized != "draft")
            {
                throw new InvalidOperationException("статус утверждения: approved, rejected или draft");
            }

            if (node["fields"] is not JsonArray || ((JsonArray)node["fields"]!).Count == 0)
            {
                throw new InvalidOperationException("в programs.json нет блока fields — форма программ не описана");
            }

            if (node["programs"] is not JsonArray programs || programs.Count == 0)
            {
                throw new InvalidOperationException("в programs.json нет ни одной программы — утверждать нечего");
            }

            node["approval"] = new JsonObject
            {
                ["status"] = normalized,
                ["by"] = (by ?? string.Empty).Trim(),
                ["at"] = DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:sszzz"),
                ["hash"] = ContentHash(node)
            };

            SaveNode(file, node);
            return node;
        }
    }

    /// <summary>Проверка ссылочной целостности: уникальные id, группы и очередь ссылаются на существующие программы.</summary>
    public IReadOnlyList<string> ValidatePrograms(JsonObject node)
    {
        var errors = new List<string>();
        var programIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var profileIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (node["devices"] is not JsonArray devices || devices.Count == 0)
        {
            errors.Add("в корне нет devices — файл программ должен быть привязан к устройству");
        }

        if (node["purgeProfiles"] is JsonArray profiles)
        {
            foreach (var profile in profiles)
            {
                if (profile is JsonObject item)
                {
                    profileIds.Add(Text(item["id"]));
                }
            }
        }

        if (node["programs"] is JsonArray programs)
        {
            foreach (var entry in programs)
            {
                if (entry is not JsonObject program)
                {
                    errors.Add("программа — не объект");
                    continue;
                }

                var id = Text(program["id"]);
                if (id.Length == 0)
                {
                    errors.Add("у программы нет id");
                }
                else if (!programIds.Add(id))
                {
                    errors.Add("повторяется id программы: " + id);
                }

                if (Text(program["name"]).Length == 0)
                {
                    errors.Add("у программы " + id + " нет названия");
                }

                var purge = Text(program["purge"]);
                if (purge.Length > 0 && profileIds.Count > 0 && !profileIds.Contains(purge))
                {
                    errors.Add("программа " + id + ": неизвестный профиль продувки " + purge);
                }
            }
        }

        if (node["groups"] is JsonArray groups)
        {
            var groupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in groups)
            {
                if (entry is not JsonObject group)
                {
                    continue;
                }

                var id = Text(group["id"]);
                if (id.Length == 0)
                {
                    errors.Add("у группы нет id");
                }
                else if (!groupIds.Add(id))
                {
                    errors.Add("повторяется id группы: " + id);
                }

                if (Text(group["name"]).Length == 0)
                {
                    errors.Add("у группы " + id + " нет названия");
                }

                if (group["programIds"] is not JsonArray refs)
                {
                    continue;
                }

                foreach (var reference in refs)
                {
                    var programId = Text(reference);
                    if (!programIds.Contains(programId))
                    {
                        errors.Add("группа " + id + ": нет программы " + programId);
                    }
                }
            }
        }

        if (node["queue"] is JsonArray queue)
        {
            foreach (var entry in queue)
            {
                if (entry is not JsonObject step)
                {
                    continue;
                }

                var kind = Text(step["kind"]);
                if (kind == "program")
                {
                    var programId = Text(step["programId"]);
                    if (!programIds.Contains(programId))
                    {
                        errors.Add("очередь: нет программы " + programId);
                    }
                }
                else if (kind == "purge")
                {
                    errors.Add("очередь: продувка входит в программу (поле purge) — отдельным шагом её не ставят");
                }
                else if (kind == "group")
                {
                    errors.Add("очередь: группу разворачивают в программы при добавлении — шаг группы не хранится");
                }
                else
                {
                    errors.Add("очередь: неизвестный шаг " + kind);
                }
            }
        }

        return errors;
    }

    /// <summary>Физический путь виртуального имени файла; активный проект подставляется здесь.</summary>
    public string PathOf(string file)
    {
        lock (_gate)
        {
            try
            {
                return FullPath(file);
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    private string FullPath(string file)
    {
        lock (_gate)
        {
            return ResolvePath(file);
        }
    }

    private string ResolvePath(string file)
    {
        var relative = (file ?? string.Empty).Replace('\\', '/').Trim();
        if (relative.Length == 0 || relative.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("имя файла шаблона некорректно: " + file);
        }

        // Файлы открытого FBD-проекта читаются и сохраняются по месту, без копирования.
        if (_activeProjectDir.Length > 0 && _activeProjectId.Length > 0)
        {
            var prefix = "projects/" + _activeProjectId + "/";
            if (relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var activeRoot = Path.GetFullPath(_activeProjectDir);
                var activePath = Path.GetFullPath(Path.Combine(
                    activeRoot,
                    relative[prefix.Length..].Replace('/', Path.DirectorySeparatorChar)));
                if (!activePath.StartsWith(activeRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("файл вне папки активного проекта: " + file);
                }

                if (!File.Exists(activePath))
                {
                    throw new FileNotFoundException("файл проекта не найден: " + relative, activePath);
                }

                return activePath;
            }
        }

        var root = Path.GetFullPath(TemplatesDir);
        var path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("файл вне папки шаблонов: " + file);
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("шаблон не найден: " + relative, path);
        }

        return path;
    }

    private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();

    private static string Text(JsonNode? node)
    {
        try
        {
            return node is null ? string.Empty : node.GetValue<string>();
        }
        catch
        {
            return node?.ToJsonString() ?? string.Empty;
        }
    }

    private static int Number(JsonNode? node)
    {
        try
        {
            return node is null ? 0 : node.GetValue<int>();
        }
        catch
        {
            return 0;
        }
    }

    private static bool Bool(JsonNode? node)
    {
        try
        {
            return node is not null && node.GetValue<bool>();
        }
        catch
        {
            return false;
        }
    }

    private static IReadOnlyList<string> Strings(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return Array.Empty<string>();
        }

        return array.Select(x => Text(x)).Where(x => x.Length > 0).ToArray();
    }

    /// <summary>Новый шаблон проекта — копия JSON-файлов выбранного проекта в новую папку.</summary>
    public TemplateProjectInfo CreateProject(string name, string? sourceId)
    {
        var title = (name ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            throw new ArgumentException("Нужно название проекта", nameof(name));
        }

        var root = System.IO.Path.Combine(TemplatesDir, "projects");
        System.IO.Directory.CreateDirectory(root);
        var slug = new string(title.ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray()).Trim('-');
        if (slug.Length == 0)
        {
            slug = "project";
        }

        var id = slug;
        var suffix = 2;
        while (System.IO.Directory.Exists(System.IO.Path.Combine(root, id)))
        {
            id = slug + "-" + suffix++;
        }

        var target = System.IO.Path.Combine(root, id);
        System.IO.Directory.CreateDirectory(target);
        var source = (sourceId is { Length: > 0 }
            ? System.IO.Path.Combine(root, sourceId)
            : System.IO.Directory.EnumerateDirectories(root).FirstOrDefault());
        if (source is not null && System.IO.Directory.Exists(source))
        {
            foreach (var file in System.IO.Directory.EnumerateFiles(source, "*.json"))
            {
                System.IO.File.Copy(file, System.IO.Path.Combine(target, System.IO.Path.GetFileName(file)), true);
            }
        }

        return ListProjects().First(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    }
}
