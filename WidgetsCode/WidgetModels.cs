/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Widgets.Models;

/// <summary>Категория каталога: заголовок и список китов.</summary>
public sealed class CatalogCategory
{
    public string Title { get; init; } = string.Empty;

    public List<WidgetEntry> Widgets { get; init; } = new();
}

/// <summary>Строка каталога — один кит из папки widgets/.</summary>
public sealed class WidgetEntry
{
    public string Path { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    /// <summary>Что виджет умеет показывать: number, text, seg7, gauge, chart, control…</summary>
    public List<string> Display { get; init; } = new();

    public string DisplayText => Display.Count == 0 ? "—" : string.Join(", ", Display);
}

/// <summary>Ссылка проекта на виджет: project.ir.json → ui[].</summary>
public sealed record ProjectWidgetRef(string Id, string Title, string Page, string Tag);

/// <summary>Разобранный widget.json: каталожные поля плюс контракт runtime.</summary>
public sealed class WidgetDocument
{
    public string Path { get; init; } = string.Empty;

    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    public string Group { get; init; } = string.Empty;

    public string Purpose { get; init; } = string.Empty;

    public string How { get; init; } = string.Empty;

    public string Hint { get; init; } = string.Empty;

    public string Version { get; init; } = "1.0";

    public string License { get; init; } = "free";

    /// <summary>Версия стандарта паспорта: 1.0 (старый) или 2.0.</summary>
    public string Standard { get; init; } = "1.0";

    /// <summary>Жизненный цикл: draft / verified / approved (ready читается как verified).</summary>
    public string Status { get; init; } = "draft";

    /// <summary>Утверждён, но файлы изменились — нужна повторная приёмка.</summary>
    public bool Stale { get; init; }

    public string ApprovedHash { get; init; } = string.Empty;

    public List<string> Display { get; init; } = new();

    public int ParamsCount { get; init; }

    public int BindingsCount { get; init; }

    public int EventsCount { get; init; }

    public string DemoJson { get; init; } = string.Empty;

    public string PrettyJson { get; init; } = string.Empty;

    public JsonObject? Root { get; init; }
}
