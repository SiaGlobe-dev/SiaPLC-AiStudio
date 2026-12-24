/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.ObjectModel;
using SiaPLC.AiStudio.ViewModels;
using SiaPLC.AiStudio.Widgets.Models;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>Состояние вкладки «Виджеты»: дерево, выбранный кит, сервис и WebView2.</summary>
public sealed class WidgetsViewModel : ViewModelBase, IDisposable
{
    private readonly WidgetBoxHost _host;
    private string _serviceStatus = string.Empty;
    private string _webViewStatus = "WebView2: запуск…";
    private string _selectedName = "Выбери виджет слева";
    private string _selectedId = "—";
    private string _selectedPath = "—";
    private string _selectedMeta = "—";
    private string _selectedPurpose = "—";
    private string _selectedHow = "—";
    private string _selectedHint = "—";
    private string _selectedCode = string.Empty;
    private string _previewUrl = string.Empty;
    private string _countText = string.Empty;
    private WidgetEntry? _selectedEntry;
    private readonly List<WidgetEntry> _allEntries = new();
    private string _demoQuery = string.Empty;
    private string _demoCountText = string.Empty;
    private string _demoDisplayFilter = "Все";
    private WidgetEntry? _demoSelectedEntry;

    public WidgetsViewModel()
        : this(WidgetBoxHost.CreateDefault())
    {
    }

    public WidgetsViewModel(WidgetBoxHost host)
    {
        _host = host;
        _host.Server.Start();

        var active = _host.Panels.Active();
        var activeId = active?["id"]?.ToString() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(activeId))
        {
            StudioApi.ActivePanelId = activeId;
        }

        foreach (var category in _host.Library.Categories)
        {
            Categories.Add(category);
        }

        _allEntries.AddRange(Categories.SelectMany(category => category.Widgets));
        FilterDemo();

        FirstEntry = Categories
            .SelectMany(category => category.Widgets)
            .FirstOrDefault();

        CountText = $"{_host.Library.Count} виджетов · {Categories.Count} категорий · API 1.0 · schema 2";
        _serviceStatus = _host.Server.Started
            ? $"Сервис: {_host.Server.BaseUrl}"
            : $"Сервис: ошибка — {_host.Server.Error}";

