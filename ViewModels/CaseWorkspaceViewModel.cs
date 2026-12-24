/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Avalonia.Media;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Codegen;
using SiaPLC.AiStudio.Hardware;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.Widgets;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// Рабочее место ИИ-проекта: показывает вопросы ТЗ, требования, оборудование,
/// проверку и подсказки помощника. Пользователь не редактирует JSON.
/// </summary>
public sealed class CaseWorkspaceViewModel : ViewModelBase
{
    // Индексы вкладок: порядок обязан совпадать с NavList/TabControl в MainWindow.axaml.
    public const int ProjectsTab = 0;
    public const int OverviewTab = 1;
    public const int QuestionsTab = 2;
    public const int RequirementsTab = 3;
    public const int HardwareTab = 4;
    public const int LogicTab = 5;
    public const int HardwarePassportsTab = 6;
    public const int LogicPassportsTab = 7;
    public const int HmiTab = 8;
    public const int DrawingTab = 9;
    public const int CheckTab = 10;
    public const int AuditTab = 11;
    public const int WebViewTab = 12;
    public const int TabCount = 13;

    private readonly CaseRepository _case;
    private readonly IPassportCatalogService _passports;
    private readonly INetworkStandardService _network;
    private string _chatInput = string.Empty;
    private int _selectedTabIndex = QuestionsTab;
    private string _answerStatus = string.Empty;
    private int _wireCount;
    private int _assemblyCount;
    private GeneratedProject? _generatedProject;
    private string _codeStatus = "Проект ESP32-S3 ещё не сгенерирован";
    private string _codePath = "Папка появится после генерации";
    private string _codeFiles = "Нажмите «Сгенерировать черновик», чтобы получить platformio.ini, src/main.cpp, HMI и project.lock.";
    private string _codeReasons = string.Empty;
    private string _hardwareApiUrl = "Hardware API не запущен";
    private string _hardwareApiNote = string.Empty;
    private readonly HardwareService _hardware;
    private string _flashPort = "COM5";
    private string _provisionSsid = string.Empty;
    private string _provisionPassword = string.Empty;
    private string _provisionStatus = "Укажите SSID и пароль домашней сети — плата сохранит их в NVS.";
    private bool _webAuthEnabled = true;
    private readonly TestDelegationService _delegations = TestDelegationService.Shared;
    private TestDelegationRecord? _activeDelegation;
    private string _delegationToken = string.Empty;
    private string _delegationStatus = "Тестовый допуск ИИ не выдан";
    private string _delegationSubject = "AI-test";
    private int _delegationHours = 2;
    private ProjectInfo? _delegationProject;
    private bool _delegationAllowFlash;
    private bool _delegationAllowSafety = false;

    public CaseWorkspaceViewModel()
        : this(CaseRepository.Load())
    {
    }

    public CaseWorkspaceViewModel(
        CaseRepository repository,
        WidgetsViewModel? widgets = null,
        IPassportCatalogService? passports = null,
        INetworkStandardService? network = null)
    {
        _case = repository;
        _hardware = new HardwareService(repository);
        DelegationProjects = new ObservableCollection<ProjectInfo>(ProjectRegistry.List());
        _delegationProject = DelegationProjects.FirstOrDefault(x => x.Id.Equals(_case.CaseId, StringComparison.OrdinalIgnoreCase))
                             ?? DelegationProjects.FirstOrDefault();
        _passports = passports ?? App.Passports;
        _network = network ?? App.NetworkStandard;
        _webAuthEnabled = _network.WebAuth;
        LoadCase();
        RefreshProjectCards();

        SendChatCommand = new RelayCommand(SendChat, () => !string.IsNullOrWhiteSpace(ChatInput));
        NextQuestionCommand = new RelayCommand(ShowNextQuestion);
        ShowQuestionsCommand = new RelayCommand(() => SelectedTabIndex = QuestionsTab);
        ShowRequirementsCommand = new RelayCommand(() => SelectedTabIndex = RequirementsTab);
        ShowHardwareCommand = new RelayCommand(() => SelectedTabIndex = HardwareTab);
        ShowHmiCommand = new RelayCommand(() => SelectedTabIndex = HmiTab);
        ShowLogicCommand = new RelayCommand(() => SelectedTabIndex = LogicTab);
        ShowDiagnosticsCommand = new RelayCommand(() => SelectedTabIndex = CheckTab);
        ExplainBuildGateCommand = new RelayCommand(() =>
        {
            SelectedTabIndex = CheckTab;
            SendMessage("Почему сборка закрыта?");
        });
        ResetAnswersCommand = new RelayCommand(ResetAnswers);
        CreateDelegationCommand = new RelayCommand(CreateDelegation);
        RevokeDelegationCommand = new RelayCommand(RevokeDelegation, () => _activeDelegation is not null);
        GenerateCodeCommand = new RelayCommand(GenerateCode);
        ProvisionWifiCommand = new RelayCommand(() => _ = ProvisionWifiAsync());
        OpenCodeFolderCommand = new RelayCommand(OpenCodeFolder);
        // Сначала поднимаем единый API 48820, потом HMI — тогда его ссылка
        // сразу идёт через шлюз, а не на случайный внутренний порт.
        Widgets = widgets ?? new WidgetsViewModel();
        // Старые панели китов больше не строим: у проекта своя panel.json
        // и свой редактор интерфейса (вкладка «Редактор интерфейса»).
        Hmi = new HmiPreviewViewModel(repository, Widgets);

        AddAssistantMessage(
            $"Я разобрал ТЗ «{ProjectTitle}». Нашёл {Plural(Requirements.Count, "требование", "требования", "требований")} " +
            $"и {Plural(Questions.Count, "вопрос", "вопроса", "вопросов")}. " +
            (BlockingRemaining > 0
                ? $"{BlockingRemaining} блокируют сборку."
                : $"Все {QuestionCount} вопросов утверждены."));
        AddAssistantMessage(NextUnapproved() is { } next
            ? $"Начнём с {next.Id}: {next.Text}"
            : "Следующий шаг — проверить IR, утвердить пресеты и пройти аппаратную проверку безопасности. " +
              "Черновик кода для ESP32-S3 можно сгенерировать на вкладке «Код».");
        RefreshDelegation();
    }

