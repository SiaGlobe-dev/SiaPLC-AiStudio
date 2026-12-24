/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;




namespace SiaPLC.AiStudio.Inspector;

/// <summary>Лента событий: скан начат/закончен, фиксы, ошибки. Отдаётся через /api/events.</summary>
public sealed record EventEntry(long Id, string Ts, string Type, string Text);

public sealed class EventLog
{
    private readonly object _lock = new();
    private readonly List<EventEntry> _entries = new();
    private long _lastId;

    /// <summary>Новая запись — для живого журнала в окне.</summary>
    public event Action<EventEntry>? EntryAdded;

    public long LastId
    {
        get
        {
            lock (_lock)
            {
                return _lastId;
            }
        }
    }

    public long Add(string type, string text)
    {
        EventEntry entry;
        lock (_lock)
        {
            var id = ++_lastId;
            entry = new EventEntry(id, DateTime.Now.ToString("HH:mm:ss"), type, text);
            _entries.Add(entry);
            if (_entries.Count > 500)
            {
                _entries.RemoveRange(0, _entries.Count - 500);
            }
        }

        EntryAdded?.Invoke(entry);
        return entry.Id;
    }

    public IReadOnlyList<EventEntry> Since(long id)
    {
        lock (_lock)
        {
            return _entries.Where(entry => entry.Id > id).ToList();
        }
    }
}

