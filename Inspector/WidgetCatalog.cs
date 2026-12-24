/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Адаптер каталога: одна и та же программа работает с тремя форматами корня.
///   Panel   — найден *.json с "format":"sia-panel/2": размеры из layout панели;
///   Catalog — widget.json с непустым sizes.tablet: клетки × CELL;
///   Generic — просто widget.html: дефолты 2×2, 4×2, 6×2.
/// </summary>
public sealed class WidgetCatalog
{
    private readonly List<WidgetRef> _widgets = new();
    private readonly List<JsonObject> _panels = new();
    private string _root = string.Empty;

    public string Root => _root;

    public string Format => Kind switch
    {
        CatalogFormat.Panel => "Панель",
        CatalogFormat.Catalog => "Каталог",
        _ => "Общий"
    };

    public string FormatKey => Kind switch
    {
        CatalogFormat.Panel => "panel",
        CatalogFormat.Catalog => "catalog",
        _ => "generic"
    };

    public CatalogFormat Kind { get; private set; } = CatalogFormat.Generic;

    public int Count => _widgets.Count;

    public IReadOnlyList<WidgetRef> All => _widgets;

    public IReadOnlyList<JsonObject> Panels => _panels;

    public string Error { get; private set; } = string.Empty;

    /// <summary>Перечитать корень и определить формат по содержимому.</summary>
    public void Load(string root, int cell)
    {
        _widgets.Clear();
        _panels.Clear();
        Error = string.Empty;

        if (string.IsNullOrWhiteSpace(root))
        {
            _root = string.Empty;
            return;
        }

        try
        {
            _root = Path.GetFullPath(root);
            if (!Directory.Exists(_root))
            {
                Error = "папка не найдена: " + root;
                Program.Log("каталог: " + Error);
                return;
            }

            var widgetsDir = Directory.Exists(Path.Combine(_root, "widgets"))
                ? Path.Combine(_root, "widgets")
                : _root;

            CollectPanels(_root);
            CollectWidgets(widgetsDir);

            if (_panels.Count > 0)
            {
                Kind = CatalogFormat.Panel;
            }
            else if (_widgets.Any(w => w.Meta.Sizes?["tablet"] is JsonObject tablet
                                       && ReadCells(tablet) is { } size && (size.W > 0 || size.H > 0)))
            {
                Kind = CatalogFormat.Catalog;
            }
            else
            {
                Kind = CatalogFormat.Generic;
            }

            Program.Log($"каталог: {_root} → {FormatKey}, виджетов {_widgets.Count}, панелей {_panels.Count}");
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Program.Log("каталог: " + ex.Message);
        }
    }