    public CaseRepository Case => _case;

    public string ProjectTitle => _case.Title;

    public string WindowTitle => $"SiaPLC-AiStudio — {ProjectTitle}";

    public string HeaderSubtitle => $"{ProjectTitle} · {CaseSubtitle}";

    public string CaseSubtitle => BuildAllowed
        ? "Проект ИИ · ответы утверждены · можно собирать"
        : "Проект ИИ · ответы утверждены · сборка закрыта";

    public string BriefMarkdown => _case.BriefMarkdown;

    public string AnswerPath => _case.AnswersPath;

    public ObservableCollection<CaseQuestionViewModel> Questions { get; } = new();

    public ObservableCollection<RequirementRowViewModel> Requirements { get; } = new();

    public ObservableCollection<HardwareRowViewModel> Hardware { get; } = new();

    public ObservableCollection<LogicRowViewModel> Logic { get; } = new();

    /// <summary>Галерея паспортов оборудования: стандарт + проектные, с человеческими пояснениями.</summary>
    public ObservableCollection<PassportCardViewModel> HardwarePassportCards { get; } = new();

    /// <summary>Галерея паспортов логики: стандарт + проектные, с человеческими пояснениями.</summary>
    public ObservableCollection<PassportCardViewModel> LogicPassportCards { get; } = new();

    public ObservableCollection<PresetRowViewModel> Presets { get; } = new();

    public ObservableCollection<DiagnosticRowViewModel> Diagnostics { get; } = new();

    public ObservableCollection<DiagnosticRowViewModel> BuildReasons { get; } = new();

    public ObservableCollection<ChatMessageViewModel> ChatMessages { get; } = new();

    public HmiPreviewViewModel Hmi { get; }

    public WidgetsViewModel Widgets { get; }

    public RelayCommand SendChatCommand { get; }

    public RelayCommand NextQuestionCommand { get; }

    public RelayCommand ShowQuestionsCommand { get; }

    public RelayCommand ShowRequirementsCommand { get; }

    public RelayCommand ShowHardwareCommand { get; }

    public RelayCommand ShowHmiCommand { get; }

    public RelayCommand ShowLogicCommand { get; }

    public RelayCommand ShowDiagnosticsCommand { get; }

    public RelayCommand ExplainBuildGateCommand { get; }

    public RelayCommand ResetAnswersCommand { get; }

    public RelayCommand CreateDelegationCommand { get; }

    public RelayCommand RevokeDelegationCommand { get; }

    public RelayCommand GenerateCodeCommand { get; }

    public RelayCommand OpenCodeFolderCommand { get; }

    public string CodeStatusText
    {
        get => _codeStatus;
        private set => SetProperty(ref _codeStatus, value);
    }

    public string CodePath
    {
        get => _codePath;
        private set => SetProperty(ref _codePath, value);
    }

    public string CodeFilesText
    {
        get => _codeFiles;
        private set => SetProperty(ref _codeFiles, value);
    }

    public string CodeReasonsText
    {
        get => _codeReasons;
        private set => SetProperty(ref _codeReasons, value);
    }

    public string CodePassportsText =>
        $"{Hardware.Count(h => h.Implemented)}/{Hardware.Count} устройств · " +
        $"{Logic.Count(l => l.Implemented)}/{Logic.Count} блоков";

    public string CodeGateText => _generatedProject is { TestOnly: true }
        ? "Только тестовая прошивка"
        : _generatedProject is { DeploymentAllowed: true }
            ? "Прошивка разрешена"
            : "Прошивка запрещена";

    public IBrush CodeGateBrush => _generatedProject is { TestOnly: true }
        ? AppTheme.WarningBrush
        : _generatedProject is { DeploymentAllowed: true }
            ? AppTheme.SuccessBrush
            : AppTheme.WarningBrush;

    /// <summary>Цвет надписи на «пилюле» гейта: контраст к её фону (оранжевый → тёмный текст).</summary>
    public IBrush CodeGateTextBrush => CodeGateBrush is ISolidColorBrush solid
        ? new SolidColorBrush(UiBrush.ContrastFor(solid.Color))
        : Brushes.White;

    public string CodeLockText => _generatedProject is null
        ? "project.lock появится после генерации"
        : "project.lock · SHA-256 всех файлов";

    public string CodeNote => _generatedProject is { TestOnly: true }
        ? "Тестовый допуск ИИ: прошивка разрешена только для стенда. Release требует человеческого утверждения."
        : "Генерация не открывает buildGate: project.lock фиксирует, почему прошивка ещё не допущена.";