/// <summary>
/// Композиция: настройки, каталог, сервер, сканер, история, события.
/// Один экземпляр на процесс; окно и API работают с одним и тем же состоянием.
/// </summary>
public sealed class InspectorCore : IDisposable
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private readonly InspectorOptions _options;
    private bool _hostReady;
    private bool _checkStarted;
    private bool _autoScanStarted;
    private FileSystemWatcher? _watcher;
    private Timer? _watchTimer;

    public InspectorCore(InspectorOptions options)
    {
        _options = options;
        Settings = InspectorSettings.Load();
        Catalog = new WidgetCatalog();
        History = new HistoryStore();
        Events = new EventLog();
        Scanner = new WidgetScanner(this);
        Server = new InspectorServer(this);
        Server.MetricsReceived += (jobId, cells) => Scanner.ConsumeMetrics(jobId, cells);
    }

    public InspectorOptions Options => _options;

    public InspectorSettings Settings { get; }

    public WidgetCatalog Catalog { get; }

    public HistoryStore History { get; }

    public EventLog Events { get; }

    public WidgetScanner Scanner { get; }

    public InspectorServer Server { get; }

    public ScanJob? ActiveJob => Scanner.CurrentJob;

    public IReadOnlyList<ScanResult> LastResults =>
        ActiveJob?.Results ?? Array.Empty<ScanResult>();

    public IHarnessHost? HarnessHost { get; set; }

    /// <summary>Скрытый хост замеров: отдельная панель WebView2, невидимая для Основателя.</summary>
    public IHarnessHost? MeasureHost { get; set; }

    public bool HostReady => _hostReady;

    public string ServerBaseUrl => Server.BaseUrl;

    /// <summary>Постоянный отчёт рядом с папкой виджетов (без даты и времени в имени).</summary>
    public string ReportFile => AppPaths.ReportFile();

    public string LastReportFile { get; private set; } = string.Empty;

    public string LastReportAt { get; private set; } = string.Empty;

    public int LastReportWidgets { get; private set; }

    public int LastReportIssues { get; private set; }

    public int LastReportFixed { get; private set; }

    public bool LastReportLoaded { get; private set; }

    /// <summary>
    /// Прошлый отчёт подхватывается при запуске: видно, что было в прошлый раз
    /// и что уже зафиксировано у виджетов. Новый скан перезапишет файл.
    /// </summary>
    private void LoadLastReport()
    {
        var file = AppPaths.ReportFile();
        if (!File.Exists(file) && File.Exists(AppPaths.ReportFileFallback()))
        {
            file = AppPaths.ReportFileFallback();
        }

        LastReportFile = file;
        if (!File.Exists(file))
        {
            Program.Log("отчёт: прошлого нет — создастся после первого скана (" + AppPaths.ReportFile() + ")");
            return;
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            if (node is null)
            {
                return;
            }

            LastReportAt = ReadString(node["at"]);
            LastReportWidgets = ReadInt(node["summary"]?["widgets"]);
            LastReportIssues = ReadInt(node["summary"]?["issues"]);
            LastReportFixed = (node["fixed"] as JsonArray)?.Count ?? 0;
            LastReportLoaded = true;

            Program.Log($"отчёт: прочитан прежний «{file}» (от {LastReportAt}): " +
                        $"виджетов {LastReportWidgets}, проблем {LastReportIssues}, зафиксировано {LastReportFixed}");
            Events.Add("report", $"прошлый отчёт от {LastReportAt}: проблем {LastReportIssues}, зафиксировано {LastReportFixed}");
        }
        catch (Exception ex)
        {
            Program.Log("отчёт (чтение): " + ex.Message);
        }
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node is null)
        {
            return 0;
        }

        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>Папка виджетов по умолчанию — там, где программа: &lt;exe&gt;\widgets.</summary>
    public static string DefaultRoot
    {
        get
        {
            var local = Path.Combine(AppContext.BaseDirectory, "widgets");
            return Directory.Exists(local) ? local : string.Empty;
        }
    }

    /// <summary>
    /// Папка, которую инспектирует программа: флаг --root → выбранная руками папка
    /// (и только если она на месте) → widgets рядом с EXE.
    /// </summary>
    public string EffectiveRoot
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_options.Root))
            {
                return _options.Root;
            }

            // Чужой или пропавший путь из settings (перенос профиля, старая копия)
            // не должен подменять папку программы: берём его только если папку
            // выбирали вручную и она существует.
            if (Settings.RootManual
                && !string.IsNullOrWhiteSpace(Settings.Root)
                && Directory.Exists(Settings.Root))
            {
                return Settings.Root;
            }

            return DefaultRoot;
        }
    }

    public event Action? CatalogChanged;

    /// <summary>Двойной клик по карточке в галерее: «показать этот виджет в анализаторе».</summary>
    public event Action<string>? WidgetPicked;

    public event Action<ScanJob>? ScanStarted;

    public event Action<ScanJob>? ScanProgress;

    public event Action<ScanJob>? ScanFinished;

    public void Start()
    {
        Settings.Port = _options.Port > 0 ? _options.Port : Settings.Port;

        // Корень по умолчанию — папка программы. Автоматически выбранную папку
        // сразу фиксируем в настройках, чтобы она была «выбрана» и видна в окне.
        var root = EffectiveRoot;
        if (_options.Root.Length == 0
            && root.Length > 0
            && !string.Equals(Settings.Root, root, StringComparison.OrdinalIgnoreCase))
        {
            Settings.Root = root;
            Settings.Save();
        }

        if (root.Length > 0)
        {
            Catalog.Load(root, Settings.Cell);
        }

        Server.Start();
        RestoreDisplaySpec();
        LoadLastReport();
        StartWatcher(root);
        Events.Add("app", $"старт: порт {Server.Port}, корень «{root}»");
        Program.Log($"старт: порт {Server.Port}, корень «{root}», папка " +
                    $"{(Settings.RootManual ? "выбрана вручную" : "по умолчанию")}, " +
                    $"виджетов {Catalog.Count}, формат {Catalog.FormatKey}");
    }

    /// <summary>
    /// «При запуске сразу читаются карточки»: один автоматический скан, как только
    /// окно подняло WebView2. Дальше — кнопка «Анализ», смена папки или API.
    /// </summary>
    private void TryAutoScan()
    {
        if (_autoScanStarted || _options.Check || _options.NoAutoScan)
        {
            return;
        }

        if (EffectiveRoot.Length == 0 || Catalog.Count == 0)
        {
            return;
        }

        _autoScanStarted = true;
        Program.Log("старт: сразу читаю карточки — автоскан запущен");
        _ = Task.Run(() => StartScan());
    }

    public void NotifyHostReady()
    {
        // Видимая панель готова. Если отдельного хоста замеров нет (не создали) —
        // замеры пойдут в видимой панели.
        if (MeasureHost is null)
        {
            _hostReady = true;
            Scanner.NotifyHostReady();
            TryAutoScan();
        }

        if (_options.Check && !_checkStarted)
        {
            _checkStarted = true;
            Scanner.Start(null);
        }
    }

    /// <summary>Скрытый хост замеров готов: скан навигируется туда.</summary>
    public void NotifyMeasureHostReady()
    {
        _hostReady = true;
        Scanner.NotifyHostReady();
        TryAutoScan();
    }

    /// <summary>
    /// Наблюдение за папкой виджетов: правка widget.html/css/js/json сразу видна
    /// в окне (каталог и превью перечитываются), без перезапуска программы.
    /// </summary>
    private void StartWatcher(string root)
    {
        StopWatcher();
        if (!Settings.Watch || string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                Filter = "*.*",
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            FileSystemEventHandler onChanged = (_, args) => ScheduleReload(args.FullPath);
            watcher.Changed += onChanged;
            watcher.Created += onChanged;
            watcher.Deleted += onChanged;
            watcher.Renamed += (_, args) => ScheduleReload(args.FullPath);
            watcher.EnableRaisingEvents = true;
            _watcher = watcher;
            Program.Log("наблюдение за файлами виджетов включено: " + root);
        }
        catch (Exception ex)
        {
            Program.Log("наблюдение за файлами: " + ex.Message);
        }
    }

    private void StopWatcher()
    {
        try
        {
            _watcher?.Dispose();
        }
        catch
        {
            // ignore
        }

        _watcher = null;
        _watchTimer?.Dispose();
        _watchTimer = null;
    }

    /// <summary>Правка файла: короткая пауза (сборка пачки изменений), затем перечитать каталог.</summary>
    private void ScheduleReload(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".html" or ".css" or ".js" or ".json"))
        {
            return;
        }

        _watchTimer?.Dispose();
        _watchTimer = new Timer(
            _ =>
            {
                try
                {
                    if (Scanner.Busy)
                    {
                        return; // идёт замер — не мешаем; следующий скан всё равно свежий
                    }

                    Program.Log("файлы виджетов изменились → перечитываю каталог и превью");
                    Events.Add("catalog", "файлы виджетов изменились");
                    ReloadCatalog();
                }
                catch (Exception ex)
                {
                    Program.Log("наблюдение (перечитывание): " + ex.Message);
                }
            },
            null,
            800,
            Timeout.Infinite);
    }

    /// <summary>
    /// Сменить корень: запомнить и перечитать каталог. Скан — только в анализаторе
    /// (при входе во вкладку или кнопкой «Анализ»), поэтому здесь он не запускается.
    /// </summary>
    public void SetRoot(string root, bool rescan = false)
    {
        Settings.RememberRoot(root);
        ReloadCatalog();
        StartWatcher(EffectiveRoot);
        Events.Add("catalog", $"корень: {EffectiveRoot}");
        if (rescan)
        {
            StartScan();
        }
    }

    /// <summary>Сменить корень и сразу запустить скан (для API /api/source).</summary>
    public ScanJob? SetRootAndScan(string root)
    {
        SetRoot(root, rescan: false);
        return StartScan();
    }

    public void ReloadCatalog()
    {
        Catalog.Load(EffectiveRoot, Settings.Cell);
        RestoreDisplaySpec();
        CatalogChanged?.Invoke();
    }

    /// <summary>
    /// «Выставочная» спецификация галереи: карточки видны сразу после загрузки
    /// каталога, ещё до первого скана. Скан ставит свою спецификацию сам,
    /// после завершения — снова она.
    /// </summary>
    public void RestoreDisplaySpec()
    {
        if (Scanner.Busy)
        {
            return;
        }

        try
        {
            var cells = Catalog.Count == 0
                ? Array.Empty<HarnessCell>()
                : Scanner.BuildSpecCells();
            Server.SetSpec("gallery", cells);
        }
        catch (Exception ex)
        {
            Program.Log("галерея: " + ex.Message);
        }
    }

    /// <summary>Полный скан выбранного корня. Возвращает прогон или null, если скан уже идёт.</summary>
    public ScanJob? StartScan(IReadOnlyList<string>? rules = null) => Scanner.Start(rules);

    /// <summary>Проверить один виджет: стенд строит ячейки только для него.</summary>
    public ScanJob? AnalyzeWidget(string widgetId) => Scanner.Start(null, widgetId);

    public ScanResult? LastResultOf(string widgetId) =>
        LastResults.FirstOrDefault(result =>
            result.WidgetId.Equals(widgetId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Карточку выбрали двойным кликом в галерее. Окно само переключится
    /// в анализатор и покажет варианты этой карточки.
    /// </summary>
    public void PickWidget(string widgetId)
    {
        if (string.IsNullOrWhiteSpace(widgetId))
        {
            return;
        }

        Events.Add("pick", $"карточка из галереи: {widgetId}");
        WidgetPicked?.Invoke(widgetId);
    }

    public FixSuggestion? BuildSuggestion(string widgetId, string ruleId)
    {
        var issue = LastResultOf(widgetId)?.Issues.FirstOrDefault(candidate =>
            candidate.RuleId.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
        return issue is null
            ? null
            : Rules.Suggest(issue, Scanner.MeasuredOf(widgetId), Settings);
    }

    /// <summary>Предложения по всем найденным проблемам последнего скана (ничего не пишет).</summary>
    public IReadOnlyList<(string WidgetId, FixSuggestion Suggestion)> BuildAllSuggestions()
    {
        var list = new List<(string, FixSuggestion)>();
        foreach (var result in LastResults)
        {
            foreach (var issue in result.Issues)
            {
                var suggestion = Rules.Suggest(issue, Scanner.MeasuredOf(result.WidgetId), Settings);
                if (suggestion is not null)
                {
                    list.Add((result.WidgetId, suggestion));
                }
            }
        }

        return list;
    }

    /// <summary>Явное применение фиксов: запись только по команде (кнопка или API с confirm).</summary>
    public (bool Ok, string Message) ApplyFix(string widgetId, IReadOnlyList<string> rules)
    {
        var widget = Catalog.Find(widgetId);
        if (widget is null)
        {
            return (false, "виджет не найден: " + widgetId);
        }

        var suggestions = new List<FixSuggestion>();
        foreach (var ruleId in rules)
        {
            var suggestion = BuildSuggestion(widget.Id, ruleId);
            if (suggestion is not null)
            {
                suggestions.Add(suggestion);
            }
        }

        var result = Fixes.Apply(widget, suggestions, History);
        if (result.Ok)
        {
            Events.Add("fix", $"применено: {widget.Id} ({string.Join(",", rules)})");
            PersistReport();
        }

        return result;
    }

    public (bool Ok, string Message) RevertFix(string widgetId)
    {
        var widget = Catalog.Find(widgetId);
        if (widget is null)
        {
            return (false, "виджет не найден: " + widgetId);
        }

        var result = Fixes.Revert(widget, History);
        if (result.Ok)
        {
            Events.Add("fix", $"откат: {widget.Id}");
            ReloadCatalog();
            PersistReport();
        }

        return result;
    }

    /// <summary>
    /// Запись решения Основателя в preview-блок: ориентация виджета
    /// (portrait/landscape/both) или своя заметка. Только по нажатию кнопки.
    /// </summary>
    public (bool Ok, string Message) ApplyPatch(string widgetId, JsonObject patch, string label)
    {
        var widget = Catalog.Find(widgetId);
        if (widget is null)
        {
            return (false, "виджет не найден: " + widgetId);
        }

        var result = Fixes.ApplyPatch(widget, patch, label, History);
        if (result.Ok)
        {
            Events.Add("fix", $"{label}: {widget.Id}");
            ReloadCatalog();
            PersistReport();
        }

        return result;
    }

    /// <summary>
    /// Переписать постоянный отчёт после записи в виджет (вердикт, заметка, фикс):
    /// JSON не ждёт следующего скана и всегда показывает, что уже зафиксировано.
    /// </summary>
    private void PersistReport()
    {
        if (ActiveJob is null)
        {
            return;
        }

        try
        {
            var json = BuildReportJson();
            File.WriteAllText(ReportFile, json);
            Program.Log("отчёт: обновлён после записи → " + ReportFile);
        }
        catch (Exception ex)
        {
            Program.Log("отчёт (после записи): " + ex.Message);
        }
    }

    /// <summary>Машиночитаемый отчёт последнего прогона.</summary>
    public string BuildReportJson()
    {
        var job = ActiveJob;
        var results = new JsonArray();
        foreach (var result in LastResults)
        {
            var issues = new JsonArray();
            foreach (var issue in result.Issues)
            {
                var metrics = new JsonObject();
                foreach (var pair in issue.Metrics)
                {
                    metrics[pair.Key] = pair.Value;
                }

                issues.Add(new JsonObject
                {
                    ["ruleId"] = issue.RuleId,
                    ["severity"] = SeverityText.Of(issue.Severity),
                    ["title"] = issue.Title,
                    ["detail"] = issue.Detail,
                    ["metrics"] = metrics,
                    ["evidence"] = issue.Evidence
                });
            }

            var widget = Catalog.Find(result.WidgetId);
            var jsErrors = Scanner.MeasuredOf(result.WidgetId)
                .SelectMany(caseMetrics => caseMetrics.Metrics.ConsoleErrors)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var resourceErrors = Scanner.MeasuredOf(result.WidgetId)
                .SelectMany(caseMetrics => caseMetrics.Metrics.ResourceErrors)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            results.Add(new JsonObject
            {
                ["widgetId"] = result.WidgetId,
                ["name"] = widget?.Meta.Name ?? result.WidgetId,
                ["path"] = widget?.Path ?? string.Empty,
                ["issues"] = issues,
                ["jsErrors"] = new JsonArray(jsErrors.Select(text => (JsonNode?)JsonValue.Create(text)).ToArray()),
                ["resourceErrors"] = new JsonArray(resourceErrors.Select(text => (JsonNode?)JsonValue.Create(text)).ToArray()),
                ["fix"] = result.Fix?.PreviewPatch?.DeepClone()
            });
        }

        var allJsErrors = LastJsErrors();
        var fixedEntries = BuildFixedList();
        return JsonSerializer.Serialize(new
        {
            app = "SiaWidgetInspector",
            version = AppInfo.Version,
            mode = AppInfo.Build,
            at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            root = job?.Root ?? EffectiveRoot,
            format = Catalog.FormatKey,
            cell = Settings.Cell,
            report = new
            {
                file = job?.ReportFile ?? AppPaths.ReportFile(),
                @fixed = fixedEntries.Count
            },
            job = job is null ? null : new
            {
                job.Id,
                job.State,
                job.Widgets,
                job.TotalCells,
                job.DoneCells,
                job.Error,
                job.ReportFile
            },
            summary = new
            {
                widgets = LastResults.Count,
                issues = LastResults.Sum(result => result.Issues.Count),
                high = LastResults.Sum(result => result.Issues.Count(issue => issue.Severity == Severity.High)),
                medium = LastResults.Sum(result => result.Issues.Count(issue => issue.Severity == Severity.Medium)),
                low = LastResults.Sum(result => result.Issues.Count(issue => issue.Severity == Severity.Low)),
                jsErrors = allJsErrors.Count,
                @fixed = fixedEntries.Count
            },
            @fixed = fixedEntries,
            results
        }, ReportJsonOptions);
    }

    /// <summary>
    /// Что уже зафиксировано у виджетов (блок preview): вердикт ориентации, «узкая
    /// и длинная», заметка, применённые правила, размер. Это и есть «что мы уже
    /// зафиксировали» — попадает в отчёт и видно при следующем запуске.
    /// </summary>
    public JsonArray BuildFixedList()
    {
        var list = new JsonArray();
        foreach (var widget in Catalog.All)
        {
            var preview = widget.Meta.Preview;
            if (preview is null)
            {
                continue;
            }

            var orientation = ReadString(preview["orientation"]);
            var notes = ReadString(preview["notes"]);
            var size = ReadString(preview["size"]);
            var fixedAt = ReadString(preview["fixedAt"]);
            var by = ReadString(preview["by"]);
            var strip = preview["strip"] is JsonValue stripValue
                        && stripValue.TryGetValue<bool>(out var stripFlag)
                        && stripFlag;
            var rules = (preview["rules"] as JsonArray)?
                .Select(node => node?.GetValue<string>() ?? string.Empty)
                .Where(text => text.Length > 0)
                .ToArray() ?? Array.Empty<string>();

            if (orientation.Length == 0
                && notes.Length == 0
                && size.Length == 0
                && rules.Length == 0
                && !strip
                && fixedAt.Length == 0)
            {
                continue;
            }

            list.Add(new JsonObject
            {
                ["widgetId"] = widget.Id,
                ["name"] = string.IsNullOrWhiteSpace(widget.Meta.Name) ? widget.Id : widget.Meta.Name,
                ["path"] = widget.Path,
                ["orientation"] = orientation,
                ["strip"] = strip,
                ["notes"] = notes,
                ["size"] = size,
                ["rules"] = new JsonArray(rules.Select(rule => (JsonNode?)JsonValue.Create(rule)).ToArray()),
                ["fixedAt"] = fixedAt,
                ["by"] = by
            });
        }

        return list;
    }

    private static string ReadString(JsonNode? node)
    {
        if (node is null)
        {
            return string.Empty;
        }

        try
        {
            return node.GetValue<string>() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Ошибки JS и битые ресурсы последнего прогона (виджет + текст). Отдаётся
    /// через GET /api/js-errors — то же, что видно в отчёте, без разбора JSON-отчёта.
    /// </summary>
    public IReadOnlyList<(string WidgetId, string Text)> LastJsErrors()
    {
        var list = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var result in LastResults)
        {
            foreach (var caseMetrics in Scanner.MeasuredOf(result.WidgetId))
            {
                foreach (var text in caseMetrics.Metrics.ConsoleErrors)
                {
                    if (string.IsNullOrWhiteSpace(text) || !seen.Add(result.WidgetId + "|" + text))
                    {
                        continue;
                    }

                    list.Add((result.WidgetId, text));
                }
            }
        }

        return list;
    }

    /// <summary>Записать отчёт файлом: json|html|md. Возвращает путь или null.</summary>
    public string? WriteReportFile(string format)
    {
        var job = ActiveJob;
        if (job is null)
        {
            return null;
        }

        var folder = Path.Combine(AppPaths.ScansRoot(), job.Id);
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "report." + (format == "json" ? "json" : format == "html" ? "html" : "md"));
            File.WriteAllText(path, format switch
            {
                "html" => BuildReportHtml(),
                "md" => BuildReportMarkdown(),
                _ => BuildReportJson()
            });
            return path;
        }
        catch (Exception ex)
        {
            Program.Log("отчёт: " + ex.Message);
            return null;
        }
    }

    private string BuildReportMarkdown()
    {
        var lines = new List<string>
        {
            "# SiaWidgetInspector — отчёт",
            string.Empty,
            "Дата: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            "Папка: " + (ActiveJob?.Root ?? EffectiveRoot),
            string.Empty,
            "| Виджет | Проблем | High |",
            "|---|---|---|"
        };

        foreach (var result in LastResults)
        {
            lines.Add($"| {Catalog.Find(result.WidgetId)?.Meta.Name ?? result.WidgetId} | {result.Issues.Count} | {result.Issues.Count(issue => issue.Severity == Severity.High)} |");
        }

        lines.Add(string.Empty);
        foreach (var result in LastResults)
        {
            if (result.Issues.Count == 0)
            {
                continue;
            }

            lines.Add("## " + (Catalog.Find(result.WidgetId)?.Meta.Name ?? result.WidgetId));
            foreach (var issue in result.Issues)
            {
                lines.Add($"- {issue.RuleId} · {SeverityText.Of(issue.Severity)} · {issue.Title} — {issue.Detail}");
            }

            lines.Add(string.Empty);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private string BuildReportHtml()
    {
        var rows = new System.Text.StringBuilder();
        foreach (var result in LastResults)
        {
            foreach (var issue in result.Issues)
            {
                var color = issue.Severity switch
                {
                    Severity.High => "#ef5350",
                    Severity.Medium => "#ffb300",
                    _ => "#64b5f6"
                };
                rows.Append("<tr><td style='color:" + color + "'>" + issue.RuleId + "</td><td>")
                    .Append(System.Net.WebUtility.HtmlEncode(Catalog.Find(result.WidgetId)?.Meta.Name ?? result.WidgetId))
                    .Append("</td><td>")
                    .Append(System.Net.WebUtility.HtmlEncode(issue.Title))
                    .Append("</td><td>")
                    .Append(System.Net.WebUtility.HtmlEncode(issue.Detail))
                    .Append("</td></tr>");
            }
        }

        return "<!doctype html><html lang='ru'><head><meta charset='utf-8'>" +
               "<title>SiaWidgetInspector — отчёт</title></head>" +
               "<body style='background:#0d1626;color:#dbe4f0;font-family:Segoe UI,sans-serif;font-size:17px;padding:24px'>" +
               "<h1 style='color:#ffffff'>SiaWidgetInspector — отчёт</h1>" +
               "<p>Дата: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "<br>Папка: " +
               System.Net.WebUtility.HtmlEncode(ActiveJob?.Root ?? EffectiveRoot) + "</p>" +
               "<table style='border-collapse:collapse;width:100%'>" +
               "<tr style='color:#ffffff;text-align:left'><th style='padding:8px'>Правило</th><th>Виджет</th><th>Проблема</th><th>Детали</th></tr>" +
               rows +
               "</table></body></html>";
    }

    // Внутренние подъёмы событий для сканера.
    internal void RaiseScanStarted(ScanJob job) => ScanStarted?.Invoke(job);

    internal void RaiseScanProgress(ScanJob job) => ScanProgress?.Invoke(job);

    internal void RaiseScanFinished(ScanJob job) => ScanFinished?.Invoke(job);

    public void Dispose()
    {
        StopWatcher();
        try
        {
            Server.Dispose();
        }
        catch
        {
            // ignore
        }
    }
}
