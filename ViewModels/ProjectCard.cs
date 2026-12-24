/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>Прямоугольник мини-превью страницы панели (координаты уже в масштабе карточки).</summary>
public sealed class PreviewBox
{
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    public IBrush Brush { get; init; } = Brushes.Transparent;
}

/// <summary>Карточка проекта для стартовой страницы «Проекты».</summary>
public sealed class ProjectCard
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Board { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Metrics { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public IBrush StatusBrush { get; init; } = Brushes.Gray;
    public bool Ready { get; init; }
    public IReadOnlyList<PreviewBox> Tablet { get; init; } = Array.Empty<PreviewBox>();
    public IReadOnlyList<PreviewBox> Phone { get; init; } = Array.Empty<PreviewBox>();
    public string Directory { get; init; } = string.Empty;

    /// <summary>Открыт сейчас в студии — карточка получает синюю рамку и бейдж.</summary>
    public bool IsActive { get; init; }
    public IBrush CardBorderBrush { get; init; } = new SolidColorBrush(Color.Parse("#24344D"));
    public Thickness CardBorderThickness { get; init; } = new(1);

    /// <summary>Реальные скриншоты панели проекта (если лежат рядом с проектом).</summary>
    public Bitmap? TabletImage { get; init; }
    public Bitmap? PhoneImage { get; init; }
    public bool HasTabletImage => TabletImage is not null;
    public bool HasPhoneImage => PhoneImage is not null;

    // Метки проекта — из project.meta.json, без хардкода в интерфейсе.
    public string Category { get; init; } = "production";
    public string CategoryLabel => Category == "test" ? "Тестовый / базовые блоки" : "Рабочий проект";
    public IReadOnlyList<string> HardwareTags { get; init; } = Array.Empty<string>();
    public string TagsText => string.Join("  ·  ", HardwareTags);
    public string UpdatedText { get; init; } = string.Empty;
    public string BoardShort { get; init; } = string.Empty;

    // Размеры под выбранный масштаб страницы «Проекты».
    public double PreviewWidth { get; init; } = 440;
    public double PreviewHeight { get; init; } = 280;
    public double TabletWidth { get; init; } = 380;
    public double TabletHeight { get; init; } = 260;
    public double PhoneWidth { get; init; } = 140;
    public double PhoneHeight { get; init; } = 260;
    public int DescriptionMaxLines { get; init; } = 3;
}

/// <summary>
/// Собирает карточки проектов из живых файлов: project.ir.json (железо, логика, плата),
/// programs.json/device-settings.json (программы и настройки) и panel.json (мини-превью панели).
/// </summary>
public static class ProjectCards
{
    public static IReadOnlyList<ProjectCard> BuildAll(string? activeId = null, int scale = 1)
    {
        var cards = new List<ProjectCard>();
        foreach (var info in ProjectRegistry.List())
        {
            try
            {
                cards.Add(Build(info, activeId, scale));
            }
            catch
            {
                // один битый проект не должен ронять всю страницу
            }
        }

        return cards;
    }

    private static ProjectCard Build(ProjectInfo info, string? activeId, int scale)
    {
        var directory = info.Directory;
        var ir = ReadObject(Path.Combine(directory, "project.ir.json"));
        var requirements = ReadObject(Path.Combine(directory, "requirements.json"));
        // Программы и настройки живут в шаблоне проекта TemplateBuilder, а не в папке IR.
        var templatesDirectory = ExternalJsonService.ResolveSourceDirectory(info.Id);
        var programs = ReadObject(Path.Combine(directory, "programs.json"))
                       ?? (templatesDirectory.Length > 0
                           ? ReadObject(Path.Combine(templatesDirectory, "programs.json"))
                           : null);
        var settings = ReadObject(Path.Combine(directory, "device-settings.json"))
                       ?? (templatesDirectory.Length > 0
                           ? ReadObject(Path.Combine(templatesDirectory, "device-settings.json"))
                           : null);
        var panel = ReadObject(Path.Combine(directory, "panel.json"));
        var meta = ReadObject(Path.Combine(directory, "project.meta.json"));

        var title = Text(ir?["title"]) is { Length: > 0 } irTitle ? irTitle : info.Title;
        var board = Text(ir?["board"]?["name"]) is { Length: > 0 } boardName ? boardName : "Плата не задана";
        var description = FirstText(requirements?["description"], requirements?["summary"], requirements?["brief"], ir?["description"]);
        if (description.Length == 0)
        {
            description = FirstParagraphFromBrief(directory);
        }

        if (description.Length == 0)
        {
            description = "Проект SiaPLC-AiStudio · " + board;
        }

        var metaPurpose = Text(meta?["purpose"]);
        if (metaPurpose.Length > 0)
        {
            description = metaPurpose;
        }

        if (description.Length > 260)
        {
            description = description[..257].TrimEnd() + "…";
        }

        var hardware = Count(ir?["hardware"]);
        var logic = Count(ir?["logic"]);
        var programCount = Count(programs?["programs"]);
        var settingsCount = Count(settings?["settings"]);
        var metrics = string.Format(
            CultureInfo.InvariantCulture,
            "{0} компонентов · {1} блоков логики · {2} программ · {3} настроек",
            hardware, logic, programCount, settingsCount);

        // «Готов к прошивке» — только когда buildGate пропустил сборку (project.lock)
        // или IR явно разрешает сборку. Наличие generated/ само по себе не готовность.
        var buildAllowed = ir?["build"]?["allowed"] is JsonValue allowedValue
                            && allowedValue.TryGetValue<bool>(out var allowed)
                            && allowed;
        var metaReadiness = Text(meta?["readiness"]);
        var ready = metaReadiness == "ready"
                    || (metaReadiness.Length == 0 && (buildAllowed || File.Exists(Path.Combine(directory, "project.lock"))));

        var (tablet, phone) = BuildPreview(panel);
        var isActive = activeId is { Length: > 0 }
                       && info.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase);
        var tabletImage = LoadImage(directory, "preview-tablet.png", "tablet");
        var phoneImage = LoadImage(directory, "preview-phone.png", "phone");

        var category = Text(meta?["category"]) is { Length: > 0 } metaCategory ? metaCategory : "production";
        var tags = new List<string>();
        if (meta?["tags"] is JsonArray tagArray)
        {
            tags.AddRange(tagArray.Select(item => item?.GetValue<string>() ?? string.Empty)
                .Where(text => text.Length > 0));
        }

        var updatedText = string.Empty;
        var metaUpdated = Text(meta?["updated"]);
        if (metaUpdated.Length > 0)
        {
            updatedText = DateTime.TryParse(metaUpdated, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var updatedDate)
                ? "Обновлён " + updatedDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : "Обновлён " + metaUpdated;
        }

        var (previewW, previewH, tabletW, tabletH, phoneW, phoneH, descLines) = scale switch
        {
            0 => (300d, 170d, 250d, 150d, 92d, 150d, 2),
            2 => (620d, 400d, 540d, 370d, 200d, 370d, 4),
            _ => (440d, 280d, 380d, 260d, 140d, 260d, 3)
        };

        return new ProjectCard
        {
            Id = info.Id,
            Title = title,
            Board = board,
            Description = description,
            Metrics = metrics,
            Ready = ready,
            StatusText = ready ? "Готов к прошивке" : "В работе / Требует проверки",
            StatusBrush = new SolidColorBrush(Color.Parse(ready ? "#34D399" : "#FBBF24")),
            Tablet = tablet,
            Phone = phone,
            Directory = directory,
            IsActive = isActive,
            CardBorderBrush = new SolidColorBrush(Color.Parse(isActive ? "#3B82F6" : "#24344D")),
            CardBorderThickness = new Thickness(isActive ? 2 : 1),
            TabletImage = tabletImage,
            PhoneImage = phoneImage,
            Category = category,
            HardwareTags = tags,
            UpdatedText = updatedText,
            BoardShort = board,
            PreviewWidth = previewW,
            PreviewHeight = previewH,
            TabletWidth = tabletW,
            TabletHeight = tabletH,
            PhoneWidth = phoneW,
            PhoneHeight = phoneH,
            DescriptionMaxLines = descLines
        };
    }

    private static (IReadOnlyList<PreviewBox> Tablet, IReadOnlyList<PreviewBox> Phone) BuildPreview(JsonObject? panel)
    {
        var tablet = new List<PreviewBox>();
        var phone = new List<PreviewBox>();
        if (panel?["pages"] is not JsonObject pages)
        {
            return (DefaultPreview(), Array.Empty<PreviewBox>());
        }

        var order = panel["pageOrder"] as JsonArray;
        JsonObject? status = null;
        if (order is not null)
        {
            foreach (var item in order)
            {
                var id = item?.GetValue<string>();
                if (id is not null && pages[id] is JsonObject page && id == "status")
                {
                    status = page;
                    break;
                }
            }
        }

        status ??= order is null
            ? pages.OfType<KeyValuePair<string, JsonNode?>>().Select(pair => pair.Value as JsonObject).FirstOrDefault(p => p is not null)
            : null;
        if (status?["widgets"] is not JsonArray widgets)
        {
            return (DefaultPreview(), Array.Empty<PreviewBox>());
        }

        // Планшет: макет 1024×700, превью 250×150; телефон: 390×844, превью 92×150.
        const double tabletScale = 250.0 / 1024.0;
        const double phoneScale = 92.0 / 390.0;
        foreach (var node in widgets.OfType<JsonObject>())
        {
            var type = Text(node["type"]);
            var brush = BrushFor(type);
            if (node["layout"]?["tablet"] is JsonObject tabletLayout)
            {
                AddBox(tablet, tabletLayout, tabletScale, brush);
            }

            if (node["layout"]?["phone"] is JsonObject phoneLayout)
            {
                AddBox(phone, phoneLayout, phoneScale, brush);
            }
        }

        return tablet.Count == 0 ? (DefaultPreview(), phone) : (tablet, phone);
    }

    private static void AddBox(List<PreviewBox> target, JsonObject layout, double scale, IBrush brush)
    {
        var x = Number(layout["x"]);
        var y = Number(layout["y"]);
        var w = Number(layout["w"]);
        var h = Number(layout["h"]);
        if (!double.IsFinite(x) || !double.IsFinite(y) || w <= 0 || h <= 0)
        {
            return;
        }

        target.Add(new PreviewBox
        {
            X = Math.Round(x * scale, 1),
            Y = Math.Round(y * scale, 1),
            W = Math.Max(3, Math.Round(w * scale, 1)),
            H = Math.Max(3, Math.Round(h * scale, 1)),
            Brush = brush
        });
    }

    private static IReadOnlyList<PreviewBox> DefaultPreview() => new[]
    {
        new PreviewBox { X = 12, Y = 14, W = 150, H = 34, Brush = new SolidColorBrush(Color.Parse("#38BDF8")) },
        new PreviewBox { X = 12, Y = 56, W = 72, H = 76, Brush = new SolidColorBrush(Color.Parse("#34D399")) },
        new PreviewBox { X = 90, Y = 56, W = 72, H = 76, Brush = new SolidColorBrush(Color.Parse("#6366F1")) },
        new PreviewBox { X = 168, Y = 56, W = 70, H = 34, Brush = new SolidColorBrush(Color.Parse("#F59E0B")) },
        new PreviewBox { X = 168, Y = 96, W = 70, H = 36, Brush = new SolidColorBrush(Color.Parse("#64748B")) }
    };

    private static IBrush BrushFor(string type) => new SolidColorBrush(Color.Parse(type switch
    {
        "temperature_big" => "#38BDF8",
        "info_value" => "#22D3EE",
        "status_lamp" => "#34D399",
        "progress_bar" => "#6366F1",
        "step_timeline" => "#F59E0B",
        "action_button" => "#F43F5E",
        "hmi_form" => "#A78BFA",
        "hmi_list" => "#FB923C",
        "programs_board" => "#2DD4BF",
        "json_view" => "#94A3B8",
        "bench_panel" => "#FBBF24",
        _ => "#64748B"
    }));

    /// <summary>Скриншот панели из папки проекта: точное имя или любой png с ключевым словом.</summary>
    private static Bitmap? LoadImage(string directory, string exactName, string keyword)
    {
        var candidates = new List<string>
        {
            Path.Combine(directory, exactName),
            Path.Combine(directory, "screenshots", exactName),
            Path.Combine(directory, "docs", "screens", exactName)
        };

        foreach (var folder in new[]
                 {
                     Path.Combine(directory, "screenshots"),
                     Path.Combine(directory, "docs", "screens")
                 })
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            try
            {
                candidates.AddRange(Directory.EnumerateFiles(folder, "*.png")
                    .Where(file => Path.GetFileName(file).Contains(keyword, StringComparison.OrdinalIgnoreCase))
                    .Take(3));
            }
            catch
            {
                // папка недоступна — обойдёмся цветной схемой
            }
        }

        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return new Bitmap(candidate);
                }
            }
            catch
            {
                // битый файл — пробуем следующий
            }
        }

        return null;
    }

    /// <summary>Первый абзац brief.md — понятное описание задачи без markdown-заголовков.</summary>
    private static string FirstParagraphFromBrief(string directory)
    {
        try
        {
            var path = Path.Combine(directory, "brief.md");
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            var lines = File.ReadAllLines(path);
            var parts = new List<string>();
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    if (parts.Count > 0)
                    {
                        break;
                    }

                    continue;
                }

                if (line.Length == 0)
                {
                    if (parts.Count > 0)
                    {
                        break;
                    }

                    continue;
                }

                if (line.StartsWith("-", StringComparison.Ordinal) || line.StartsWith("*", StringComparison.Ordinal))
                {
                    line = line[1..].Trim();
                }

                parts.Add(line);
            }

            var text = string.Join(" ", parts)
                .Replace("**", string.Empty)
                .Replace("__", string.Empty)
                .Replace("`", string.Empty)
                .Replace("*", string.Empty)
                .Trim();
            return text;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static JsonObject? ReadObject(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
        }
        catch
        {
            return null;
        }
    }

    private static string FirstText(params JsonNode?[] nodes)
    {
        foreach (var node in nodes)
        {
            var text = Text(node);
            if (text.Length > 0)
            {
                return text;
            }
        }

        return string.Empty;
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    private static int Count(JsonNode? node) => node is JsonArray array ? array.Count : 0;

    private static double Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) ? number : double.NaN;
}
