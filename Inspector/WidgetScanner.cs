/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;


namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Оркестрация скана: строит сетку ячеек (виджет × случай), отдаёт спецификацию
/// серверу, навигирует харнесс, ждёт DOM-метрики по HTTP, гоняет правила и
/// складывает результат в ScanJob. Ничего не пишет в файлы виджетов.
/// </summary>
public sealed class WidgetScanner
{
    private readonly InspectorCore _core;
    private readonly object _lock = new();
    private readonly Dictionary<string, JsonObject> _receivedRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HarnessCell> _cells = new();
    private readonly Dictionary<string, PreviewCase> _caseByCell = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Rules.CaseMetrics>> _measured = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _nameByWidget = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loggedJsErrors = new(StringComparer.Ordinal);
    private string _onlyWidget = string.Empty;
    private ScanJob? _job;
    private string[] _rulesFilter = Array.Empty<string>();
    private DateTime _startedAt;
    private bool _finalized;

    public WidgetScanner(InspectorCore core)
    {
        _core = core;
    }

    public ScanJob? CurrentJob => _job;

    public bool Busy
    {
        get
        {
            lock (_lock)
            {
                return _job is not null && _job.State is "queued" or "measuring" or "rules";
            }
        }

    }
    public IReadOnlyList<Rules.CaseMetrics> MeasuredOf(string widgetId) =>
        _measured.TryGetValue(widgetId, out var list) ? list : Array.Empty<Rules.CaseMetrics>();

    public ScanJob? Start(IReadOnlyList<string>? rules, string? onlyWidget = null)
    {
        lock (_lock)
        {
            if (Busy)
            {
                // Пользователь просит новый прогон: старый прерываем, а не игнорируем.
                Cancel("скан перезапущен новым запросом");
            }

            var root = _core.EffectiveRoot;
            if (root.Length == 0)
            {
                _job = new ScanJob
                {
                    Id = NewJobId(),
                    Root = string.Empty,
                    State = "failed",
                    Error = "папка виджетов не выбрана"
                };
                _core.Events.Add("scan", "скан не начался: папка не выбрана");
                _core.RaiseScanFinished(_job);
                return _job;
            }

            _rulesFilter = rules?.Where(r => r.Length > 0).ToArray() ?? Array.Empty<string>();
            _receivedRows.Clear();
            _measured.Clear();
            _nameByWidget.Clear();
            _caseByCell.Clear();
            _cells.Clear();
            _loggedJsErrors.Clear();
            _finalized = false;

            _onlyWidget = onlyWidget ?? string.Empty;
            BuildSpecCells();

            // Скан измеряет ОДНУ карточку на виджет (обзорную), а не все варианты:
            // «9 виджетов в папке = 9 ячеек». Остальные варианты — только для показа.
            var scanCells = _cells.Where(cell => cell.Overview).ToList();

            _job = new ScanJob
            {
                Id = NewJobId(),
                Root = root,
                State = "measuring",
                Widgets = _nameByWidget.Count,
                TotalCells = scanCells.Count
            };
            _startedAt = DateTime.Now;

            _core.Server.SetSpec(_job.Id, scanCells);
            _core.Events.Add("scan", $"скан начат: {_job.Widgets} виджетов, {scanCells.Count} ячеек");
            _core.RaiseScanStarted(_job);

            if (_core.HostReady)
            {
                NavigateHarness();
            }

            _ = Task.Run(WaitLoopAsync);
            return _job;
        }
    }

    /// <summary>Прервать идущий прогон (смена корня, новый запрос). Файлы не трогаются.</summary>
    public void Cancel(string reason)
    {
        ScanJob? job;
        lock (_lock)
        {
            job = _job;
            if (job is null || job.State is "done" or "failed")
            {
                return;
            }

            job.State = "failed";
            job.Error = reason;
            _finalized = true;
        }

        _core.Events.Add("scan", "скан прерван: " + reason);
        _core.RaiseScanFinished(job);
    }