    /// <summary>
    /// «Не запрашивать пароль в веб-панели»: флаг пишется в стандарт сети
    /// (Standards\Network.json) и вшивается в прошивку при следующей генерации.
    /// Для стенда — удобно; в реальной работе защиту возвращают тем же флажком.
    /// </summary>
    public bool WebAuthEnabled
    {
        get => _webAuthEnabled;
        set
        {
            if (!SetProperty(ref _webAuthEnabled, value))
            {
                return;
            }

            if (!_network.SetWebAuth(value))
            {
                _webAuthEnabled = !value;
                OnPropertyChanged();
                AddAssistantMessage("Не удалось сохранить настройку веб-панели: " + _network.LastError);
                return;
            }

            OnPropertyChanged(nameof(WebAuthHint));
            AddAssistantMessage(value
                ? "Веб-панель будет спрашивать логин и пароль (webAuth: true). Перегенерируйте прошивку."
                : "Веб-панель будет открываться без пароля (webAuth: false) — только для стенда и закрытой сети. Перегенерируйте прошивку.");
        }
    }

    /// <summary>
    /// Галочка «Не запрашивать пароль»: true = webAuth false (стенд).
    /// Раньше XAML привязывал её напрямую к WebAuthEnabled и делал наоборот.
    /// </summary>
    public bool WebPanelWithoutPassword
    {
        get => !_webAuthEnabled;
        set
        {
            if (value == !_webAuthEnabled)
            {
                return;
            }

            WebAuthEnabled = !value;
            OnPropertyChanged(nameof(WebPanelWithoutPassword));
        }
    }

    public string WebAuthHint => _webAuthEnabled
        ? "Пароль запрашивается (webAuth: true) — так и должно быть в реальной работе."
        : "Пароль не запрашивается (webAuth: false) — только стенд и закрытая сеть; пароли в /api/state скрыты (***). Перед реальной работой включите обратно.";

    public string HardwareApiUrl
    {
        get => _hardwareApiUrl;
        private set => SetProperty(ref _hardwareApiUrl, value);
    }

    public string HardwareApiNote
    {
        get => _hardwareApiNote;
        private set => SetProperty(ref _hardwareApiNote, value);
    }

    public void AddProjectError(string message) => AddAssistantMessage(message);

    /// <summary>Перечитать каталог паспортов после изменения путей в форме «Пути».</summary>
    public void ReloadCatalog()
    {
        _passports.Reload(_case.CaseId);
        LoadCase();

        if (_passports.IsConfigured)
        {
            AddAssistantMessage(
                "Каталог паспортов перечитан: " + _passports.Catalog.Hardware.Count + " оборудования, "
                + _passports.Catalog.Logic.Count + " логики"
                + (_passports.Problems.Count > 0 ? "; проблем: " + _passports.Problems.Count : "."));
        }
        else
        {
            AddAssistantMessage("Каталог паспортов не выбран — укажите пути кнопкой «Пути».");
        }
    }

    public RelayCommand ProvisionWifiCommand { get; }

    public string FlashPort
    {
        get => _flashPort;
        set => SetProperty(ref _flashPort, value ?? string.Empty);
    }

    /// <summary>SSID для записи в NVS платы (в файлы проекта не попадает).</summary>
    public string ProvisionSsid
    {
        get => _provisionSsid;
        set => SetProperty(ref _provisionSsid, value ?? string.Empty);
    }

    /// <summary>Пароль домашней сети; живёт только в поле ввода и в NVS платы.</summary>
    public string ProvisionPassword
    {
        get => _provisionPassword;
        set => SetProperty(ref _provisionPassword, value ?? string.Empty);
    }

    public string ProvisionStatus
    {
        get => _provisionStatus;
        private set => SetProperty(ref _provisionStatus, value ?? string.Empty);
    }

    private async Task ProvisionWifiAsync()
    {
        ProvisionStatus = "Записываю Wi-Fi в NVS по " + FlashPort + "…";
        try
        {
            var result = await _hardware.ProvisionWifiAsync(FlashPort, ProvisionSsid, ProvisionPassword);
            ProvisionStatus = result.Ok
                ? result.Message + " (" + result.Port + ")"
                : "Не удалось: " + result.Message;
        }
        catch (Exception ex)
        {
            ProvisionStatus = "Ошибка: " + ex.Message;
        }
    }

