/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Читает каталог паспортов из двух мест: стандарт (Standards\Passports)
/// и паспорта текущего проекта (Projects\&lt;id&gt;\Passports).
/// Проверяет схему файла: format, kind = папка, scope = место, имя файла = id,
/// параметры. Сверяет каталог со списком драйверов кодогенератора.
/// </summary>
public sealed class PassportCatalogService : IPassportCatalogService
{
    public const string FileFormat = "siaplc/passport/1";
    public const string StandardScope = "standard";
    public const string ProjectScope = "project";

    private readonly IStudioSettingsService? _settings;

    public PassportCatalogService(IStudioSettingsService? settings = null)
    {
        _settings = settings;
    }

    public PassportCatalog Catalog { get; private set; } = PassportCatalog.Empty;

    public string Directory { get; private set; } = string.Empty;

    public string ProjectDirectory { get; private set; } = string.Empty;

    public string ProjectId { get; private set; } = string.Empty;

    public bool IsConfigured => Directory.Length > 0;

    public IReadOnlyList<string> Problems { get; private set; } = Array.Empty<string>();

    public string LastError { get; private set; } = string.Empty;

    public void Reload(string? projectId = null)
    {
        LastError = string.Empty;
        Problems = Array.Empty<string>();
        Catalog = PassportCatalog.Empty;
        ProjectId = projectId?.Trim() ?? string.Empty;

        var root = _settings is null ? string.Empty : _settings.Paths.PassportsDirectory;
        var projectsRoot = _settings is null ? string.Empty : _settings.Paths.ProjectsDirectory;
        Directory = root;
        ProjectDirectory = projectsRoot.Length > 0 && ProjectId.Length > 0
            ? Path.Combine(projectsRoot, ProjectId, "Passports")
            : string.Empty;

        if (root.Length == 0)
        {
            Problems = new[] { "путь к паспортам не выбран" };
            return;
        }

        if (!System.IO.Directory.Exists(root))
        {
            LastError = "папка паспортов не найдена: " + root;
            Problems = new[] { LastError };
            return;
        }

        var problems = new List<string>();
        var hardware = new Dictionary<string, Passport>(StringComparer.OrdinalIgnoreCase);
        var logic = new Dictionary<string, Passport>(StringComparer.OrdinalIgnoreCase);

        LoadFolder(Path.Combine(root, "hardware"), "hardware", StandardScope, hardware, problems);
        LoadFolder(Path.Combine(root, "logic"), "logic", StandardScope, logic, problems);

        if (ProjectDirectory.Length > 0)
        {
            if (System.IO.Directory.Exists(ProjectDirectory))
            {
                LoadProjectFolder(Path.Combine(ProjectDirectory, "hardware"), "hardware", hardware, problems);
                LoadProjectFolder(Path.Combine(ProjectDirectory, "logic"), "logic", logic, problems);
            }
            else
            {
                problems.Add("папки паспортов проекта нет: " + ProjectDirectory);
            }
        }

        Catalog = new PassportCatalog(hardware, logic);

        if (Catalog.IsEmpty)
        {
            Problems = problems;
            return;
        }

        foreach (var id in hardware.Keys.Where(id => !PassportDrivers.IsHardware(id)))
        {
            problems.Add("нет драйвера в кодогенераторе: " + id);
        }

        foreach (var id in logic.Keys.Where(id => !PassportDrivers.IsLogic(id)))
        {
            problems.Add("нет драйвера в кодогенераторе: " + id);
        }

        var missingHardware = PassportDrivers.Hardware.Count(id => !hardware.ContainsKey(id));
        if (missingHardware > 0)
        {
            problems.Add("в каталоге нет " + missingHardware + " паспортов оборудования, для которых есть драйвер");
        }

        var missingLogic = PassportDrivers.Logic.Count(id => !logic.ContainsKey(id));
        if (missingLogic > 0)
        {
            problems.Add("в каталоге нет " + missingLogic + " паспортов логики, для которых есть драйвер");
        }

        Problems = problems;
    }

    /// <summary>Паспорта проекта добавляются поверх стандарта; совпадение id — берём из проекта.</summary>
    private static void LoadProjectFolder(
        string folder,
        string kind,
        Dictionary<string, Passport> target,
        List<string> problems)
    {
        if (!System.IO.Directory.Exists(folder))
        {
            return;
        }

        var projectPassports = new Dictionary<string, Passport>(StringComparer.OrdinalIgnoreCase);
        LoadFolder(folder, kind, ProjectScope, projectPassports, problems);

        foreach (var pair in projectPassports)
        {
            if (target.ContainsKey(pair.Key))
            {
                problems.Add(pair.Key + ": паспорт есть и в стандарте, и в проекте — взят из проекта");
            }

            target[pair.Key] = pair.Value;
        }
    }

    private static void LoadFolder(
        string folder,
        string kind,
        string expectedScope,
        Dictionary<string, Passport> target,
        List<string> problems)
    {
        if (!System.IO.Directory.Exists(folder))
        {
            problems.Add("нет папки " + kind + ": " + folder);
            return;
        }

        foreach (var file in System.IO.Directory
                     .EnumerateFiles(folder, "*.json")
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            try
            {
                var text = File.ReadAllText(file, Encoding.UTF8);
                using var document = JsonDocument.Parse(text);
                var passport = ReadPassport(document.RootElement, name, kind, expectedScope, problems);
                if (passport is null)
                {
                    continue;
                }

                if (target.ContainsKey(passport.Id))
                {
                    problems.Add(name + ": повтор id " + passport.Id);
                    continue;
                }

                target[passport.Id] = passport;
            }
            catch (Exception exception)
            {
                problems.Add(name + ": " + exception.Message);
            }
        }
    }

