/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Inspector;

public enum Severity
{
    Low,
    Medium,
    High
}

public enum CatalogFormat
{
    Catalog,
    Panel,
    Generic
}

public static class SeverityText
{
    public static string Of(Severity severity) => severity switch
    {
        Severity.High => "high",
        Severity.Medium => "med",
        _ => "low"
    };
}

/// <summary>Шапка виджета из widget.json: общая часть для коллекции-каталога и панели.</summary>
public sealed record WidgetMeta(
    string Id,
    string Name,
    string Category,
    string Status,
    JsonObject? Sizes,
    JsonObject? Demo,
    JsonObject? Params,
    JsonObject? Preview,
    JsonObject? Raw);

/// <summary>Виджет на диске: путь относительно корня, папка, html-файл, метаданные.</summary>
public sealed record WidgetRef(string Id, string Path, string Folder, string Html, WidgetMeta Meta);

/// <summary>Размер бокса: клетки и пиксели (CELL=43 → 4×2 = 172×86).</summary>
public sealed record BoxSize(int CellsW, int CellsH, int PxW, int PxH)
{
    public int Area => PxW * PxH;

    public string Label => $"{PxW}×{PxH}";

    public string CellsLabel => $"{CellsW}×{CellsH}";
}

/// <summary>Прямоугольник «чернил» внутри ячейки (px, от левого верхнего угла вьюпорта).</summary>
public sealed record InkBox(double X, double Y, double W, double H)
{
    public double Area => W * H;
}

/// <summary>DOM-метрики одной ячейки, собранные харнессом в реальном движке.</summary>
public sealed record DomMetrics(
    int RenderedChildren,
    InkBox Ink,
    double InkShare,
    int ScrollOverflowX,
    int ScrollOverflowY,
    int ClippedElements,
    string HtmlBg,
    string BodyBg,
    string RootBg,
    bool AnyFill,
    int SmallFonts,
    int LowContrastTexts,
    string CaptionText,
    bool CaptionDup,
    string[] ResourceErrors,
    string[] ConsoleErrors);

/// <summary>Пиксельные метрики (этап пиксельной аналитики; в MVP заполняются по мере готовности).</summary>
public sealed record PixelMetrics(double WhiteShare, double InkShare, InkBox InkInCell, double MeanLuma);

/// <summary>Случай измерения: размер + параметры (каждое появление виджета в панели — свой случай).</summary>
public sealed record PreviewCase(string Id, string Device, BoxSize Size, string Query, JsonObject? Props);

public sealed record FixSuggestion(
    string RuleId,
    string Description,
    JsonObject PreviewPatch,
    bool Automatic);

public sealed record Issue(
    string RuleId,
    Severity Severity,
    string Title,
    string Detail,
    IReadOnlyDictionary<string, double> Metrics,
    string Evidence);

public sealed record ScanResult(
    string WidgetId,
    string ScanId,
    DateTimeOffset At,
    IReadOnlyList<BoxSize> Sizes,
    IReadOnlyList<Issue> Issues,
    FixSuggestion? Fix);

/// <summary>Состояние одного прогона: замер ячеек → правила → отчёт.</summary>
public sealed class ScanJob
{
    public string Id { get; init; } = string.Empty;

    public string Root { get; init; } = string.Empty;

    /// <summary>queued | measuring | rules | done | failed</summary>
    public string State { get; set; } = "queued";

    public int TotalCells { get; set; }

    public int DoneCells { get; set; }

    public int Widgets { get; set; }

    public string Error { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;

    public IReadOnlyList<ScanResult> Results { get; set; } = Array.Empty<ScanResult>();

    public string ReportFile { get; set; } = string.Empty;

    public string GridPng { get; set; } = string.Empty;
}

/// <summary>Ячейка сетки харнесса: один виджет в одном размере.</summary>
public sealed class HarnessCell
{
    public string Id { get; init; } = string.Empty;

    public string WidgetId { get; init; } = string.Empty;

    public string Path { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Device { get; init; } = "tablet";

    public string Url { get; init; } = string.Empty;

    public string Query { get; init; } = string.Empty;

    public int W { get; init; }

    public int H { get; init; }

    public JsonObject? Props { get; init; }

    public string? CaptionName { get; init; }

    /// <summary>Ячейка для режима «Обзор»: одна карточка на виджет.</summary>
    public bool Overview { get; set; }
}

/// <summary>
/// Хост харнесса — окно с WebView2. В GUI-режиме это видимая панель превью,
/// в headless — скрытое окно-хост.
/// </summary>
public interface IHarnessHost
{
    bool IsReady { get; }

    Task NavigateToAsync(string url);

    Task<byte[]> CapturePreviewPngAsync();
}