    public void SetHardwareApi(bool started, string url, string error)
    {
        HardwareApiUrl = started
            ? (StudioApi.Started ? StudioApi.Url("/api/hardware") : url + "/api/hardware")
            : "Hardware API не запущен";
        HardwareApiNote = started
            ? "GET /api/hardware/ports · GET /api/hardware/probe?port=COM5 · POST /api/hardware/flash"
            : error;
    }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetProperty(ref _selectedTabIndex, value);
    }

    public string ChatInput
    {
        get => _chatInput;
        set
        {
            if (SetProperty(ref _chatInput, value ?? string.Empty))
            {
                SendChatCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string AnswerStatus
    {
        get => _answerStatus;
        private set => SetProperty(ref _answerStatus, value);
    }

    public int QuestionCount => Questions.Count;

    public int BlockingCount => Questions.Count(q => q.IsBlocking);

    public int ApprovedCount => Questions.Count(q => q.IsApproved);

    public int BlockingRemaining => Questions.Count(q => q.IsBlocking && !q.IsApproved);

    public string ApprovedText => $"Утверждено {ApprovedCount} из {QuestionCount}";

    public string BlockingText => BlockingRemaining == 0
        ? "Все блокирующие вопросы закрыты"
        : $"Блокируют сборку: {BlockingRemaining}";

    public IBrush BuildBrush => BuildAllowed ? AppTheme.SuccessBrush : AppTheme.WarningBrush;

    /// <summary>Карточки стартовой страницы «Проекты» (живые данные проектов).</summary>
    public ObservableCollection<ProjectCard> Projects { get; } = new();

    /// <summary>Видимые карточки после поиска и фильтров.</summary>
    public ObservableCollection<ProjectCard> FilteredProjects { get; } = new();

    /// <summary>Платы, встречающиеся в проектах, для фильтра.</summary>
    public ObservableCollection<string> ProjectBoards { get; } = new();

    private int _projectScale = LoadProjectScale();
    private string _projectSearch = string.Empty;
    private int _projectStatusFilter;
    private int _projectCategoryFilter;
    private int _projectBoardFilter;
    private string _projectBoard = "Все платы";

    public int ProjectScale => _projectScale;

    public string ProjectScaleLabel => _projectScale switch
    {
        0 => "Компактный",
        2 => "Крупный",
        _ => "Стандартный"
    };

    public string ProjectSearch
    {
        get => _projectSearch;
        set
        {
            if (SetProperty(ref _projectSearch, value ?? string.Empty))
            {
                ApplyProjectFilters();
            }
        }
    }

    public int ProjectStatusFilter
    {
        get => _projectStatusFilter;
        set
        {
            if (SetProperty(ref _projectStatusFilter, value))
            {
                ApplyProjectFilters();
            }
        }
    }

    public int ProjectCategoryFilter
    {
        get => _projectCategoryFilter;
        set
        {
            if (SetProperty(ref _projectCategoryFilter, value))
            {
                ApplyProjectFilters();
            }
        }
    }

    public string ProjectBoard
    {
        get => _projectBoard;
        set
        {
            if (SetProperty(ref _projectBoard, value ?? "Все платы"))
            {
                ApplyProjectFilters();
            }
        }
    }

    public int ProjectBoardFilter
    {
        get => _projectBoardFilter;
        set
        {
            if (SetProperty(ref _projectBoardFilter, value))
            {
                ApplyProjectFilters();
            }
        }
    }

    public void ChangeProjectScale(int delta)
    {
        var next = Math.Clamp(_projectScale + delta, 0, 2);
        if (next == _projectScale)
        {
            return;
        }

        _projectScale = next;
        SaveProjectScale(next);
        OnPropertyChanged(nameof(ProjectScale));
        OnPropertyChanged(nameof(ProjectScaleLabel));
        RefreshProjectCards();
    }

    public void ResetProjectFilters()
    {
        _projectSearch = string.Empty;
        _projectStatusFilter = 0;
        _projectCategoryFilter = 0;
        _projectBoardFilter = 0;
        _projectBoard = "Все платы";
        OnPropertyChanged(nameof(ProjectSearch));
        OnPropertyChanged(nameof(ProjectBoard));
        OnPropertyChanged(nameof(ProjectStatusFilter));
        OnPropertyChanged(nameof(ProjectCategoryFilter));
        OnPropertyChanged(nameof(ProjectBoardFilter));
        ApplyProjectFilters();
    }

    public void RefreshProjectCards()
    {
        Projects.Clear();
        foreach (var card in ProjectCards.BuildAll(_case.CaseId, _projectScale))
        {
            Projects.Add(card);
        }

        var boards = Projects
            .Select(card => card.BoardShort)
            .Where(board => board.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(board => board, StringComparer.CurrentCulture)
            .ToList();

        ProjectBoards.Clear();
        ProjectBoards.Add("Все платы");
        foreach (var board in boards)
        {
            ProjectBoards.Add(board);
        }

        if (!ProjectBoards.Contains(_projectBoard))
        {
            _projectBoard = "Все платы";
        }

        // Платы появились после первого биндинга — обновляем список и выбранное значение.
        OnPropertyChanged(nameof(ProjectBoards));
        OnPropertyChanged(nameof(ProjectBoard));

        if (_projectBoardFilter >= ProjectBoards.Count)
        {
            _projectBoardFilter = 0;
            OnPropertyChanged(nameof(ProjectBoardFilter));
        }

        ApplyProjectFilters();
    }

    public void ApplyProjectFilters()
    {
        FilteredProjects.Clear();
        var search = _projectSearch.Trim();
        foreach (var card in Projects)
        {
            if (search.Length > 0)
            {
                var haystack = card.Title + " " + card.Description + " " + card.Id + " "
                               + card.BoardShort + " " + string.Join(" ", card.HardwareTags);
                if (haystack.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0)
                {
                    continue;
                }
            }

            if (_projectStatusFilter == 1 && !card.Ready)
            {
                continue;
            }

            if (_projectStatusFilter == 2 && card.Ready)
            {
                continue;
            }

            if (_projectCategoryFilter == 1 && card.Category != "production")
            {
                continue;
            }

            if (_projectCategoryFilter == 2 && card.Category != "test")
            {
                continue;
            }

            if (!_projectBoard.Equals("Все платы", StringComparison.OrdinalIgnoreCase)
                && !card.BoardShort.Equals(_projectBoard, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredProjects.Add(card);
        }
    }

    private static string ProjectViewFile()
    {
        var directory = Path.GetDirectoryName(App.Settings.SettingsFile);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SiaGlobe", "SiaPLC-AiStudio");
        }

        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "projects-view.json");
    }

    private static int LoadProjectScale()
    {
        try
        {
            var path = ProjectViewFile();
            if (!File.Exists(path))
            {
                return 1;
            }

            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            return root?["scale"] is JsonValue value && value.TryGetValue<int>(out var scale)
                ? Math.Clamp(scale, 0, 2)
                : 1;
        }
        catch
        {
            return 1;
        }
    }

    private static void SaveProjectScale(int scale)
    {
        try
        {
            var path = ProjectViewFile();
            File.WriteAllText(path, new JsonObject { ["scale"] = scale }.ToJsonString());
        }
        catch
        {
            // настройка не критична
        }
    }

    public ObservableCollection<ProjectInfo> DelegationProjects { get; }

    public ProjectInfo? DelegationProject
    {
        get => _delegationProject;
        set
        {
            if (!SetProperty(ref _delegationProject, value))
            {
                return;
            }

            DelegationToken = string.Empty;
            RefreshDelegation();
            OnPropertyChanged(nameof(DelegationProjectTitle));
        }
    }

    public string DelegationProjectTitle =>
        _delegationProject is null ? "проект не выбран" : _delegationProject.Title;

    public string DelegationStatus
    {
        get => _delegationStatus;
        private set => SetProperty(ref _delegationStatus, value);
    }

    public string DelegationToken
    {
        get => _delegationToken;
        private set => SetProperty(ref _delegationToken, value);
    }

    public string DelegationSubject
    {
        get => _delegationSubject;
        set => SetProperty(ref _delegationSubject, value);
    }

    public int DelegationHours
    {
        get => _delegationHours;
        set => SetProperty(ref _delegationHours, Math.Clamp(value, 1, 24));
    }

    public bool DelegationAllowFlash
    {
        get => _delegationAllowFlash;
        set => SetProperty(ref _delegationAllowFlash, value);
    }

    public bool DelegationAllowSafety
    {
        get => _delegationAllowSafety;
        set => SetProperty(ref _delegationAllowSafety, value);
    }

    public bool DelegationActive => _activeDelegation is not null;

    public bool BuildAllowed => false;

    public string BuildStatusText => "Сборка запрещена";

    public string BuildStatusDetail => AllPassportsImplemented
        ? "Ответы утверждены, паспорта и драйверы реализованы. Сборка закрыта до проверки аппаратной безопасности и утверждения пресетов/IR."
        : "Ответы утверждены. Остались паспорта, IR и проверка аппаратной безопасности. Это защита, а не ошибка.";

    private bool AllPassportsImplemented =>
        Hardware.Count > 0
        && Hardware.All(h => h.Implemented)
        && Logic.All(l => l.Implemented);

    public string CountersText =>
        $"{Requirements.Count} требований · {Hardware.Count} устройств · {Logic.Count} блоков · {Presets.Count} пресетов";

    public int WireCount => _wireCount;

    public int AssemblyCount => _assemblyCount;

    public string ConnectionsText => $"{AssemblyCount} монтажных связей · {WireCount} логических связей";

    public string MissingPassportsText
    {
        get
        {
            var missing = Hardware.Count(h => !h.Implemented) + Logic.Count(l => !l.Implemented);
            return missing == 0
                ? "Все паспорта и драйверы реализованы"
                : $"{missing} паспортов без драйверов";
        }
    }

    private void LoadCase()
    {
        var requirementsRoot = _case.Requirements;
        var irRoot = _case.Ir;
        var answersRoot = _case.AnswersRoot;

        Requirements.Clear();
        foreach (var item in Array(requirementsRoot?["requirements"]))
        {
            Requirements.Add(new RequirementRowViewModel(
                S(item, "id"),
                S(item, "text"),
                S(item, "priority"),
                S(item, "status"),
                S(item, "acceptance"),
                Join(item?["implements"]),
                Join(item?["tests"])));
        }

        Hardware.Clear();
        foreach (var item in Array(irRoot?["hardware"]))
        {
            var passport = S(item, "passport");
            var implemented = _passports.Catalog.IsHardwareSupported(passport);
            Hardware.Add(new HardwareRowViewModel(
                S(item, "id"),
                passport,
                S(item, "status"),
                implemented ? "implemented" : S(item, "implementation"),
                Join(item?["requirements"])));
        }

        HardwarePassportCards.Clear();
        foreach (var passport in _passports.Catalog.Hardware.Values
                     .OrderBy(passport => passport.Category, StringComparer.Ordinal)
                     .ThenBy(passport => passport.Name, StringComparer.OrdinalIgnoreCase))
        {
            HardwarePassportCards.Add(new PassportCardViewModel(
                passport,
                PassportDrivers.IsHardware(passport.Id)));
        }
        LogicPassportCards.Clear();
        foreach (var passport in _passports.Catalog.Logic.Values
                     .OrderBy(passport => passport.Category, StringComparer.Ordinal)
                     .ThenBy(passport => passport.Name, StringComparer.OrdinalIgnoreCase))
        {
            LogicPassportCards.Add(new PassportCardViewModel(
                passport,
                PassportDrivers.IsLogic(passport.Id)));
        }
        Logic.Clear();
        foreach (var item in Array(irRoot?["logic"]))
        {
            var passport = S(item, "passport");
            Logic.Add(new LogicRowViewModel(
                S(item, "id"),
                passport,
                S(item, "status"),
                _passports.Catalog.IsLogicSupported(passport)));
        }

        Presets.Clear();
        foreach (var item in Array(irRoot?["presets"]?["items"]))
        {
            Presets.Add(new PresetRowViewModel(
                S(item, "id"),
                S(item, "name"),
                I(item, "temperatureC"),
                I(item, "durationSeconds"),
                B(item, "purge")));
        }

        _assemblyCount = Array(irRoot?["assembly"]?["connections"]).Count();
        _wireCount = Array(irRoot?["wires"]).Count();

        Questions.Clear();
        var proposedRoot = _case.ProposedAnswersRoot;
        var hashes = UiApproval.ProjectHashes(_case);
        foreach (var question in Array(requirementsRoot?["openQuestions"]))
        {
            var id = S(question, "id");
            // Чистовик: узел ручного утверждения (пустой, пока человек не нажал «Утвердить»).
            var answerNode = _case.EnsureAnswerNode(id);
            // Предложение ИИ — только для показа; approved-флагов в нём нет.
            var proposedNode = _case.ProposedAnswer(id);
            var safetyCritical = proposedNode is not null && B(proposedNode, "safetyCritical");
            if (!safetyCritical && answerNode.TryGetPropertyValue("safetyCritical", out var savedSafety) && savedSafety is not null)
            {
                safetyCritical = B(answerNode, "safetyCritical");
            }

            Questions.Add(new CaseQuestionViewModel(
                id,
                S(question, "requirementId"),
                S(question, "text"),
                B(question, "blocking"),
                safetyCritical,
                answerNode,
                proposedNode,
                hashes.IrHash,
                hashes.PassportsHash,
                ApproveAnswer,
                SaveCustomAnswer,
                AddAssistantMessage));
        }

        BuildDiagnostics(irRoot);
        RefreshCounters();
        AnswerStatus = $"Ответы сохраняются локально: {_case.AnswersPath}";
    }

    private void RefreshDelegation()
    {
        var projectId = _delegationProject?.Id ?? _case.CaseId;
        var projectTitle = _delegationProject?.Title ?? _case.Title;
        var active = _delegations.List(projectId)
            .FirstOrDefault(x => _delegations.IsActive(x, "answers"));
        _activeDelegation = active;
        if (active is null)
        {
            DelegationStatus = "Тестовый допуск ИИ не выдан · проект: " + projectTitle;
        }
        else
        {
            var tail = active.Permissions.Contains("flash-bench") ? " · стенд" : string.Empty;
            if (active.AllowSafety)
            {
                tail += " · safety";
            }

            DelegationStatus = "Проект: " + projectTitle + " · активен до " +
                               active.ExpiresAt.ToString("dd.MM.yyyy HH:mm") + " · " + active.Subject + tail;
        }

        OnPropertyChanged(nameof(DelegationActive));
        if (RevokeDelegationCommand is RelayCommand revoke)
        {
            revoke.RaiseCanExecuteChanged();
        }
    }

    private void CreateDelegation()
    {
        try
        {
            var target = _delegationProject ?? throw new InvalidOperationException("Выберите проект для допуска");
            var (record, token) = _delegations.Create(
                target.Id,
                DelegationSubject,
                DelegationHours,
                DelegationAllowFlash,
                DelegationAllowSafety);
            _activeDelegation = record;
            DelegationToken = token;
            RefreshDelegation();
            AddAssistantMessage(
                "Тестовый допуск ИИ для «" + target.Title + "» выдан до " + record.ExpiresAt.ToString("dd.MM.yyyy HH:mm") +
                ". Токен показывается один раз, release он не открывает.");
        }
        catch (Exception ex)
        {
            DelegationStatus = "Ошибка выдачи допуска: " + ex.Message;
        }
    }

    private void RevokeDelegation()
    {
        if (_activeDelegation is null)
        {
            return;
        }

        var id = _activeDelegation.Id;
        _delegations.Revoke(id, _activeDelegation.Project);
        DelegationToken = string.Empty;
        _activeDelegation = null;
        RefreshDelegation();
        AddAssistantMessage("Тестовый допуск ИИ отозван: " + id);
    }

    private void BuildDiagnostics(JsonNode? irRoot)
    {
        Diagnostics.Clear();
        BuildReasons.Clear();

        foreach (var question in Questions.Where(q => !q.IsApproved))
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                question.IsSafetyCritical ? "error" : question.IsBlocking ? "error" : "warning",
                "answer.pending",
                $"{question.Id}: ответ не утверждён",
                question.Text));
        }

        var missingPassports = Hardware.Where(h => !h.Implemented).ToList();
        if (missingPassports.Count > 0)
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                "error",
                "passport.missing",
                $"Нет драйверов для {missingPassports.Count} устройств",
                string.Join(", ", missingPassports.Select(h => h.Passport).Distinct())));
        }

        var missingLogic = Logic.Where(l => !l.Implemented).ToList();
        if (missingLogic.Count > 0)
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                "error",
                "passport.missing.logic",
                $"Нет драйверов для {missingLogic.Count} блоков логики",
                string.Join(", ", missingLogic.Select(l => l.Passport).Distinct())));
        }

        foreach (var problem in _passports.Problems)
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                "warning",
                "passport.catalog",
                "Каталог паспортов: " + problem,
                "Проверьте папку паспортов в настройках путей и сам файл паспорта"));
        }

        var passportValidation = PassportValidator.Validate(irRoot, _passports.Catalog);
        foreach (var warning in passportValidation.Warnings)
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                "warning",
                "passport.parameter",
                warning,
                "Параметр или версия в IR расходятся с каталогом Standards\\Passports"));
        }

        if (Presets.Count > 0)
        {
            Diagnostics.Add(new DiagnosticRowViewModel(
                "warning",
                "presets.proposed",
                "Программы и температуры — пример",
                "Их должен утвердить технолог."));
        }

        foreach (var reason in Array(irRoot?["build"]?["reasons"]))
        {
            var text = reason?.GetValue<string>() ?? string.Empty;
            if (text.Length == 0)
            {
                continue;
            }

            // Причина «паспорта не реализованы» устаревает, когда реестр
            // подтверждает реализации всех паспортов IR.
            if (text.Contains("паспорт", StringComparison.OrdinalIgnoreCase)
                && Hardware.All(h => h.Implemented)
                && Logic.All(l => l.Implemented))
            {
                continue;
            }

            var diagnostic = new DiagnosticRowViewModel("error", "build.blocked", "Сборка заблокирована", text);
            BuildReasons.Add(diagnostic);
            Diagnostics.Add(diagnostic);
        }

        if (Diagnostics.Count == 0)
        {
            Diagnostics.Add(new DiagnosticRowViewModel("info", "ok", "Проверка чистая", "Можно переходить к генерации."));
        }
    }

    private void ApproveAnswer(CaseQuestionViewModel question)
    {
        _case.SaveAnswers();
        RefreshCounters();
        AddAssistantMessage($"{question.Id} утверждён. {BlockingText}.");
        BuildDiagnostics(_case.Ir);
    }

    private void SaveCustomAnswer(CaseQuestionViewModel question, string answer)
    {
        _case.SaveAnswers();
        RefreshCounters();
        AddAssistantMessage($"{question.Id}: принят свой ответ. Он попадёт в IR после повторной проверки.");
        BuildDiagnostics(_case.Ir);
    }

    private void ResetAnswers()
    {
        _case.ResetAnswers();
        LoadCase();
        AddAssistantMessage("Ручные утверждения сброшены. Предложения ИИ не тронуты.");
    }

    private void GenerateCode()
    {
        try
        {
            var project = Esp32ProjectGenerator.Generate(_case, _passports);
            _generatedProject = project;

            CodeStatusText = project.DeploymentAllowed
                ? "Проект сгенерирован · прошивка разрешена"
                : "Черновик сгенерирован · прошивка запрещена";
            CodePath = project.Directory;
            CodeFilesText = string.Join(
                Environment.NewLine,
                project.Files.Select(f => $"{f.RelativePath,-30} {f.Bytes,8:N0} B   {f.Sha256[..12]}…"));
            CodeReasonsText = project.DeploymentAllowed
                ? "Все проверки закрыты. Прошивку можно собирать."
                : "Причины: " + string.Join("; ", project.BlockedReasons);

            OnPropertyChanged(nameof(CodeGateText));
            OnPropertyChanged(nameof(CodeGateBrush));
            OnPropertyChanged(nameof(CodeLockText));

            AddAssistantMessage(
                $"Сгенерирован проект ESP32-S3: {project.Directory}. Файлов: {project.Files.Count}. " +
                (project.DeploymentAllowed
                    ? "Прошивка разрешена."
                    : "Это черновик: project.lock фиксирует, почему прошивать пока нельзя.") +
                " Веб-панель: " + (WebAuthEnabled ? "с паролем." : "без пароля."));
        }
        catch (Exception ex)
        {
            CodeStatusText = "Ошибка генерации";
            CodeReasonsText = ex.Message;
            CodeFilesText = string.Empty;
            AddAssistantMessage("Генерация ESP32-S3 не удалась: " + ex.Message);
        }
    }

    private void OpenCodeFolder()
    {
        var path = string.IsNullOrWhiteSpace(CodePath)
            ? Esp32ProjectGenerator.DefaultDirectory(_case.CaseId)
            : CodePath;
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AddAssistantMessage("Не удалось открыть папку: " + ex.Message);
        }
    }

    private void RefreshCounters()
    {
        OnPropertyChanged(nameof(ApprovedCount));
        OnPropertyChanged(nameof(BlockingRemaining));
        OnPropertyChanged(nameof(ApprovedText));
        OnPropertyChanged(nameof(BlockingText));
        OnPropertyChanged(nameof(CountersText));
        OnPropertyChanged(nameof(WireCount));
        OnPropertyChanged(nameof(AssemblyCount));
        OnPropertyChanged(nameof(ConnectionsText));
        OnPropertyChanged(nameof(MissingPassportsText));
        OnPropertyChanged(nameof(CodePassportsText));
        OnPropertyChanged(nameof(BuildStatusDetail));
    }

    private static string Plural(int count, string one, string few, string many)
    {
        var last = count % 100;
        var lastDigit = count % 10;
        var word = last is >= 11 and <= 14
            ? many
            : lastDigit switch
            {
                1 => one,
                2 or 3 or 4 => few,
                _ => many
            };
        return $"{count} {word}";
    }

    private CaseQuestionViewModel? NextUnapproved() =>
        Questions.FirstOrDefault(q => !q.IsApproved && q.IsBlocking)
        ?? Questions.FirstOrDefault(q => !q.IsApproved);

    private void ShowNextQuestion()
    {
        var question = NextUnapproved();
        SelectedTabIndex = QuestionsTab;
        if (question is null)
        {
            AddAssistantMessage("Все вопросы утверждены. Следующий шаг — проверка безопасности и генерация черновика ESP32-S3.");
            return;
        }

        AddAssistantMessage($"Следующий вопрос: {question.Id}. {question.Text}");
    }

    private void SendChat()
    {
        var text = ChatInput.Trim();
        if (text.Length == 0)
        {
            return;
        }

        ChatInput = string.Empty;
        SendMessage(text);
    }

    private void SendMessage(string text)
    {
        AddUserMessage(text);
        var lower = text.ToLowerInvariant();

        if (lower.Contains("дальше") || lower.Contains("следующ") || lower.Contains("вопрос"))
        {
            var question = NextUnapproved();
            if (question is null)
            {
                AddAssistantMessage("Все вопросы утверждены.");
            }
            else
            {
                AddAssistantMessage($"{question.Id}: {question.Text}\n\nПредложенный ответ: {question.AnswerText}");
                SelectedTabIndex = QuestionsTab;
            }
        }
        else if (lower.Contains("почему") || lower.Contains("сборк") || lower.Contains("нельзя"))
        {
            AddAssistantMessage(
                "Сборка закрыта по нескольким причинам:\n" +
                $"- утверждено {ApprovedCount} из {QuestionCount} ответов;\n" +
                $"- {Hardware.Count(h => !h.Implemented) + Logic.Count(l => !l.Implemented)} паспортов без драйверов;\n" +
                "- пресеты и параметры безопасности ещё не утверждены;\n" +
                "- аппаратная безопасность не подтверждена специалистом.\n\n" +
                "Это защита от детерминированной, но неправильной прошивки.");
            SelectedTabIndex = CheckTab;
        }
        else if (lower.Contains("интерфейс") || lower.Contains("панель") || lower.Contains("телефон") || lower.Contains("планшет") || lower.Contains("мобиль"))
        {
            SelectedTabIndex = HmiTab;
            AddAssistantMessage(
                "Открываю редактор интерфейса: страницы, общий слой, раскладки для планшета и телефона. " +
                "Панель сохраняется в проект и дальше уходит на ESP32-S3.");
        }
        else if (lower.Contains("требован"))
        {
            AddAssistantMessage(
                $"В проекте {Requirements.Count} требований. " +
                $"{Requirements.Count(r => r.Status == "needs_clarification")} требуют уточнения, " +
                $"{Requirements.Count(r => r.Status == "blocked")} заблокированы.");
            SelectedTabIndex = RequirementsTab;
        }
        else if (lower.Contains("оборудован") || lower.Contains("желез"))
        {
            var missing = Hardware.Count(h => !h.Implemented);
            AddAssistantMessage(
                $"В IR {Hardware.Count} устройств. " +
                (missing == 0
                    ? "Все паспорта реализованы в кодогенераторе; параметры и монтаж ещё не утверждены."
                    : $"{missing} без драйверов."));
            SelectedTabIndex = HardwareTab;
        }
        else if (lower.Contains("привет") || lower.Contains("здравств"))
        {
            AddAssistantMessage("Здравствуйте. Я помогу разобрать вопросы ТЗ, требования, оборудование и проверку.");
        }
        else if (lower.Contains("утверд") || lower.Contains("принима"))
        {
            AddAssistantMessage("Утверждение делается на карточке вопроса кнопкой «Утвердить». Для вопросов безопасности сначала отметьте проверку специалистом.");
            SelectedTabIndex = QuestionsTab;
        }
        else
        {
            AddAssistantMessage(
                "Я пока локальный помощник по этому кейсу. Могу показать вопросы, требования, оборудование и проверку. " +
                "Полноценный диалоговый ИИ подключим через провайдера/API.");
        }
    }

    private void AddAssistantMessage(string text) =>
        ChatMessages.Add(new ChatMessageViewModel("AI", text, isUser: false));

    private void AddUserMessage(string text) =>
        ChatMessages.Add(new ChatMessageViewModel("Вы", text, isUser: true));

    private static IEnumerable<JsonNode?> Array(JsonNode? node) =>
        node as JsonArray ?? Enumerable.Empty<JsonNode?>();

    private static string S(JsonNode? node, string key, string fallback = "")
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<string>();
            }
            catch
            {
                return value.ToJsonString();
            }
        }

        return fallback;
    }

    private static int I(JsonNode? node, string key, int fallback = 0)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<int>();
            }
            catch
            {
                return fallback;
            }
        }

        return fallback;
    }

    private static bool B(JsonNode? node, string key, bool fallback = false)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<bool>();
            }
            catch
            {
                return fallback;
            }
        }

        return fallback;
    }

    private static string Join(JsonNode? node) =>
        node is JsonArray array
            ? string.Join(", ", array.Select(item => item?.GetValue<string>() ?? item?.ToJsonString() ?? string.Empty))
            : string.Empty;
}