    private static Passport? ReadPassport(
        JsonElement root,
        string fileName,
        string kind,
        string expectedScope,
        List<string> problems)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            problems.Add(fileName + ": не JSON-объект");
            return null;
        }

        var format = Str(root, "format");
        if (!string.Equals(format, FileFormat, StringComparison.Ordinal))
        {
            problems.Add(fileName + ": формат «" + format + "» вместо «" + FileFormat + "»");
            return null;
        }

        var id = Str(root, "id");
        if (id.Length == 0)
        {
            problems.Add(fileName + ": нет поля id");
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (!string.Equals(id, stem, StringComparison.Ordinal))
        {
            problems.Add(fileName + ": имя файла не совпадает с id «" + id + "»");
            return null;
        }

        if (!string.Equals(id, id.ToLowerInvariant(), StringComparison.Ordinal))
        {
            problems.Add(fileName + ": id должен быть в нижнем регистре");
            return null;
        }

        var passportKind = Str(root, "kind");
        if (!string.Equals(passportKind, kind, StringComparison.Ordinal))
        {
            problems.Add(fileName + ": kind «" + passportKind + "» не совпадает с папкой «" + kind + "»");
            return null;
        }

        var scope = Str(root, "scope");
        if (scope.Length == 0)
        {
            problems.Add(fileName + ": нет поля scope (ожидается «" + expectedScope + "»)");
            return null;
        }

        if (!string.Equals(scope, expectedScope, StringComparison.Ordinal))
        {
            problems.Add(fileName + ": scope «" + scope + "» не совпадает с местом (ожидается «"
                         + expectedScope + "»)");
            return null;
        }

        var name = Str(root, "name");
        if (name.Length == 0)
        {
            problems.Add(fileName + ": нет имени паспорта");
        }

        return new Passport
        {
            Id = id,
            Kind = passportKind,
            Category = Str(root, "category"),
            Scope = scope,
            Version = Str(root, "version"),
            Name = name,
            CodegenKey = Str(root, "codegenKey"),
            Terminals = ReadTerminals(root),
            Inputs = ReadPorts(root, "inputs"),
            Outputs = ReadPorts(root, "outputs"),
            Parameters = ReadParameters(root, id, problems),
            Human = ReadHuman(root)
        };
    }

    /// <summary>Необязательный блок human: иконка, проблема, принцип, совет для карточки.</summary>
    private static HumanSpec? ReadHuman(JsonElement root)
    {
        if (!root.TryGetProperty("human", out var human) || human.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var problem = Str(human, "problem");
        var how = Str(human, "how");
        if (problem.Length == 0 && how.Length == 0)
        {
            return null;
        }

        return new HumanSpec(Str(human, "icon"), problem, how, Str(human, "tip"));
    }
    private static IReadOnlyList<TerminalSpec> ReadTerminals(JsonElement root)
    {
        if (!root.TryGetProperty("terminals", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TerminalSpec>();
        }

        var terminals = new List<TerminalSpec>();
        foreach (var item in array.EnumerateArray())
        {
            var id = Str(item, "id");
            if (id.Length == 0)
            {
                continue;
            }

            terminals.Add(new TerminalSpec(id, Str(item, "kind"), Number(item, "voltage")));
        }

        return terminals;
    }

    private static IReadOnlyList<PortSpec> ReadPorts(JsonElement root, string property)
    {
        if (!root.TryGetProperty(property, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PortSpec>();
        }

        var ports = new List<PortSpec>();
        foreach (var item in array.EnumerateArray())
        {
            var id = Str(item, "id");
            if (id.Length == 0)
            {
                continue;
            }

            ports.Add(new PortSpec(id, Str(item, "type")));
        }

        return ports;
    }

    private static IReadOnlyDictionary<string, ParameterSpec> ReadParameters(
        JsonElement root,
        string passportId,
        List<string> problems)
    {
        var result = new Dictionary<string, ParameterSpec>(StringComparer.Ordinal);
        if (!root.TryGetProperty("parameters", out var parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var property in parameters.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                problems.Add(passportId + ": параметр «" + property.Name + "» не объект");
                continue;
            }

            var type = Str(property.Value, "type");
            if (type.Length == 0)
            {
                problems.Add(passportId + ": у параметра «" + property.Name + "» нет type");
            }

            var hasDefault = property.Value.TryGetProperty("default", out var defaultValue)
                             && defaultValue.ValueKind != JsonValueKind.Null;

            result[property.Name] = new ParameterSpec
            {
                Name = property.Name,
                Type = type,
                Unit = Str(property.Value, "unit"),
                HasDefault = hasDefault,
                Min = Number(property.Value, "min"),
                Max = Number(property.Value, "max"),
                Options = StrArray(property.Value, "options")
            };
        }

        return result;
    }

    private static string Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static double? Number(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : null;
    }

    private static IReadOnlyList<string> StrArray(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                list.Add(item.GetString() ?? string.Empty);
            }
        }

        return list;
    }
}