        if (FirstEntry is not null)
        {
            Select(FirstEntry);
        }
    }

    public ObservableCollection<CatalogCategory> Categories { get; } = new();

    public ObservableCollection<ProjectWidgetRef> ProjectWidgets { get; } = new();

    public bool HasProjectWidgets => ProjectWidgets.Count > 0;

    public WidgetEntry? FirstEntry { get; }

    public WidgetEntry? SelectedEntry
    {
        get => _selectedEntry;
        private set => SetProperty(ref _selectedEntry, value);
    }

    /// <summary>Поиск по каталогу для вкладки «Демонстрация виджетов».</summary>
    public string DemoQuery
    {
        get => _demoQuery;
        set
        {
            if (SetProperty(ref _demoQuery, value ?? string.Empty))
            {
                FilterDemo();
            }
        }
    }

    public ObservableCollection<WidgetEntry> DemoWidgets { get; } = new();

    public WidgetEntry? DemoSelectedEntry
    {
        get => _demoSelectedEntry;
        set
        {
            if (SetProperty(ref _demoSelectedEntry, value) && value is not null)
            {
                Select(value);
            }
        }
    }

    public string DemoCountText
    {
        get => _demoCountText;
        private set => SetProperty(ref _demoCountText, value);
    }

    public IReadOnlyList<string> DemoDisplayFilters { get; } =
        new[] { "Все", "Цифры", "Текст", "7 сег" };

    public string DemoDisplayFilter
    {
        get => _demoDisplayFilter;
        set
        {
            if (SetProperty(ref _demoDisplayFilter, value ?? "Все"))
            {
                FilterDemo();
            }
        }
    }

    public bool HasDemoWidgets => DemoWidgets.Count > 0;

    public string ServiceStatus
    {
        get => _serviceStatus;
        private set
        {
            if (SetProperty(ref _serviceStatus, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string WebViewStatus
    {
        get => _webViewStatus;
        private set
        {
            if (SetProperty(ref _webViewStatus, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string StatusText => $"{ServiceStatus} · {WebViewStatus}";

    public string CountText
    {
        get => _countText;
        private set => SetProperty(ref _countText, value);
    }

    public string SelectedName
    {
        get => _selectedName;
        private set => SetProperty(ref _selectedName, value);
    }

    public string SelectedId
    {
        get => _selectedId;
        private set => SetProperty(ref _selectedId, value);
    }

    public string SelectedPath
    {
        get => _selectedPath;
        private set => SetProperty(ref _selectedPath, value);
    }

    public string SelectedMeta
    {
        get => _selectedMeta;
        private set => SetProperty(ref _selectedMeta, value);
    }

    public string SelectedPurpose
    {
        get => _selectedPurpose;
        private set => SetProperty(ref _selectedPurpose, value);
    }

    public string SelectedHow
    {
        get => _selectedHow;
        private set => SetProperty(ref _selectedHow, value);
    }

    public string SelectedHint
    {
        get => _selectedHint;
        private set => SetProperty(ref _selectedHint, value);
    }

    public string SelectedCode
    {
        get => _selectedCode;
        private set => SetProperty(ref _selectedCode, value);
    }

    public string PreviewUrl
    {
        get => _previewUrl;
        private set => SetProperty(ref _previewUrl, value);
    }

    /// <summary>Универсальная сцена демонстрации: web/demo.json.</summary>
    public string DemoUrl => _host.Server.Started
        ? _host.Server.BaseUrl + "/demo.html"
        : string.Empty;

    public void Select(WidgetEntry entry)
    {
        var document = _host.Library.LoadWidget(entry.Path);
        if (document is null)
        {
            return;
        }

        SelectedEntry = entry;
        SelectedPath = document.Path;
        SelectedName = document.Name;
        SelectedId = document.Id;
        SelectedMeta =
            $"{document.Category} / {document.Group} · v{document.Version} · {document.License} · " +
            $"params {document.ParamsCount} · bindings {document.BindingsCount} · events {document.EventsCount} · " +
            $"display {string.Join(", ", document.Display)}";
        SelectedPurpose = Fallback(document.Purpose);
        SelectedHow = Fallback(document.How);
        SelectedHint = Fallback(document.Hint);
        SelectedCode = string.IsNullOrWhiteSpace(document.DemoJson)
            ? document.PrettyJson
            : document.DemoJson;
        PreviewUrl = _host.Server.KitUrl(document.Path);
    }

    public void SetProjectWidgets(System.Text.Json.Nodes.JsonNode? ui, string caseId = "", string title = "")
    {
        ProjectWidgets.Clear();
        if (ui is System.Text.Json.Nodes.JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not System.Text.Json.Nodes.JsonObject item)
                {
                    continue;
                }

                var id = item["widget"]?.GetValue<string>() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(id))
                {
                    var widgetTitle = item["title"]?.GetValue<string>() ?? id;
                    var page = item["page"]?.GetValue<string>() ?? "main";
                    var tag = item["tag"]?.GetValue<string>() ?? string.Empty;
                    ProjectWidgets.Add(new ProjectWidgetRef(id, widgetTitle, page, tag));
                    continue;
                }

                // Старый IR хранит web-страницы и поля, а не ссылки на киты.
                // Превращаем известные поля в понятные виджеты.
                if (item["pages"] is System.Text.Json.Nodes.JsonArray pages)
                {
                    foreach (var pageNode in pages)
                    {
                        if (pageNode is not System.Text.Json.Nodes.JsonObject page)
                        {
                            continue;
                        }

                        var pageId = page["id"]?.GetValue<string>() ?? "status";
                        if (page["fields"] is not System.Text.Json.Nodes.JsonArray fields)
                        {
                            continue;
                        }

                        foreach (var fieldNode in fields)
                        {
                            AddMappedWidget(fieldNode?.GetValue<string>() ?? "", pageId);
                        }
                    }
                }
            }
        }

        if (ProjectWidgets.Count > 0)
        {
            AddPanelButton("▶ ПУСК", "start");
            AddPanelButton("■ СТОП", "stop");
            AddPanelButton("↺ СБРОС", "reset");
        }

        OnPropertyChanged(nameof(HasProjectWidgets));
        if (ProjectWidgets.Count > 0)
        {
            SelectWidgetById(ProjectWidgets[0].Id);
            EnsureProjectPanel(caseId, title);
        }
        else
        {
            var active = _host.Panels.Active();
            StudioApi.ActivePanelId = active?["id"]?.ToString() ?? string.Empty;
        }
    }

    private void AddMappedWidget(string field, string page)
    {
        var name = field.Trim();
        var mapped = name switch
        {
            "temperature" => ("temperature", "Температура", "temperature"),
            "timer" => ("value", "Таймер", "remaining"),
            "remaining" => ("value", "Осталось", "remaining"),
            "progress" => ("progress", "Прогресс", "progress"),
            "heating" => ("lamp", "Нагрев", "heating"),
            "target" => ("value", "Цель", "target"),
            "program" => ("status", "Программа", "programLabel"),
            "stage" => ("status", "Этап", "stageText"),
            "stageText" => ("status", "Этап", "stageText"),
            "fault" => ("status", "Состояние", "stageStatus"),
            "sensor" => ("status", "Датчик", "sensorStatus"),
            "wifi" => ("status", "WiFi", "wifiStatus"),
            _ => ((string, string, string)?)null
        };

        if (mapped is null)
        {
            return;
        }

        var (id, title, tag) = mapped.Value;
        if (ProjectWidgets.Any(item => item.Id == id && item.Tag == tag))
        {
            return;
        }

        ProjectWidgets.Add(new ProjectWidgetRef(id, title, page, tag));
    }

    private void AddPanelButton(string title, string action)
    {
        if (ProjectWidgets.Any(item => item.Id == "button" && item.Tag == action))
        {
            return;
        }

        ProjectWidgets.Add(new ProjectWidgetRef("button", title, "status", action));
    }

    /// <summary>
    /// Собирает панель проекта из его ui[] и делает её активной.
    /// Пользовательскую панель с тем же id не перезаписываем.
    /// </summary>
    private void EnsureProjectPanel(string caseId, string title)
    {
        var id = string.IsNullOrWhiteSpace(caseId) ? "project" : "project-" + caseId;
        var existing = _host.Panels.Get(id);

        if (existing is null)
        {
            var widgets = new System.Text.Json.Nodes.JsonArray();
            foreach (var reference in ProjectWidgets)
            {
                var entry = _host.Library.All.FirstOrDefault(item =>
                    string.Equals(_host.Library.LoadWidget(item.Path)?.Id, reference.Id,
                        StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                {
                    continue;
                }

                var parameters = new System.Text.Json.Nodes.JsonObject
                {
                    ["title"] = reference.Title
                };

                if (reference.Id == "value" && reference.Tag == "remaining")
                {
                    parameters["unit"] = "с";
                }

                var item = new System.Text.Json.Nodes.JsonObject
                {
                    ["path"] = entry.Path,
                    ["params"] = parameters
                };

                if (reference.Id == "button")
                {
                    var action = string.IsNullOrWhiteSpace(reference.Tag) ? "start" : reference.Tag;
                    parameters["action"] = action;
                    item["events"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["click"] = action
                    };
                }
                else if (!string.IsNullOrWhiteSpace(reference.Tag))
                {
                    var key = reference.Id is "lamp" or "switch" ? "on" : "value";
                    item["bindings"] = new System.Text.Json.Nodes.JsonObject
                    {
                        [key] = reference.Tag
                    };
                }

                widgets.Add(item);
            }

            if (widgets.Count == 0)
            {
                StudioApi.ActivePanelId = string.Empty;
                return;
            }

            _host.Panels.Save(new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = id,
                ["title"] = string.IsNullOrWhiteSpace(title) ? "Панель проекта" : title,
                ["widgets"] = widgets
            });
        }

        _host.Panels.Activate(id);
        StudioApi.ActivePanelId = id;
    }

    private void FilterDemo()
    {
        var query = (DemoQuery ?? string.Empty).Trim();
        var tokens = query
            .ToLowerInvariant()
            .Split(new[] { ' ', ',', '.', ';', ':', '!', '?', '(', ')', '«', '»', '-', '/', '\\' },
                StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.Length >= 3 && !DemoStopWords.Contains(token))
            .Select(token => token.Length > 7 ? token[..7] : token)
            .Distinct()
            .ToArray();

        var displayTag = DemoDisplayFilter switch
        {
            "Цифры" => "number",
            "Текст" => "text",
            "7 сег" => "seg7",
            _ => string.Empty
        };

        DemoWidgets.Clear();
        foreach (var entry in _allEntries)
        {
            var haystack = (entry.Name + " " + entry.Category + " " + entry.Path).ToLowerInvariant();
            var byText = tokens.Length == 0 || tokens.Any(haystack.Contains);
            var byDisplay = displayTag.Length == 0 ||
                entry.Display.Any(tag => tag.Equals(displayTag, StringComparison.OrdinalIgnoreCase));
            if (byText && byDisplay)
            {
                DemoWidgets.Add(entry);
            }
        }

        DemoCountText = query.Length == 0
            ? $"{DemoWidgets.Count} виджетов"
            : $"{DemoWidgets.Count} по запросу «{query}»";
        OnPropertyChanged(nameof(HasDemoWidgets));

        if (DemoSelectedEntry is null || !DemoWidgets.Contains(DemoSelectedEntry))
        {
            DemoSelectedEntry = DemoWidgets.FirstOrDefault();
        }
    }

    private static readonly HashSet<string> DemoStopWords = new(StringComparer.Ordinal)
    {
        "покажи", "показать", "виджет", "виджеты", "виджетов", "для", "мне", "нужен",
        "нужны", "надо", "хочу", "есть", "какие", "что", "это", "про", "все"
    };

    public void SelectWidgetById(string id)
    {
        var entry = _host.Library.All.FirstOrDefault(item =>
            _host.Library.LoadWidget(item.Path)?.Id.Equals(id, StringComparison.OrdinalIgnoreCase) == true);
        if (entry is not null)
        {
            Select(entry);
        }
    }

    /// <summary>Публикует состояние процесса для bindings виджетов (/api/state).</summary>
    public void PublishState(System.Text.Json.Nodes.JsonObject values) => _host.State.Set(values);

    public void SetWebViewReady() => WebViewStatus = "WebView2: готов";

    public void SetWebViewError(string message) => WebViewStatus = "WebView2: " + message;

    public void Dispose() => _host.Dispose();

    private static string Fallback(string value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;
}
