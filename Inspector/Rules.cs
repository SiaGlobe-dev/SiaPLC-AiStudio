/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;


namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Правила R01–R11 (виджет) и P01–P06 (панель). Правила ничего не пишут на диск:
/// результат — Issue и FixSuggestion, запись — только через Fixes по явной команде.
/// </summary>
public static class Rules
{
    public sealed record CaseMetrics(PreviewCase Case, DomMetrics Metrics);

    public static IReadOnlyList<Issue> EvaluateWidget(
        WidgetRef widget,
        IReadOnlyList<CaseMetrics> measured,
        InspectorSettings settings,
        string evidenceFolder)
    {
        var issues = new List<Issue>();
        if (measured.Count == 0)
        {
            return issues;
        }

        var settings2 = settings;
        var minInk = measured.Min(m => m.Metrics.InkShare);
        var anyTransparentBackground = measured.Any(m =>
            IsTransparent(m.Metrics.BodyBg) && !m.Metrics.AnyFill);
        var fit = measured.Where(m => m.Metrics.Ink.Area > 0)
            .Select(m => Math.Sqrt(m.Case.Size.Area / Math.Max(1.0, m.Metrics.Ink.Area)))
            .ToList();
        var averageFit = fit.Count > 0 ? fit.Average() : 0;
        var overflows = measured.Where(m =>
                m.Metrics.Ink.W > 0 && (
                    m.Metrics.Ink.X < -2 || m.Metrics.Ink.Y < -2
                    || m.Metrics.Ink.X + m.Metrics.Ink.W > m.Case.Size.PxW + 2
                    || m.Metrics.Ink.Y + m.Metrics.Ink.H > m.Case.Size.PxH + 2))
            .ToList();
        var scroll = measured.Where(m => m.Metrics.ScrollOverflowX > 0 || m.Metrics.ScrollOverflowY > 0).ToList();
        var captionDup = measured.FirstOrDefault(m => m.Metrics.CaptionDup);
        var smallFonts = measured.Sum(m => m.Metrics.SmallFonts);
        var lowContrast = measured.Sum(m => m.Metrics.LowContrastTexts);
        var errors = measured.SelectMany(m => m.Metrics.ResourceErrors).Distinct().ToList();
        var console = measured.SelectMany(m => m.Metrics.ConsoleErrors).Distinct().ToList();
        var empty = measured.All(m => m.Metrics.RenderedChildren == 0 || m.Metrics.InkShare == 0);

        // R01 — нет своего фона → белый холст.
        if (settings2.IsRuleEnabled("R01") && anyTransparentBackground && minInk < 0.9)
        {
            issues.Add(new Issue(
                "R01",
                minInk < 0.5 ? Severity.High : Severity.Medium,
                "Белый холст",
                "html/body прозрачные и фон не нарисован — вокруг чернил белое поле.",
                new Dictionary<string, double> { ["whiteShare"] = Math.Round(1 - minInk, 3), ["inkShare"] = Math.Round(minInk, 3) },
                "фон: " + measured[0].Metrics.BodyBg + ", чернила " + (1 - minInk) * 100 + "%"));
        }

        // R02 — контент слишком мелкий в ячейке.
        var inkThreshold = settings2.Threshold("R02.inkShare", 0.15);
        if (settings2.IsRuleEnabled("R02") && (minInk < inkThreshold || averageFit >= 2.0))
        {
            issues.Add(new Issue(
                "R02",
                Severity.Medium,
                "Контент не заполняет ячейку",
                $"Чернила занимают {minInk * 100:0.#}% ячейки — виджет выглядит мелким (fit {averageFit:0.##}).",
                new Dictionary<string, double> { ["inkShare"] = Math.Round(minInk, 3), ["fit"] = Math.Round(averageFit, 2) },
                "чернила " + (minInk * 100) + "%, fit " + averageFit));
        }

        // R03 — чернила выходят за ячейку (обрезается).
        if (settings2.IsRuleEnabled("R03") && overflows.Count > 0)
        {
            var worst = overflows.OrderByDescending(m =>
                Math.Max(
                    m.Metrics.Ink.X + m.Metrics.Ink.W - m.Case.Size.PxW,
                    m.Metrics.Ink.Y + m.Metrics.Ink.H - m.Case.Size.PxH)).First();
            issues.Add(new Issue(
                "R03",
                Severity.High,
                "Контент обрезается",
                $"Чернила выходят за границу ячейки {worst.Case.Size.PxW}×{worst.Case.Size.PxH}.",
                new Dictionary<string, double>
                {
                    ["overflowX"] = Math.Round(Math.Max(0, worst.Metrics.Ink.X + worst.Metrics.Ink.W - worst.Case.Size.PxW), 1),
                    ["overflowY"] = Math.Round(Math.Max(0, worst.Metrics.Ink.Y + worst.Metrics.Ink.H - worst.Case.Size.PxH), 1)
                },
                "чернила " + worst.Metrics.Ink.W + "×" + worst.Metrics.Ink.H + " при ячейке " + worst.Case.Size.Label));
        }

        // R04 — внутренняя прокрутка.
        if (settings2.IsRuleEnabled("R04") && scroll.Count > 0)
        {
            var worst = scroll.OrderByDescending(m =>
                Math.Max(m.Metrics.ScrollOverflowX, m.Metrics.ScrollOverflowY)).First();
            issues.Add(new Issue(
                "R04",
                Severity.Medium,
                "Полоса прокрутки внутри виджета",
                "Контент не помещается: внутри появляется прокрутка.",
                new Dictionary<string, double>
                {
                    ["scrollX"] = worst.Metrics.ScrollOverflowX,
                    ["scrollY"] = worst.Metrics.ScrollOverflowY
                },
                "прокрутка X+" + worst.Metrics.ScrollOverflowX + " Y+" + worst.Metrics.ScrollOverflowY));
        }

        // R05 — дубль подписи.
        if (settings2.IsRuleEnabled("R05") && captionDup is not null)
        {
            issues.Add(new Issue(
                "R05",
                Severity.Low,
                "Дубль подписи",
                "Подпись внутри виджета повторяет название карточки.",
                new Dictionary<string, double> { ["dup"] = 1 },
                "подпись «" + captionDup.Metrics.CaptionText + "» = название"));
        }

        // R06 — нет метаданных размера.
        if (settings2.IsRuleEnabled("R06") && widget.Meta.Sizes is null)
        {
            issues.Add(new Issue(
                "R06",
                Severity.Medium,
                "Нет метаданных размера",
                "В widget.json нет sizes.tablet — просмотрщик не знает размер виджета.",
                new Dictionary<string, double> { ["missing"] = 1 },
                "sizes отсутствует"));
        }

        // R07 — мелкий или неконтрастный текст.
        if (settings2.IsRuleEnabled("R07") && (smallFonts > 0 || lowContrast > 0))
        {
            issues.Add(new Issue(
                "R07",
                Severity.Medium,
                "Мелкий или неконтрастный текст",
                "Есть текст мельче порога или со слабым контрастом к фону.",
                new Dictionary<string, double> { ["smallFonts"] = smallFonts, ["lowContrast"] = lowContrast },
                "мелких " + smallFonts + ", неконтрастных " + lowContrast));
        }

        // R08 — виджет не отрисовался.
        if (settings2.IsRuleEnabled("R08") && empty)
        {
            issues.Add(new Issue(
                "R08",
                Severity.High,
                "Виджет не отрисовался",
                "Пустой контент: нет элементов и нет чернил ни в одном размере.",
                new Dictionary<string, double> { ["rendered"] = measured[0].Metrics.RenderedChildren },
                "элементов " + measured[0].Metrics.RenderedChildren + ", чернил 0"));
        }

        // R09 — битые ресурсы или ошибки JS.
        if (settings2.IsRuleEnabled("R09") && (errors.Count > 0 || console.Count > 0))
        {
            issues.Add(new Issue(
                "R09",
                Severity.High,
                "Битые ресурсы или ошибки JS",
                "Ресурсы со статусом 4xx/5xx или исключения в скриптах.",
                new Dictionary<string, double> { ["resourceErrors"] = errors.Count, ["jsErrors"] = console.Count },
                string.Join("; ", errors.Concat(console).Take(4))));
        }

        // R11 — метрика расходится между размерами.
        var shares = measured.Where(m => m.Metrics.InkShare > 0).Select(m => m.Metrics.InkShare).ToList();
        if (settings2.IsRuleEnabled("R11") && shares.Count >= 2)
        {
            var spread = shares.Max() / Math.Max(0.001, shares.Min());
            if (spread > 1.4)
            {
                issues.Add(new Issue(
                    "R11",
                    Severity.Low,
                    "Нестабильная вёрстка",
                    "Заполнение ячейки расходится между размерами более чем на 40%.",
                    new Dictionary<string, double> { ["spread"] = Math.Round(spread, 2) },
                    "разброс ×" + Math.Round(spread, 2)));
            }
        }

        return issues;
    }