    public WidgetRef? Find(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _widgets.FirstOrDefault(w =>
                   w.Id.Equals(id, StringComparison.OrdinalIgnoreCase)
                   || w.Path.Equals(id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Случаи измерения: в каких размерах и с какими параметрами мерить виджет.</summary>
    public IReadOnlyList<PreviewCase> Cases(WidgetRef widget, int cell)
    {
        var cases = new List<PreviewCase>();

        switch (Kind)
        {
            case CatalogFormat.Catalog:
                AddCatalogCases(cases, widget, cell);
                break;
            case CatalogFormat.Panel:
                AddPanelCases(cases, widget, cell);
                break;
            default:
                AddGenericCases(cases, widget, cell);
                break;
        }

        if (cases.Count == 0)
        {
            AddGenericCases(cases, widget, cell);
        }

        return cases;
    }

    /// <summary>Дерево каталога для /api/tree: категории → группы → виджеты.</summary>
    public JsonArray TreeJson()
    {
        var categories = new JsonArray();
        var byCategory = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var widget in _widgets)
        {
            var categoryName = string.IsNullOrWhiteSpace(widget.Meta.Category)
                ? "Без категории"
                : widget.Meta.Category;
            if (!byCategory.TryGetValue(categoryName, out var category))
            {
                category = new JsonObject
                {
                    ["category"] = categoryName,
                    ["groups"] = new JsonArray()
                };
                byCategory[categoryName] = category;
                order.Add(categoryName);
            }

            var groups = category["groups"] as JsonArray ?? new JsonArray();
            var groupName = widget.Path.Contains('/')
                ? widget.Path[..widget.Path.IndexOf('/')]
                : "Без группы";
            JsonObject? group = groups.FirstOrDefault(node =>
                node is JsonObject existing
                && string.Equals(existing["group"]?.GetValue<string>(), groupName, StringComparison.OrdinalIgnoreCase)) as JsonObject;
            if (group is null)
            {
                group = new JsonObject
                {
                    ["group"] = groupName,
                    ["widgets"] = new JsonArray()
                };
                groups.Add(group);
            }

            (group["widgets"] as JsonArray ?? new JsonArray()).Add(new JsonObject
            {
                ["id"] = widget.Id,
                ["name"] = widget.Meta.Name,
                ["path"] = widget.Path
            });
        }

        foreach (var name in order)
        {
            categories.Add(byCategory[name]);
        }

        return categories;
    }

    private void CollectPanels(string root)
    {
        try
        {
            foreach (var file in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
            {
                if (file.EndsWith("widget.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject document
                        && string.Equals(
                            document["format"]?.GetValue<string>(),
                            "sia-panel/2",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        document["__file"] = file;
                        _panels.Add(document);
                    }
                }
                catch
                {
                    // не JSON — пропускаем
                }
            }
        }
        catch (Exception ex)
        {
            Program.Log("каталог (панели): " + ex.Message);
        }
    }

    private void CollectWidgets(string widgetsDir)
    {
        if (!Directory.Exists(widgetsDir))
        {
            return;
        }

        try
        {
            foreach (var html in Directory.GetFiles(widgetsDir, "widget.html", SearchOption.AllDirectories))
            {
                var folder = Path.GetDirectoryName(html) ?? widgetsDir;
                var jsonFile = Path.Combine(folder, "widget.json");
                var meta = File.Exists(jsonFile) ? ReadMeta(jsonFile) : EmptyMeta(folder);

                var relative = Path.GetRelativePath(widgetsDir, folder)
                    .Replace('\\', '/');
                var name = string.IsNullOrWhiteSpace(meta.Name)
                    ? Path.GetFileName(folder)
                    : meta.Name;

                _widgets.Add(new WidgetRef(
                    meta.Id.Length > 0 ? meta.Id : name,
                    relative.Length > 0 ? relative : name,
                    folder,
                    html,
                    meta));
            }
        }
        catch (Exception ex)
        {
            Program.Log("каталог (виджеты): " + ex.Message);
        }
    }

    private static WidgetMeta ReadMeta(string jsonFile)
    {
        try
        {
            var document = JsonNode.Parse(File.ReadAllText(jsonFile)) as JsonObject;
            if (document is null)
            {
                return EmptyMeta(Path.GetDirectoryName(jsonFile) ?? string.Empty);
            }

            return new WidgetMeta(
                document["id"]?.GetValue<string>() ?? string.Empty,
                document["name"]?.GetValue<string>() ?? string.Empty,
                document["category"]?.GetValue<string>() ?? string.Empty,
                document["status"]?.GetValue<string>() ?? string.Empty,
                document["sizes"] as JsonObject,
                document["demo"] as JsonObject,
                document["params"] as JsonObject,
                document["preview"] as JsonObject,
                document);
        }
        catch
        {
            return EmptyMeta(Path.GetDirectoryName(jsonFile) ?? string.Empty);
        }
    }

    private static WidgetMeta EmptyMeta(string folder) =>
        new(string.Empty, string.Empty, string.Empty, string.Empty, null, null, null, null, null);

    private void AddGenericCases(List<PreviewCase> cases, WidgetRef widget, int cell)
    {
        // Большая карточка сверху: вдвое больше основной (8×4 → 344×172).
        cases.Add(LargeCase(widget, cell, 4, 2));
        // Телефон — вертикально (86×172), как третья карточка в анализаторе.
        cases.Add(new PreviewCase(
            widget.Id + "@2x4", "phone", new BoxSize(2, 4, 2 * cell, 4 * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo));
        cases.Add(new PreviewCase(
            widget.Id + "@4x2", "tablet", new BoxSize(4, 2, 4 * cell, 2 * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo));
        cases.Add(new PreviewCase(
            widget.Id + "@6x2", "tablet", new BoxSize(6, 2, 6 * cell, 2 * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo));
        cases.Add(StripCase(widget, cell, 8));
    }

    /// <summary>
    /// «Большая» карточка: ровно в 2 раза больше основной (для 172×86 — 344×172).
    /// Показывается первой в анализаторе, чтобы видеть, как виджет выглядит крупно.
    /// </summary>
    private static PreviewCase LargeCase(WidgetRef widget, int cell, int cellsW, int cellsH)
    {
        var width = Math.Max(2, cellsW * 2);
        var height = Math.Max(2, cellsH * 2);
        return new PreviewCase(
            widget.Id + "@large", "large",
            new BoxSize(width, height, width * cell, height * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo);
    }

    /// <summary>
    /// «Полоса»: ниже планшета и длиннее его. Так удобно смотреть прогресс-бары,
    /// линейки, шкалы и длинные подписи — на обычной карточке 4×2 они обрезаются.
    /// </summary>
    private static PreviewCase StripCase(WidgetRef widget, int cell, int cellsW)
    {
        var width = Math.Max(4, cellsW);
        return new PreviewCase(
            widget.Id + "@strip", "strip",
            new BoxSize(width, 1, width * cell, cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo);
    }

    private void AddCatalogCases(List<PreviewCase> cases, WidgetRef widget, int cell)
    {
        var sizes = widget.Meta.Sizes;
        var tablet = ReadCells(sizes?["tablet"] as JsonObject);
        var phone = ReadCells(sizes?["phone"] as JsonObject);

        if (tablet.W <= 0)
        {
            tablet = (4, 2);
        }

        // Телефон — всегда вертикально: третья карточка в анализаторе выше, чем шире.
        // Записанное в widget.json горизонтальное или квадратное значение выпрямляем.
        if (phone.W <= 0 || phone.H <= 0)
        {
            phone = (2, 4);
        }
        else if (phone.H <= phone.W)
        {
            var width = Math.Clamp(Math.Min(phone.W, phone.H), 1, 2);
            phone = (width, Math.Max(4, phone.H));
        }

        // Самая первая, крупная карточка: вдвое больше планшетной (344×172 для 4×2).
        cases.Add(LargeCase(widget, cell, tablet.W, tablet.H));

        cases.Add(new PreviewCase(
            widget.Id + "@tablet", "tablet",
            new BoxSize(tablet.W, tablet.H, tablet.W * cell, tablet.H * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo));

        // «Полоса» сразу после основной карточки: ниже и длиннее — прогресс-бары
        // и длинные шкалы видно целиком.
        cases.Add(StripCase(widget, cell, Math.Max(8, tablet.W * 2)));

        cases.Add(new PreviewCase(
            widget.Id + "@phone", "phone",
            new BoxSize(phone.W, phone.H, phone.W * cell, phone.H * cell),
            FlattenQuery(widget.Meta.Demo), widget.Meta.Demo));
    }

    private void AddPanelCases(List<PreviewCase> cases, WidgetRef widget, int cell)
    {
        foreach (var panel in _panels)
        {
            if (panel["pages"] is not JsonArray pages)
            {
                continue;
            }

            var deviceSize = new Dictionary<string, (int W, int H)>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in new[] { "tablet", "phone" })
            {
                if (panel[name] is JsonObject device)
                {
                    deviceSize[name] = (
                        ReadInt(device["w"], 0),
                        ReadInt(device["h"], 0));
                }
            }

            foreach (var page in pages.OfType<JsonObject>())
            {
                if (page["widgets"] is not JsonArray widgets)
                {
                    continue;
                }

                var index = 0;
                foreach (var item in widgets.OfType<JsonObject>())
                {
                    index++;
                    var type = item["type"]?.GetValue<string>() ?? string.Empty;
                    if (!type.Equals(widget.Id, StringComparison.OrdinalIgnoreCase)
                        && !type.Equals(widget.Meta.Id, StringComparison.OrdinalIgnoreCase)
                        && !type.Equals(Path.GetFileName(widget.Folder), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var layout = item["layout"] as JsonObject;
                    var props = item["props"] as JsonObject;
                    foreach (var device in new[] { "tablet", "phone" })
                    {
                        var box = layout?[device] as JsonObject;
                        var width = ReadInt(box?["w"], deviceSize.TryGetValue(device, out var d) ? d.W : 0);
                        var height = ReadInt(box?["h"], deviceSize.TryGetValue(device, out var d2) ? d2.H : 0);
                        if (width <= 0 || height <= 0)
                        {
                            continue;
                        }

                        var query = FlattenQuery(props);
                        cases.Add(new PreviewCase(
                            $"{widget.Id}@{Path.GetFileNameWithoutExtension(panel["__file"]?.GetValue<string>() ?? "panel")}-p{index}-{device}",
                            device,
                            new BoxSize(
                                (int)Math.Max(1, Math.Round(width / (double)cell)),
                                (int)Math.Max(1, Math.Round(height / (double)cell)),
                                width,
                                height),
                            query,
                            props));
                    }
                }
            }
        }
    }

    private static (int W, int H) ReadCells(JsonObject? size)
    {
        if (size is null)
        {
            return (0, 0);
        }

        return (ReadInt(size["w"], 0), ReadInt(size["h"], 0));
    }

    private static int ReadInt(JsonNode? node, int fallback)
    {
        if (node is null)
        {
            return fallback;
        }

        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            // строка или дробь
        }

        try
        {
            return (int)Math.Round(node.GetValue<double>());
        }
        catch
        {
            return int.TryParse(node.ToString(), out var parsed) ? parsed : fallback;
        }
    }

    /// <summary>Скалярные поля объекта → query-строка "a=1&b=2" (URI-escaped).</summary>
    public static string FlattenQuery(JsonObject? source)
    {
        if (source is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (var pair in source)
        {
            if (pair.Value is JsonValue value && value.TryGetValue<string>(out var text))
            {
                parts.Add(Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(text));
            }
            else if (pair.Value is JsonValue number
                     && (number.TryGetValue<int>(out _) || number.TryGetValue<double>(out _)))
            {
                parts.Add(Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value.ToString()));
            }
            else if (pair.Value is JsonValue boolean && boolean.TryGetValue<bool>(out _))
            {
                parts.Add(Uri.EscapeDataString(pair.Key) + "=" + Uri.EscapeDataString(pair.Value.ToString()));
            }
        }

        return string.Join("&", parts);
    }
}
