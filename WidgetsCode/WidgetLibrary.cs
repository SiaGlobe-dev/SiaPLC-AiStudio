/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Widgets.Models;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>Читает widgets/ и _tree.json. Каталог строится один раз, widget.json — по требованию.</summary>
public sealed class WidgetLibrary
{
    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _root;
    private readonly List<WidgetEntry> _all = new();
    private readonly ConcurrentDictionary<string, WidgetDocument?> _documents =
        new(StringComparer.OrdinalIgnoreCase);

    public WidgetLibrary(string root)
    {
        _root = Path.GetFullPath(root);
        Categories = Load();
    }

    public IReadOnlyList<CatalogCategory> Categories { get; private set; }

    public IReadOnlyList<WidgetEntry> All => _all;

    public int Count => _all.Count;

    public WidgetEntry? Find(string path)
    {
        var normalized = Normalize(path);
        return _all.FirstOrDefault(
            entry => entry.Path.Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    public WidgetDocument? LoadWidget(string path)
    {
        var normalized = Normalize(path);

        // Утверждённый виджет перечитываем каждый раз: отпечаток вёрстки
        // должен сверяться с файлами, иначе правка «мимо API» останется незамеченной.
        if (_documents.TryGetValue(normalized, out var cached)
            && cached is not null
            && cached.Status == "approved")
        {
            return LoadDocument(normalized);
        }

        return _documents.GetOrAdd(normalized, LoadDocument);
    }

    /// <summary>Сбрасывает кэш паспорта после записи (sizes, params, approve).</summary>
    public void Invalidate(string path)
    {
        _documents.TryRemove(Normalize(path), out _);
    }

    public JsonArray CatalogJson()
    {
        var categories = new JsonArray();
        foreach (var category in Categories)
        {
            var widgets = new JsonArray();
            foreach (var entry in category.Widgets)
            {
                widgets.Add(entry.Path);
            }

            categories.Add(new JsonObject
            {
                ["title"] = category.Title,
                ["widgets"] = widgets
            });
        }

        return categories;
    }

    public JsonArray DescribeAll()
    {
        var widgets = new JsonArray();
        foreach (var entry in _all)
        {
            var document = LoadWidget(entry.Path);
            if (document is null)
            {
                continue;
            }

            widgets.Add(new JsonObject
            {
                ["path"] = document.Path,
                ["id"] = document.Id,
                ["name"] = document.Name,
                ["category"] = document.Category,
                ["group"] = document.Group,
                ["version"] = document.Version,
                ["license"] = document.License,
                ["display"] = new JsonArray(document.Display
                    .Select(tag => (JsonNode?)JsonValue.Create(tag))
                    .ToArray()),
                ["params"] = document.ParamsCount,
                ["bindings"] = document.BindingsCount,
                ["events"] = document.EventsCount,
                ["status"] = document.Root?["status"]?.GetValue<string>() ?? "draft",
                ["standard"] = document.Standard,
                ["stale"] = document.Stale,
                ["sizes"] = document.Root?["sizes"]?.DeepClone(),
                ["minSize"] = document.Root?["minSize"]?.DeepClone(),
                ["phoneRows"] = document.Root?["phoneRows"]?.GetValue<int>() ?? 1,
                ["params"] = document.Root?["params"]?.DeepClone()
            });
        }

        return widgets;
    }

    private IReadOnlyList<CatalogCategory> Load()
    {
        _all.Clear();
        var byTitle = new Dictionary<string, CatalogCategory>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        var tree = Path.Combine(_root, "_tree.json");
        if (File.Exists(tree))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(tree));
                if (document.RootElement.TryGetProperty("categories", out var categories)
                    && categories.ValueKind == JsonValueKind.Array)
                {
                    foreach (var categoryElement in categories.EnumerateArray())
                    {
                        var title = GetString(categoryElement, "title");
                        if (string.IsNullOrWhiteSpace(title))
                        {
                            continue;
                        }

                        var category = GetCategory(byTitle, order, title);
                        if (!categoryElement.TryGetProperty("widgets", out var widgets)
                            || widgets.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        foreach (var widgetElement in widgets.EnumerateArray())
                        {
                            var path = Normalize(widgetElement.GetString() ?? string.Empty);
                            if (path.Length == 0 || !seen.Add(path) || !Directory.Exists(Path.Combine(_root, path)))
                            {
                                continue;
                            }

                            var entry = CreateEntry(path, title);
                            category.Widgets.Add(entry);
                            _all.Add(entry);
                        }
                    }
                }
            }
            catch
            {
                // битый _tree.json — ниже соберём каталог сканированием
            }
        }

        // Добавляем киты, которых нет в _tree.json: каталог не должен терять папки.
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "widget.json", SearchOption.AllDirectories))
            {
                var directory = Path.GetDirectoryName(file);
                if (directory is null)
                {
                    continue;
                }

                var path = Normalize(Path.GetRelativePath(_root, directory));
                if (path.Length == 0 || !seen.Add(path))
                {
                    continue;
                }

                var separator = path.IndexOf('/');
                var title = separator > 0 ? path[..separator] : "Прочее";
                var category = GetCategory(byTitle, order, title);
                var entry = CreateEntry(path, title);
                category.Widgets.Add(entry);
                _all.Add(entry);
            }
        }

        return order.Select(title => byTitle[title]).ToList();
    }

    private static CatalogCategory GetCategory(
        IDictionary<string, CatalogCategory> byTitle,
        ICollection<string> order,
        string title)
    {
        if (byTitle.TryGetValue(title, out var existing))
        {
            return existing;
        }

        var category = new CatalogCategory { Title = title };
        byTitle[title] = category;
        order.Add(title);
        return category;
    }

    private WidgetEntry CreateEntry(string path, string category)
    {
        var directory = Path.Combine(_root, path);
        var name = Path.GetFileName(directory);
        var display = new List<string>();
        try
        {
            var file = Path.Combine(directory, "widget.json");
            if (File.Exists(file))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var parsed = GetString(document.RootElement, "name");
                if (!string.IsNullOrWhiteSpace(parsed))
                {
                    name = parsed;
                }

                display.AddRange(GetStrings(document.RootElement, "display"));
            }
        }
        catch
        {
            // имя папки — достаточный fallback
        }

        return new WidgetEntry
        {
            Path = path,
            Name = name,
            Category = category,
            Display = display
        };
    }

    private WidgetDocument? LoadDocument(string path)
    {
        if (!TryResolve(path, out var directory))
        {
            return null;
        }

        var file = Path.Combine(directory, "widget.json");
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            var text = File.ReadAllText(file);
            var root = JsonNode.Parse(text) as JsonObject;
            if (root is null)
            {
                return null;
            }

            var folder = Path.GetFileName(directory);
            var id = Str(root, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                id = folder;
            }

            var name = Str(root, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = id;
            }

            var demo = root.TryGetPropertyValue("demo", out var demoNode)
                ? demoNode?.ToJsonString(Pretty) ?? string.Empty
                : string.Empty;

            WidgetStandard.Normalize(root, path, directory);

            return new WidgetDocument
            {
                Path = path,
                Id = id,
                Name = name,
                Category = Str(root, "category"),
                Group = Str(root, "group"),
                Purpose = Str(root, "purpose"),
                How = Str(root, "how"),
                Hint = Str(root, "hint"),
                Version = Fallback(Str(root, "version"), "1.0"),
                License = Fallback(Str(root, "license"), "free"),
                Standard = Fallback(Str(root, "standard"), "1.0"),
                Status = Fallback(Str(root, "status"), "draft"),
                Stale = root["stale"]?.GetValue<bool>() ?? false,
                ApprovedHash = Str(root, "approvedHash"),
                Display = Strings(root, "display"),
                ParamsCount = CountOf(root, "params"),
                BindingsCount = CountOf(root, "bindings"),
                EventsCount = CountOf(root, "events"),
                DemoJson = demo,
                PrettyJson = root.ToJsonString(Pretty),
                Root = root
            };
        }
        catch
        {
            return null;
        }
    }

    public bool TryResolve(string path, out string directory)
    {
        directory = string.Empty;
        var normalized = Normalize(path);
        if (normalized.Length == 0
            || normalized.Contains("..", StringComparison.Ordinal)
            || normalized.Contains(':', StringComparison.Ordinal)
            || Path.IsPathRooted(normalized))
        {
            return false;
        }

        var root = _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        directory = candidate;
        return true;
    }

    public static string Normalize(string path) =>
        path.Replace('\\', '/').Trim('/');

    private static string Str(JsonObject root, string name) =>
        root.TryGetPropertyValue(name, out var node)
        && node is JsonValue value
        && value.TryGetValue<string>(out var text)
            ? text
            : string.Empty;

    private static string Fallback(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static int CountOf(JsonObject root, string name)
    {
        if (!root.TryGetPropertyValue(name, out var node))
        {
            return 0;
        }

        return node switch
        {
            JsonArray array => array.Count,
            JsonObject obj => obj.Count,
            _ => 0
        };
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? string.Empty
            : string.Empty;

    private static IEnumerable<string> GetStrings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var item in property.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    yield return value.Trim();
                }
            }
        }
    }

    private static List<string> Strings(JsonObject root, string name)
    {
        var result = new List<string>();
        if (root.TryGetPropertyValue(name, out var node) && node is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonValue value && value.TryGetValue<string>(out var text)
                    && !string.IsNullOrWhiteSpace(text))
                {
                    result.Add(text.Trim());
                }
            }
        }

        return result;
    }
}
