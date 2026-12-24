/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;


namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Запись в виджет: только widget.json, только ключ preview, только по явной команде
/// (кнопка или API). Порядок: .backup исходника → запись блока → факт в историю.
/// Revert возвращает файл байт-в-байт из .backup. widget.html/css/js не трогаются.
/// </summary>
public static class Fixes
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Применение предложений правил (правила фиксируются в preview.rules).</summary>
    public static (bool Ok, string Message) Apply(
        WidgetRef widget,
        IReadOnlyList<FixSuggestion> suggestions,
        HistoryStore history)
    {
        if (suggestions.Count == 0)
        {
            return (false, "нет предложений для записи");
        }

        var patch = new JsonObject();
        foreach (var suggestion in suggestions)
        {
            foreach (var pair in suggestion.PreviewPatch)
            {
                patch[pair.Key] = pair.Value?.DeepClone();
            }
        }

        var rules = suggestions.Select(s => s.RuleId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return ApplyCore(
            widget,
            patch,
            string.Join(",", rules),
            rules,
            history);
    }

    /// <summary>
    /// Запись произвольного блока в preview (ориентация, заметка Основателя и т.п.).
    /// rules-список не трогается.
    /// </summary>
    public static (bool Ok, string Message) ApplyPatch(
        WidgetRef widget,
        JsonObject patch,
        string label,
        HistoryStore history) =>
        ApplyCore(widget, patch, label, Array.Empty<string>(), history);

    private static (bool Ok, string Message) ApplyCore(
        WidgetRef widget,
        JsonObject patch,
        string label,
        IReadOnlyList<string> rules,
        HistoryStore history)
    {
        var file = Path.Combine(widget.Folder, "widget.json");
        if (!File.Exists(file))
        {
            return (false, "widget.json не найден: " + file);
        }

        try
        {
            var backup = file + ".backup";
            File.Copy(file, backup, overwrite: true);

            var document = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                ?? new JsonObject();

            var preview = document["preview"] as JsonObject ?? new JsonObject();
            foreach (var pair in patch)
            {
                preview[pair.Key] = pair.Value?.DeepClone();
            }

            if (rules.Count > 0)
            {
                preview["rules"] = new JsonArray(rules.Select(rule => (JsonNode?)JsonValue.Create(rule)!).ToArray());
            }

            preview["fixedAt"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
            preview["by"] = "inspector/" + AppInfo.Version;
            document["preview"] = preview;

            File.WriteAllText(
                file,
                document.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }),
                Utf8NoBom);

            history.RecordFix(widget.Id, label, widget.Folder, backup, applied: true);
            Program.Log($"фикс: {widget.Path} ← {label}");
            return (true, $"preview записан: {Path.GetFileName(widget.Path)} ({label})");
        }
        catch (Exception ex)
        {
            return (false, "запись не удалась: " + ex.Message);
        }
    }

    public static (bool Ok, string Message) Revert(WidgetRef widget, HistoryStore history)
    {
        var file = Path.Combine(widget.Folder, "widget.json");
        var backup = file + ".backup";

        try
        {
            if (!File.Exists(backup))
            {
                return (false, "нет резервной копии: " + backup);
            }

            File.Copy(backup, file, overwrite: true);
            history.RecordFix(widget.Id, "revert", widget.Folder, backup, applied: false);
            Program.Log($"откат: {widget.Path} ← .backup");
            return (true, "виджет возвращён из .backup");
        }
        catch (Exception ex)
        {
            return (false, "откат не удался: " + ex.Message);
        }
    }
}