    /// <summary>Харнесс прислал батч метрик (HTTP POST /api/metrics).</summary>
    public void ConsumeMetrics(string jobId, JsonArray cells)
    {
        lock (_lock)
        {
            if (_job is null || !_job.Id.Equals(jobId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            foreach (var node in cells)
            {
                if (node is not JsonObject row)
                {
                    continue;
                }

                var id = row["id"]?.GetValue<string>() ?? string.Empty;
                if (id.Length > 0 && !_receivedRows.ContainsKey(id))
                {
                    _receivedRows[id] = row;
                }

                LogCellJsErrors(row);
            }

            _job.DoneCells = _receivedRows.Count;
            _core.RaiseScanProgress(_job);
        }
    }

    /// <summary>
    /// Ошибки JS из батча метрик — сразу в logs\app.log (не дожидаясь конца скана):
    /// зонд кладёт их в consoleErrors ячейки, включая ошибки на загрузке виджета.
    /// </summary>
    private void LogCellJsErrors(JsonObject row)
    {
        if (row["consoleErrors"] is not JsonArray errors || errors.Count == 0)
        {
            return;
        }

        var widgetId = row["widgetId"]?.GetValue<string>() ?? string.Empty;
        foreach (var node in errors)
        {
            var text = node?.GetValue<string>() ?? string.Empty;
            if (text.Length == 0 || !_loggedJsErrors.Add(widgetId + "|" + text))
            {
                continue;
            }

            if (_loggedJsErrors.Count <= 500)
            {
                Program.Log($"js[{widgetId}]: {text}");
            }
            else if (_loggedJsErrors.Count == 501)
            {
                Program.Log("js: дальше ошибки не пишу — все они есть в report.json");
            }
        }
    }

    /// <summary>Окно-хост подняло WebView2: если идёт скан — навигируем харнесс.</summary>
    public void NotifyHostReady()
    {
        lock (_lock)
        {
            if (Busy && _job?.State == "measuring")
            {
                NavigateHarness();
            }
        }
    }

    private void NavigateHarness()
    {
        try
        {
            var host = _core.MeasureHost ?? _core.HarnessHost;
            if (host is not null && _core.Server.Started)
            {
                // Уникальный ?scan= на каждый прогон: всегда свежая навигация,
                // а не Reload (Reload на скрытой панели не перечитывает страницу).
                _ = host.NavigateToAsync(
                    _core.Server.BaseUrl + "/__harness/index.html?scan=" + (_job?.Id ?? "x"));
            }
        }
        catch (Exception ex)
        {
            Program.Log("скан (навигация): " + ex.Message);
        }
    }

    /// <summary>
    /// Сетка ячеек текущего каталога (виджет × случай, с флагами обзора).
    /// Используется и для скана, и для «выставочной» спецификации галереи
    /// до первого скана.
    /// </summary>
    public IReadOnlyList<HarnessCell> BuildSpecCells()
    {
        var settings = _core.Settings;

        // Всегда строим заново: повторный вызов (галерея → скан → галерея)
        // не должен накапливать ячейки.
        _nameByWidget.Clear();
        _caseByCell.Clear();
        _cells.Clear();

        foreach (var widget in _core.Catalog.All)
        {
            if (_onlyWidget.Length > 0 && !string.Equals(widget.Id, _onlyWidget, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _nameByWidget[widget.Id] = widget.Meta.Name.Length > 0
                ? widget.Meta.Name
                : Path.GetFileName(widget.Folder);

            foreach (var previewCase in _core.Catalog.Cases(widget, settings.Cell))
            {
                var cellId = widget.Id + "|" + previewCase.Id;
                var url = "/files/" + string.Join(
                    "/",
                    widget.Path.Split('/', StringSplitOptions.RemoveEmptyEntries)
                        .Select(Uri.EscapeDataString)) + "/widget.html";

                _cells.Add(new HarnessCell
                {
                    Id = cellId,
                    WidgetId = widget.Id,
                    Path = widget.Path,
                    Name = _nameByWidget[widget.Id],
                    Device = previewCase.Device,
                    Url = url,
                    Query = previewCase.Query,
                    W = previewCase.Size.PxW,
                    H = previewCase.Size.PxH,
                    Props = previewCase.Props,
                    CaptionName = widget.Meta.Name
                });
                _caseByCell[cellId] = previewCase;
            }
        }

        // Режим «Обзор»: одна карточка на виджет (предпочтительно планшетный случай).
        foreach (var group in _cells.GroupBy(cell => cell.WidgetId))
        {
            var chosen = group.FirstOrDefault(cell =>
                             cell.Device.Equals("tablet", StringComparison.OrdinalIgnoreCase))
                         ?? group.First();
            chosen.Overview = true;
        }

        return _cells;
    }

    private async Task WaitLoopAsync()
    {
        var timeout = TimeSpan.FromSeconds(240);
        while (true)
        {
            lock (_lock)
            {
                if (_job is null || _job.State != "measuring")
                {
                    return;
                }

                if (_receivedRows.Count >= _job.TotalCells || DateTime.Now - _startedAt > timeout)
                {
                    break;
                }
            }

            await Task.Delay(300);
        }

        FinalizeScan();
    }

    private void FinalizeScan()
    {
        ScanJob? job;
        lock (_lock)
        {
            if (_finalized)
            {
                return;
            }

            _finalized = true;
            job = _job;
            if (job is null)
            {
                return;
            }

            job.State = "rules";
            _core.RaiseScanProgress(job);
        }

        try
        {
            var scanFolder = Path.Combine(AppPaths.ScansRoot(), job.Id);
            Directory.CreateDirectory(scanFolder);
            var results = BuildResults(job, scanFolder);

            job.State = job.TotalCells > 0 && _receivedRows.Count < job.TotalCells
                ? "failed"
                : "done";
            if (job.State == "failed")
            {
                job.Error = $"харнесс прислал {_receivedRows.Count} из {job.TotalCells} ячеек за 240 с";
            }

            job.Results = results;
            job.ReportFile = AppPaths.ReportFile();
            WriteJsonReport(job);
            _core.History.RecordScan(job, scanFolder);
            _core.Events.Add("scan", $"скан {job.State}: {results.Count} результатов, проблем {results.Sum(r => r.Issues.Count)}");

            // Ошибки JS уже легли в logs\app.log по мере прихода метрик
            // (LogCellJsErrors) и в отчёт по виджетам — здесь только итог.
            var jsErrors = _core.LastJsErrors();
            if (jsErrors.Count > 0)
            {
                Program.Log($"скан {job.Id}: ошибок JS {jsErrors.Count} — подробности в report.json");
                _core.Events.Add("scan", $"ошибок JS: {jsErrors.Count}");
            }

            // Вернуть «выставочную» спецификацию: превью снова показывает
            // все варианты карточек, а не только измеренные.
            _core.RestoreDisplaySpec();

            Program.Log($"скан {job.Id}: {job.State}, ячеек {_receivedRows.Count}/{job.TotalCells}, проблем {results.Sum(r => r.Issues.Count)}");
        }
        catch (Exception ex)
        {
            job.State = "failed";
            if (job.Error.Length == 0)
            {
                job.Error = ex.Message;
            }

            Program.Log("скан (правила): " + ex);
        }
        finally
        {
            _core.RaiseScanFinished(job);

            if (_core.Options.Check)
            {
                try
                {
                    if (_core.Options.Report.Length > 0)
                    {
                        var file = _core.Options.Report;
                        var folder = Path.GetDirectoryName(file);
                        if (!string.IsNullOrWhiteSpace(folder))
                        {
                            Directory.CreateDirectory(folder);
                        }

                        File.WriteAllText(file, _core.BuildReportJson());
                        Program.Log("отчёт --check: " + file);
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("отчёт --check: " + ex.Message);
                }

                Avalonia.Threading.Dispatcher.UIThread.Post(App.ExitApp);
            }
        }
    }

    private IReadOnlyList<ScanResult> BuildResults(ScanJob job, string scanFolder)
    {
        // Пиксельный снимок всей сетки (если хост даёт кадр). WebView2 живёт в UI-потоке.
        try
        {
            var host = _core.MeasureHost ?? _core.HarnessHost;
            byte[]? png = null;
            if (host is not null)
            {
                png = Avalonia.Threading.Dispatcher.UIThread
                    .InvokeAsync(async () => await host.CapturePreviewPngAsync())
                    .GetAwaiter().GetResult();
            }

            if (png is { Length: > 0 })
            {
                var gridPng = Path.Combine(scanFolder, "grid.png");
                File.WriteAllBytes(gridPng, png);
                job.GridPng = gridPng;
            }
        }
        catch (Exception ex)
        {
            Program.Log("скан (снимок сетки): " + ex.Message);
        }

        var rowsByWidget = new Dictionary<string, List<JsonObject>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _receivedRows.Values)
        {
            var widgetId = row["widgetId"]?.GetValue<string>() ?? string.Empty;
            if (widgetId.Length == 0)
            {
                continue;
            }

            if (!rowsByWidget.TryGetValue(widgetId, out var list))
            {
                list = new List<JsonObject>();
                rowsByWidget[widgetId] = list;
            }

            list.Add(row);
        }

        var results = new List<ScanResult>();
        foreach (var widget in _core.Catalog.All)
        {
            var measured = new List<Rules.CaseMetrics>();
            if (rowsByWidget.TryGetValue(widget.Id, out var rows))
            {
                foreach (var row in rows)
                {
                    var cellId = row["id"]?.GetValue<string>() ?? string.Empty;
                    var metrics = ParseDomMetrics(row);
                    if (metrics is null)
                    {
                        continue;
                    }

                    var previewCase = _caseByCell.TryGetValue(cellId, out var found)
                        ? found
                        : new PreviewCase(cellId, "tablet", new BoxSize(2, 2, 86, 86), string.Empty, null);
                    measured.Add(new Rules.CaseMetrics(previewCase, metrics));
                }
            }

            _measured[widget.Id] = measured;

            var issues = Rules.EvaluateWidget(widget, measured, _core.Settings, scanFolder);
            if (_rulesFilter.Length > 0)
            {
                issues = issues.Where(issue =>
                        _rulesFilter.Contains(issue.RuleId, StringComparer.OrdinalIgnoreCase))
                    .ToList();
            }

            FixSuggestion? fix = null;
            foreach (var issue in issues)
            {
                fix = Rules.Suggest(issue, measured, _core.Settings);
                if (fix is not null)
                {
                    break;
                }
            }

            results.Add(new ScanResult(
                widget.Id,
                job.Id,
                DateTimeOffset.Now,
                measured.Select(m => m.Case.Size).Distinct().ToList(),
                issues,
                fix));
        }

        // Проверки панелей P01–P06.
        foreach (var panel in _core.Catalog.Panels)
        {
            var issues = Rules.EvaluatePanel(panel, _core.Catalog, _core.Settings);
            if (issues.Count == 0)
            {
                continue;
            }

            results.Add(new ScanResult(
                "panel:" + Path.GetFileNameWithoutExtension(panel["__file"]?.GetValue<string>() ?? "панель"),
                job.Id,
                DateTimeOffset.Now,
                Array.Empty<BoxSize>(),
                issues,
                null));
        }

        return results;
    }

    private void WriteJsonReport(ScanJob job)
    {
        var json = _core.BuildReportJson();
        foreach (var path in new[] { job.ReportFile, AppPaths.ReportFileFallback() })
        {
            try
            {
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(path, json);
                if (!string.Equals(job.ReportFile, path, StringComparison.OrdinalIgnoreCase))
                {
                    job.ReportFile = path;
                }

                return;
            }
            catch (Exception ex)
            {
                Program.Log("отчёт (" + path + "): " + ex.Message);
            }
        }
    }

    private static DomMetrics? ParseDomMetrics(JsonObject row)
    {
        try
        {
            if (row["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var fine) && !fine)
            {
                return new DomMetrics(
                    0,
                    new InkBox(0, 0, 0, 0),
                    0, 0, 0, 0,
                    "transparent", "transparent", "transparent",
                    false,
                    0, 0, string.Empty, false,
                    new[] { "загрузка: " + (row["error"]?.GetValue<string>() ?? "неизвестно") },
                    Array.Empty<string>());
            }

            var ink = row["ink"] as JsonObject;
            return new DomMetrics(
                ReadInt(row["renderedChildren"], 0),
                new InkBox(
                    ReadDouble(row["ink"]?["x"], 0),
                    ReadDouble(row["ink"]?["y"], 0),
                    ReadDouble(row["ink"]?["w"], 0),
                    ReadDouble(row["ink"]?["h"], 0)),
                ReadDouble(row["inkShare"], 0),
                ReadInt(row["scrollX"], 0),
                ReadInt(row["scrollY"], 0),
                ReadInt(row["clipped"], 0),
                row["htmlBg"]?.GetValue<string>() ?? "transparent",
                row["bodyBg"]?.GetValue<string>() ?? "transparent",
                row["rootBg"]?.GetValue<string>() ?? "transparent",
                row["anyFill"] is JsonValue fill && fill.TryGetValue<bool>(out var fillValue) && fillValue,
                ReadInt(row["smallFonts"], 0),
                ReadInt(row["lowContrast"], 0),
                row["captionText"]?.GetValue<string>() ?? string.Empty,
                row["captionDup"] is JsonValue dup && dup.TryGetValue<bool>(out var dupValue) && dupValue,
                (row["resourceErrors"] as JsonArray)?
                    .Select(node => node?.GetValue<string>() ?? string.Empty)
                    .Where(text => text.Length > 0)
                    .ToArray() ?? Array.Empty<string>(),
                (row["consoleErrors"] as JsonArray)?
                    .Select(node => node?.GetValue<string>() ?? string.Empty)
                    .Where(text => text.Length > 0)
                    .ToArray() ?? Array.Empty<string>());
        }
        catch (Exception ex)
        {
            Program.Log("скан (разбор метрик): " + ex.Message);
            return null;
        }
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

    private static double ReadDouble(JsonNode? node, double fallback)
    {
        if (node is null)
        {
            return fallback;
        }

        try
        {
            return node.GetValue<double>();
        }
        catch
        {
            return double.TryParse(node.ToString(), out var parsed) ? parsed : fallback;
        }
    }

    private static string NewJobId() =>
        "scan-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Random.Shared.Next(1000, 9999);
}