    /// <summary>Проверки панели P01–P06 (только для коллекции Panel).</summary>
    public static IReadOnlyList<Issue> EvaluatePanel(JsonObject panel, WidgetCatalog catalog, InspectorSettings settings)
    {
        var issues = new List<Issue>();
        var panelName = Path.GetFileNameWithoutExtension(panel["__file"]?.GetValue<string>() ?? "панель");

        if (panel["pages"] is not JsonArray pages)
        {
            return issues;
        }

        foreach (var page in pages.OfType<JsonObject>())
        {
            var pageId = page["id"]?.GetValue<string>() ?? "страница";
            if (page["widgets"] is not JsonArray widgets)
            {
                if (settings.IsRuleEnabled("P06"))
                {
                    issues.Add(new Issue("P06", Severity.Low, "Пустая страница",
                        $"Страница «{pageId}» без виджетов.",
                        new Dictionary<string, double> { ["widgets"] = 0 },
                        "страница пустая"));
                }

                continue;
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in new[] { "tablet", "phone" })
            {
                var boxes = new List<(string Id, string Type, int X, int Y, int W, int H)>();
                foreach (var item in widgets.OfType<JsonObject>())
                {
                    var id = item["id"]?.GetValue<string>() ?? string.Empty;
                    var type = item["type"]?.GetValue<string>() ?? string.Empty;
                    var layout = (item["layout"] as JsonObject)?[device] as JsonObject;
                    var x = ReadInt(layout?["x"], 0);
                    var y = ReadInt(layout?["y"], 0);
                    var w = ReadInt(layout?["w"], 0);
                    var h = ReadInt(layout?["h"], 0);

                    if (id.Length == 0)
                    {
                        id = type + "@" + boxes.Count;
                    }

                    boxes.Add((id, type, x, y, w, h));
                }

                var deviceSize = (panel[device] as JsonObject) is { } size
                    ? (W: ReadInt(size["w"], 0), H: ReadInt(size["h"], 0))
                    : (W: 0, H: 0);

                // P01 — пересечения.
                if (settings.IsRuleEnabled("P01"))
                {
                    for (var i = 0; i < boxes.Count; i++)
                    {
                        for (var j = i + 1; j < boxes.Count; j++)
                        {
                            var a = boxes[i];
                            var b = boxes[j];
                            var overlapX = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
                            var overlapY = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
                            if (overlapX * overlapY > 16)
                            {
                                issues.Add(new Issue("P01", Severity.High, "Боксы пересекаются",
                                    $"«{a.Type}» × «{b.Type}» пересекаются на странице «{pageId}» ({device}).",
                                    new Dictionary<string, double> { ["area"] = overlapX * overlapY },
                                    "пересечение " + overlapX + "×" + overlapY));
                            }
                        }
                    }
                }

                // P02 — выход за пределы устройства.
                if (settings.IsRuleEnabled("P02") && deviceSize.W > 0)
                {
                    foreach (var box in boxes)
                    {
                        if (box.X < 0 || box.Y < 0
                            || box.X + box.W > deviceSize.W
                            || box.Y + box.H > deviceSize.H)
                        {
                            issues.Add(new Issue("P02", Severity.High, "Бокс за пределами устройства",
                                $"«{box.Type}» выходит за экран {device} ({deviceSize.W}×{deviceSize.H}).",
                                new Dictionary<string, double> { ["x"] = box.X, ["y"] = box.Y },
                                "бокс " + box.W + "×" + box.H + " на " + box.X + "," + box.Y));
                        }
                    }
                }

                // P04 — дубликат id.
                if (settings.IsRuleEnabled("P04"))
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var box in boxes)
                    {
                        if (box.Id.Length > 0 && !seen.Add(box.Id))
                        {
                            issues.Add(new Issue("P04", Severity.Medium, "Дубликат id",
                                $"id «{box.Id}» повторяется на странице «{pageId}».",
                                new Dictionary<string, double> { ["dup"] = 1 },
                                "id " + box.Id));
                        }
                    }
                }

                // P05 — слишком маленький бокс.
                if (settings.IsRuleEnabled("P05"))
                {
                    foreach (var box in boxes)
                    {
                        if ((box.W > 0 && box.H > 0) && (box.W < 80 || box.H < 40))
                        {
                            issues.Add(new Issue("P05", Severity.Medium, "Бокс меньше читаемого",
                                $"«{box.Type}» — {box.W}×{box.H}: слишком мал для чтения.",
                                new Dictionary<string, double> { ["w"] = box.W, ["h"] = box.H },
                                box.W + "×" + box.H));
                        }
                    }
                }

                // P03 — неизвестный тип.
                if (settings.IsRuleEnabled("P03"))
                {
                    foreach (var box in boxes)
                    {
                        if (catalog.Find(box.Type) is null)
                        {
                            issues.Add(new Issue("P03", Severity.High, "Неизвестный тип виджета",
                                $"«{box.Type}» нет в каталоге папки.",
                                new Dictionary<string, double> { ["missing"] = 1 },
                                "type " + box.Type));
                        }
                    }
                }

                // P06 — виджет без props.
                if (settings.IsRuleEnabled("P06"))
                {
                    var index = 0;
                    foreach (var item in widgets.OfType<JsonObject>())
                    {
                        index++;
                        if (item["props"] is null)
                        {
                            issues.Add(new Issue("P06", Severity.Low, "Виджет без параметров",
                                $"Виджет #{index} на странице «{pageId}» без props — покажет дефолт.",
                                new Dictionary<string, double> { ["props"] = 0 },
                                "props отсутствует"));
                        }
                    }
                }

                _ = ids;
            }
        }

        return issues;
    }

    /// <summary>Предложение исправления для правила (только блок preview в widget.json).</summary>
    public static FixSuggestion? Suggest(
        Issue issue,
        IReadOnlyList<CaseMetrics> measured,
        InspectorSettings settings)
    {
        switch (issue.RuleId)
        {
            case "R01":
                return new FixSuggestion(
                    "R01",
                    "Задать фон холста виджета: preview.canvas = \"#0d1626\".",
                    new JsonObject { ["canvas"] = "#0d1626" },
                    false);

            case "R02":
            {
                var fit = measured.Where(m => m.Metrics.Ink.Area > 0)
                    .Select(m => Math.Sqrt(m.Case.Size.Area / Math.Max(1.0, m.Metrics.Ink.Area)))
                    .DefaultIfEmpty(1).Average();
                var k = Math.Round(Math.Clamp(fit * 0.95, 1.05, 8.0), 2);
                return new FixSuggestion(
                    "R02",
                    $"Увеличить контент: preview.fit = {k}.",
                    new JsonObject { ["fit"] = k },
                    false);
            }

            case "R03":
            {
                var worst = measured.OrderByDescending(m =>
                    Math.Max(
                        m.Metrics.Ink.X + m.Metrics.Ink.W - m.Case.Size.PxW,
                        m.Metrics.Ink.Y + m.Metrics.Ink.H - m.Case.Size.PxH)).FirstOrDefault();
                var k = 0.9;
                if (worst is not null && worst.Metrics.Ink.W > 0)
                {
                    k = Math.Round(Math.Clamp(
                        Math.Min(
                            worst.Case.Size.PxW / (double)worst.Metrics.Ink.W,
                            worst.Case.Size.PxH / (double)worst.Metrics.Ink.H) * 0.95,
                        0.3, 0.98), 2);
                }

                return new FixSuggestion(
                    "R03",
                    $"Уменьшить контент и обрезать: preview.fit = {k}, preview.clip = true.",
                    new JsonObject { ["fit"] = k, ["clip"] = true },
                    false);
            }

            case "R04":
                return new FixSuggestion(
                    "R04",
                    "Обрезать контент границей ячейки: preview.clip = true.",
                    new JsonObject { ["clip"] = true },
                    false);

            case "R05":
                return new FixSuggestion(
                    "R05",
                    "Скрыть внутреннюю подпись: preview.hideCaption = true.",
                    new JsonObject { ["hideCaption"] = true },
                    false);

            case "R06":
            {
                var sample = measured.FirstOrDefault();
                var cellsW = 4;
                if (sample is not null && sample.Metrics.Ink.W > 0)
                {
                    var aspect = sample.Metrics.Ink.W / Math.Max(1.0, sample.Metrics.Ink.H);
                    cellsW = Math.Clamp((int)Math.Round(aspect * 2), 1, 12);
                }

                return new FixSuggestion(
                    "R06",
                    $"Предложить размер по соотношению чернил: preview.size = \"{cellsW}x2\".",
                    new JsonObject { ["size"] = cellsW + "x2" },
                    false);
            }

            case "R07":
                return new FixSuggestion(
                    "R07",
                    "Укрупнить текст: preview.fit = 1.3.",
                    new JsonObject { ["fit"] = 1.3 },
                    false);

            default:
                return null;
        }
    }

    internal static bool IsTransparent(string color)
    {
        var text = color?.Trim().ToLowerInvariant() ?? "transparent";
        return text is "transparent" or "rgba(0, 0, 0, 0)" or "rgba(0,0,0,0)";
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
            return int.TryParse(node.ToString(), out var parsed) ? parsed : fallback;
        }
    }
}
