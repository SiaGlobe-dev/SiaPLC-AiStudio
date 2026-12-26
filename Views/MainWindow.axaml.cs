/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hardware;
using SiaPLC.AiStudio.Inspector;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.ViewModels;
using SiaPLC.AiStudio.Widgets;
using SiaPLC.FbdMini.Controls;
using SiaPLC.FbdMini.Services;
using SiaPLC.FbdMini.Views;
using Avalonia.Styling;

namespace SiaPLC.AiStudio.Views;

public partial class MainWindow : ChromeWindow
{
    private const int PanelEditorTab = CaseWorkspaceViewModel.HmiTab;

    private const int DrawingTab = CaseWorkspaceViewModel.DrawingTab;

    // Пункт «Мастерская виджетов» не открывает вкладку: он запускает отдельный SiaWidgetInspector.exe.

    private CaseWorkspaceViewModel? _viewModel;
    private HmiPreviewViewModel? _hmi;
    private HardwareApiServer? _hardwareApi;
    private WidgetsViewModel? _widgets;
    private List<ProjectInfo> _projects = new();
    private readonly Dictionary<string, Button> _languageButtons = new();
    private readonly Dictionary<string, Button> _themeButtons = new();
    private StackPanel? _headerSwitcher;
    private string _auditFolder = string.Empty;
    private ComboBox? _projectBoardCombo;
    private string _editorCase = string.Empty;
    private bool _reallyExit;
    private int _uiFontSize = 18;
    private double _lastScale = -1;
    private double _lastWidth = -1;
    private double _lastHeight = -1;

    public MainWindow()
    {
        InitializeComponent();
        // В штатном режиме это только Аудит: старые C#-вкладки не показываем и не
        // даём переключиться в пустые оболочки. Единственная страница сама открывает папку.
        Tabs.SelectedIndex = CaseWorkspaceViewModel.AuditTab;
        AuditFolderPage.FolderPicked += OpenAuditFolder;
        // directive_main_form_no_rounding: акцентная рамка и прямые внешние углы
        // главной формы; внутренние карточки сохраняют геометрию темы.
        SquareWindowFrame = true;
        WindowState = WindowState.Maximized;
        // В режиме «только Аудит» DataContext может не назначаться — витринный мост
        // обязан быть готов сразу после создания окна, а не только после LoadProject.
        PreviewBridge.ShowcaseShot = ShowcaseShot;

        // Ошибки JS в редакторе интерфейса и HMI-предпросмотре: зонд ставится в
        // каждый кадр (включая iframe-виджеты) до скриптов страницы, а строка
        // статуса показывает счётчик — «тихие» ошибки больше не прячутся.
        PanelEditorHost.BootstrapScript = JsErrorProbe.Script;
        HmiHost.BootstrapScript = JsErrorProbe.Script;
        PanelEditorHost.Ready += (_, _) => ApplyWebLanguage();
        PanelEditorHost.JsError += (_, message) => OnWebJsError("редактор", message);
        HmiHost.JsError += (_, message) => OnWebJsError("HMI", message);
        UpdateWebJsBadge();

        // Панель окна по стандарту основных программ: название слева, переключатели
        // трёх языков и четырёх тем — справа. Размер шрифта и масштаб — только в Настройках.
        ChromeOptions.Title = "SiaPLC-AiStudio";
        ChromeOptions.Subtitle = Loc.T("ИИ-помощник для сборки требований проекта");
        ChromeOptions.PanelHeight = 46;
        // Имя уже стоит слева. Правая плашка кита — белая и не читается на LUMA-1/KIBER-7,
        // к тому же дублирует название; у основной программы её не показываем.
        ChromeOptions.BrandText = string.Empty;

        ConfigureChromeButtons();
        _headerSwitcher = BuildHeaderSwitcher();
        ChromeOptions.PanelContent = _headerSwitcher;
        ChromeOptions.PanelContentWidth = 536;
        ChromeOptions.PanelContentLeftMargin = 18;

        // Оформление и настройки: палитра web/themes/*.json, размеры — ui.json.
        var ui = UiSettingsStore.Current;
        ApplyKitLook(ui);
        ChromeOptions.SetSpinners();
        BuildChrome();
        RefreshHeaderState();
        SettingsUpdated += () => Dispatcher.UIThread.Post(ApplyCurrentSettings, DispatcherPriority.ContextIdle);
        UiSettingsStore.Changed += OnSettingsChanged;
        Loc.Changed += OnLanguageChanged;
        UiLocalizer.Attach(this, watchContent: true);
        _uiFontSize = (int)Math.Round(ui.FontSize);
        FontSize = _uiFontSize;
        ApplyFontScale();

        _widgets = new WidgetsViewModel();

        // Вкладка «Секреты» убрана: Аудит не хранит токены и ключи.

        // Проекты не принадлежат Аудиту и не загружаются из локальной папки студии.
        UpdateProjectBadge(null);

        if (App.Options.HmiPreview || App.Options.WidgetsPreview)
        {
            _viewModel!.SelectedTabIndex = CaseWorkspaceViewModel.HmiTab;
        }


        HmiStage.SizeChanged += (_, _) => ApplyHmiViewport();
        SizeChanged += (_, _) => SyncWebViewBounds();
        HmiHost.Ready += OnHmiReady;
        HmiHost.Failed += OnHmiFailed;
        HmiHost.ViewportMeasured += OnHmiViewportMeasured;

        // Крестик и кнопка «В трей» прячут окно: приёмники и HMI продолжают жить.
        // «—» на китовой панели не уводит в панель задач, а прячет в трей (как крестик):
        // окно живёт в трее, приёмники и HMI продолжают работать.
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized)
            {
                Hide();
                WindowState = WindowState.Normal;
            }
        };
        Closing += (_, e) =>
        {
            if (_reallyExit)
            {
                return;
            }

            e.Cancel = true;
            Hide();
        };

        Opened += (_, _) =>
        {
            DispatcherTimer.RunOnce(
                () => WindowState = WindowState.Maximized,
                TimeSpan.FromMilliseconds(250));
            Dispatcher.UIThread.Post(
                () => FontSize = _uiFontSize,
                DispatcherPriority.Loaded);
            Dispatcher.UIThread.Post(
                () => WebViewDemoHost.Source = HtmlDataUri(WebViewDemoHtml()),
                DispatcherPriority.Background);
            Dispatcher.UIThread.Post(LoadFbdProgramPath, DispatcherPriority.Background);

            var auditFolder = !string.IsNullOrWhiteSpace(App.Options.AuditFolder)
                ? App.Options.AuditFolder
                : AuditFolderArgument() ?? ReadLastAuditFolder();
            if (auditFolder is not null)
            {
                // Даём окну собрать DataContext и вкладки, затем показываем Аудит.
                DispatcherTimer.RunOnce(
                    () =>
                    {
                        UpdateAuditBadge(auditFolder);
                        AuditFolderPage.Open(auditFolder);
                        ShowAuditTab();
                    },
                    TimeSpan.FromMilliseconds(600));
            }
        };

        Closed += (_, _) =>
        {
            UiSettingsStore.Changed -= OnSettingsChanged;
            Loc.Changed -= OnLanguageChanged;

            if (_hmi is not null)
            {
                _hmi.PropertyChanged -= OnHmiPropertyChanged;
                _hmi.ReloadRequested -= OnHmiReloadRequested;
                _hmi.Dispose();
            }

            _widgets?.Dispose();
            _hardwareApi?.Dispose();
            PreviewBridge.Clear();
        };
    }

    private void RefreshProjects(string? selectId)
    {
        _projects = ProjectRegistry.List().ToList();
        if (_projects.Count == 0)
        {
            UpdateProjectBadge(null);
            return;
        }

        var selected = _projects.FirstOrDefault(project =>
                           project.Id.Equals(selectId, StringComparison.OrdinalIgnoreCase))
                       ?? _projects[0];

        if (_viewModel?.Case.CaseId != selected.Id)
        {
            LoadProject(selected);
        }
        else
        {
            UpdateProjectBadge(selected);
        }

        _viewModel?.RefreshProjectCards();
        SyncProjectBoardCombo();
    }

    /// <summary>Список плат для фильтра берём из модели, а не из отложенного биндинга.</summary>
    private void SyncProjectBoardCombo()
    {
        _projectBoardCombo ??= this.FindControl<ComboBox>("ProjectBoardCombo");
        if (_projectBoardCombo is null || _viewModel is null)
        {
            return;
        }

        _projectBoardCombo.ItemsSource = _viewModel.ProjectBoards;
        _projectBoardCombo.SelectedIndex = _viewModel.ProjectBoards.Count > 0 ? 0 : -1;
    }

    /// <summary>Глобальное состояние активного проекта. В шапке его не дублируем.</summary>
    private void UpdateProjectBadge(ProjectInfo? project)
    {
        App.ActiveProjectId = project?.Id ?? string.Empty;
        App.ActiveProjectTitle = project?.Title ?? string.Empty;
    }

    /// <summary>Запоминаем открытый Аудит; название и путь показывает сама форма.</summary>
    private void UpdateAuditBadge(string folder)
    {
        var name = System.IO.Path.GetFileName(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        App.ActiveProjectId = string.Empty;
        App.ActiveProjectTitle = name;
    }

    private void LoadProject(ProjectInfo project)
    {
        var tab = App.Options.Drawing
            ? DrawingTab
            : (_viewModel?.SelectedTabIndex ?? 0);

        if (_hmi is not null)
        {
            _hmi.PropertyChanged -= OnHmiPropertyChanged;
            _hmi.ReloadRequested -= OnHmiReloadRequested;
            _hmi.Dispose();
            _hmi = null;
        }

        var repository = CaseRepository.Load(project.Id);

        // Паспорта проекта (Projects\<id>\Passports) догружаются к стандарту.
        App.Passports.Reload(repository.CaseId);
        Program.Log("проект " + repository.CaseId + ": " + repository.SourceDirectory);
        Program.Log("каталог паспортов: " + App.Passports.Catalog.Hardware.Count + " hardware + "
                    + App.Passports.Catalog.Logic.Count + " logic; проект: " + repository.CaseId
                    + (App.Passports.Problems.Count > 0
                        ? "; проблем: " + App.Passports.Problems.Count
                        : string.Empty));

        var viewModel = new CaseWorkspaceViewModel(repository, _widgets);
        viewModel.SelectedTabIndex = Math.Clamp(tab, 0, CaseWorkspaceViewModel.TabCount - 1);
        Program.Log("вкладка при старте: " + viewModel.SelectedTabIndex +
                    (App.Options.Drawing ? " (--drawing)" : string.Empty));

        // Единая точка смены активного проекта: шапка, вкладки и сервисы
        // читают App.ActiveProjectId / модель проекта, а не ComboBox.
        UpdateProjectBadge(project);

        // Новый проект — другая панель: редактор и старый HMI перезагружаем.
        _editorCase = string.Empty;
        PanelEditorHost.Source = null;
        HmiHost.Source = null;

        DataContext = viewModel;
        SyncProjectBoardCombo();
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_viewModel?.SelectedTabIndex == PanelEditorTab)
                {
                    EnsurePanelEditor();
                }

                if (_viewModel?.SelectedTabIndex == DrawingTab)
                {
                    DrawingPage.Reload();
                }

                ApplyHmiViewport();
                FontSize = _uiFontSize;
            },
            DispatcherPriority.Loaded);
    }

    private void StartHardwareApi(CaseWorkspaceViewModel viewModel)
    {
        _hardwareApi?.Dispose();
        try
        {
            _hardwareApi = new HardwareApiServer(new HardwareService(viewModel.Case));
            _hardwareApi.Start();
            viewModel.SetHardwareApi(_hardwareApi.Started, _hardwareApi.Url, _hardwareApi.Error);
        }
        catch (Exception ex)
        {
            viewModel.SetHardwareApi(false, string.Empty, ex.Message);
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel is not null)
        {
            _viewModel.ChatMessages.CollectionChanged -= OnChatMessagesChanged;
            _viewModel.PropertyChanged -= OnWorkspacePropertyChanged;
        }

        if (_hmi is not null)
        {
            _hmi.PropertyChanged -= OnHmiPropertyChanged;
            _hmi.ReloadRequested -= OnHmiReloadRequested;
            _hmi.Dispose();
        }

        _viewModel = DataContext as CaseWorkspaceViewModel;
        if (_viewModel is not null)
        {
            _viewModel.ChatMessages.CollectionChanged += OnChatMessagesChanged;
            _viewModel.PropertyChanged += OnWorkspacePropertyChanged;
            StartHardwareApi(_viewModel);
        }

        _hmi = _viewModel?.Hmi;
        if (_hmi is not null)
        {
            _hmi.PropertyChanged += OnHmiPropertyChanged;
            _hmi.ReloadRequested += OnHmiReloadRequested;
        }

        // API снимков: /api/render, /api/shot, /api/geometry, /api/preview.
        PreviewBridge.Capture = CapturePreviewAsync;
        PreviewBridge.GeometryJson = BuildGeometryJsonAsync;
        PreviewBridge.SetDevice = SetPreviewDeviceAsync;
        PreviewBridge.ShowcaseShot = ShowcaseShot;

        Dispatcher.UIThread.Post(ApplyHmiViewport, DispatcherPriority.Loaded);
        Dispatcher.UIThread.Post(
            () => FontSize = _uiFontSize,
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// GET|POST /api/showcase-shot?out=...png|webp&amp;theme=luma-1&amp;privacy=1&amp;quality=78
    /// Полный кадр главного окна Studio через собственный RenderTargetBitmap. Privacy
    /// закрашивает личные пути/IP в готовом PNG; после кадра возвращается прежняя тема.
    /// </summary>
    public string ShowcaseShot(IReadOnlyDictionary<string, string> query)
    {
        string Arg(string name) => query.TryGetValue(name, out var v) ? v ?? "" : "";
        var output = Arg("out").Trim();
        if (output.Length == 0) return JsonSerializer.Serialize(new { ok = false, error = "не задан out" });
        output = Path.GetFullPath(output);
        var format = Arg("format").TrimStart('.').ToLowerInvariant();
        if (format.Length == 0) format = Path.GetExtension(output).TrimStart('.').ToLowerInvariant();
        if (format is not ("png" or "webp"))
            return JsonSerializer.Serialize(new { ok = false, error = "формат только png или webp" });
        var quality = int.TryParse(Arg("quality"), out var q) ? Math.Clamp(q, 1, 100) : 100;
        var privacy = Arg("privacy") != "0";
        var requested = Arg("theme").Trim().ToLowerInvariant();
        var known = ThemeManager.Has(requested) ? ThemeManager.Resolve(requested).Id : "";
        var previous = ThemeManager.Current.Id;
        string? captureFile = null;
        string? temp = null;
        var error = "";
        var redacted = 0;
        try
        {
            if (known.Length > 0 && !known.Equals(previous, StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.UIThread.InvokeAsync(() => ThemeManager.Apply(known, persist: false)).GetAwaiter().GetResult();
                Thread.Sleep(700);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output) ?? ".");
            temp = Path.Combine(Path.GetTempPath(), "sia-aistudio-showcase-" + Guid.NewGuid().ToString("N") + ".png");
            // Родной Avalonia RenderTargetBitmap рисует саму оболочку и страницу Аудита:
            // без оконного композитора, без чужих окон и без системной тени.
            captureFile = Dispatcher.UIThread.InvokeAsync(() =>
            {
                var w = Math.Max(1, (int)Math.Round(Bounds.Width));
                var h = Math.Max(1, (int)Math.Round(Bounds.Height));
                using var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
                rtb.Render(this);
                rtb.Save(temp);
                return temp;
            }).GetAwaiter().GetResult();
            if (!File.Exists(temp) || new FileInfo(temp).Length == 0)
            {
                captureFile = null;
                error = "RenderTargetBitmap вернул пустой кадр";
            }
            else
            {
                if (privacy)
                {
                    var size = ShowcaseExport.RasterSize(captureFile);
                    redacted = Dispatcher.UIThread.InvokeAsync(() =>
                        ShowcaseExport.RedactPrivateText(this, captureFile, size.Width, size.Height)).GetAwaiter().GetResult();
                }
                if (format == "png") { File.Copy(captureFile, output, true); captureFile = output; }
                else if (ShowcaseExport.TryWebp(captureFile, output, quality, out error)) captureFile = output;
                else captureFile = null;
            }
        }
        catch (Exception ex) { error = ex.Message; captureFile = null; }
        finally
        {
            try
            {
                if (temp is not null && File.Exists(temp)) File.Delete(temp);
                if (known.Length > 0 && !known.Equals(previous, StringComparison.OrdinalIgnoreCase))
                    Dispatcher.UIThread.InvokeAsync(() => ThemeManager.Apply(previous, persist: false)).GetAwaiter().GetResult();
            }
            catch (Exception ex) { Program.Log("showcase: восстановление темы — " + ex.Message); }
        }
        var dims = captureFile is null ? (0, 0) : ShowcaseExport.RasterSize(captureFile);
        return JsonSerializer.Serialize(new
        {
            ok = captureFile is not null, path = captureFile ?? "", format, theme = ThemeManager.Current.Id,
            privacy, privacy_redacted = redacted, width = dims.Item1, height = dims.Item2, error
        });
    }

    private async void OnNewProject(object? sender, RoutedEventArgs e)
    {
        var name = await NewProjectWindow.ShowAsync(this);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var created = ProjectRegistry.Create(name, _viewModel?.Case.CaseId);
            RefreshProjects(created.Id);
        }
        catch (Exception ex)
        {
            _viewModel?.AddProjectError("Не удалось создать проект: " + ex.Message);
        }
    }

    /// <summary>Открыть готовую папку проекта только для чтения — Аудит без сборки.</summary>
    private async void OnOpenAuditFolderClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null)
            {
                return;
            }

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Папка проекта для Аудита",
                AllowMultiple = false
            });
            var folder = folders.FirstOrDefault();
            var path = folder?.Path.LocalPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            OpenAuditFolder(path);
        }
        catch (Exception ex)
        {
            _viewModel?.AddProjectError("Не удалось открыть папку: " + ex.Message);
        }
    }

    private void OnOpenAuditPathClick(object? sender, RoutedEventArgs e)
    {
        var path = _auditFolder.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            _viewModel?.AddProjectError("Укажите путь к папке проекта");
            return;
        }

        OpenAuditFolder(path);
    }

    private void OpenAuditFolder(string path)
    {
        if (!IsFbdDirectory(FbdProgramPath.Text?.Trim()))
        {
            LoadFbdProgramPath();
        }

        if (!IsFbdDirectory(FbdProgramPath.Text?.Trim()))
        {
            _viewModel?.AddProjectError("Сначала укажите папку SiaPLC-FBD-Mini на шаге 1");
            return;
        }

        if (!System.IO.Directory.Exists(path))
        {
            _viewModel?.AddProjectError("Папка не найдена: " + path);
            return;
        }

        _auditFolder = path;
        UpdateAuditBadge(path);
        AuditFolderPage.Open(path);
        SaveLastAuditFolder(path);
        var name = System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
        HmiLaunchProject.Text = name;
        FbdLaunchProject.Text = name + " · scheme.json";
        ShowAuditTab();
    }

    /// <summary>Открыть папку, которую передала уже работающей Студии вторая копия.</summary>
    public void OpenAuditFolderFromSecondInstance(string path) => OpenAuditFolder(path);

    private static string FbdPathFile =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "fbd-mini.path");

    private void LoadFbdProgramPath()
    {
        string? saved = null;
        try
        {
            if (System.IO.File.Exists(FbdPathFile))
            {
                saved = System.IO.File.ReadAllText(FbdPathFile).Trim();
            }
        }
        catch
        {
            saved = null;
        }

        var directory = IsFbdDirectory(saved)
            ? saved
            : System.IO.Path.GetDirectoryName(FindProgram("SiaPLC-FBD-Mini.exe"));
        FbdProgramPath.Text = directory ?? string.Empty;
        if (IsFbdDirectory(directory))
        {
            SaveFbdPath(directory!);
        }

        var lastAudit = ReadLastAuditFolder();
        if (!string.IsNullOrWhiteSpace(lastAudit))
        {
            _auditFolder = lastAudit;
        }

        UpdateFbdProgramStatus();
    }

    private static string LastAuditFile =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "last-audit.path");

    private static void SaveLastAuditFolder(string path)
    {
        try
        {
            System.IO.File.WriteAllText(LastAuditFile, path);
        }
        catch
        {
            // история не критична
        }
    }

    private static string? ReadLastAuditFolder()
    {
        try
        {
            if (!System.IO.File.Exists(LastAuditFile))
            {
                return null;
            }

            var path = System.IO.File.ReadAllText(LastAuditFile).Trim();
            return System.IO.Directory.Exists(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsFbdDirectory(string? directory) =>
        !string.IsNullOrWhiteSpace(directory)
        && System.IO.File.Exists(System.IO.Path.Combine(directory, "SiaPLC-FBD-Mini.exe"));

    private void SaveFbdPath(string directory)
    {
        try
        {
            System.IO.File.WriteAllText(FbdPathFile, directory);
        }
        catch
        {
            // путь останется в поле; файл настроек не критичен
        }
    }

    private void UpdateFbdProgramStatus()
    {
        var directory = FbdProgramPath.Text?.Trim();
        FbdProgramStatus.Text = IsFbdDirectory(directory)
            ? "Найдено: " + System.IO.Path.Combine(directory!, "SiaPLC-FBD-Mini.exe")
            : "SiaPLC-FBD-Mini.exe не найдена — выберите папку программы";
    }

    private async void OnPickFbdMiniClick(object? sender, RoutedEventArgs e)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
        {
            return;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Папка SiaPLC-FBD-Mini",
            AllowMultiple = false
        });
        var path = folders.FirstOrDefault()?.Path.LocalPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        FbdProgramPath.Text = path;
        SaveFbdPath(path);
        UpdateFbdProgramStatus();
    }

    private void OnCheckFbdMiniClick(object? sender, RoutedEventArgs e)
    {
        var directory = FbdProgramPath.Text?.Trim();
        if (!IsFbdDirectory(directory))
        {
            _viewModel?.AddProjectError("В этой папке нет SiaPLC-FBD-Mini.exe");
            UpdateFbdProgramStatus();
            return;
        }

        SaveFbdPath(directory!);
        UpdateFbdProgramStatus();
    }

    private void OnOpenFbdProjectsClick(object? sender, RoutedEventArgs e)
    {
        var directory = FbdProgramPath.Text?.Trim();
        if (!IsFbdDirectory(directory))
        {
            _viewModel?.AddProjectError("Сначала укажите папку SiaPLC-FBD-Mini");
            return;
        }

        LaunchExternal("SiaPLC-FBD-Mini.exe", "--projects", "");
    }

    private static int ReadFbdApiPort(string directory)
    {
        try
        {
            var config = System.IO.Path.Combine(directory, "config.json");
            if (System.IO.File.Exists(config))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(config));
                if (doc.RootElement.TryGetProperty("port", out var port) && port.TryGetInt32(out var value))
                {
                    return value;
                }
            }
        }
        catch
        {
            // остаётся штатный порт
        }

        return 48841;
    }

    private void OnOpenHmiMiniClick(object? sender, RoutedEventArgs e)
    {
        var folder = AuditFolderPage.CurrentFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = _auditFolder.Trim();
        }

        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
        {
            _viewModel?.AddProjectError("Сначала укажите папку проекта для Аудита");
            return;
        }

        LaunchExternal("SiaPLC-HMI-Mini.exe", "--case", CaseId(folder));
    }

    private void OnOpenFbdMiniClick(object? sender, RoutedEventArgs e)
    {
        var folder = AuditFolderPage.CurrentFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = _auditFolder.Trim();
        }

        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
        {
            _viewModel?.AddProjectError("Сначала укажите папку проекта для Аудита");
            return;
        }

        // Ровно команда схемы: без диспетчера; --show только поднимает окно из трея.
        LaunchExternal("SiaPLC-FBD-Mini.exe", "--show", "");
    }

    /// <summary>HMI-Mini ждёт кейс вида «Автор/Проект» относительно папки Projects.</summary>
    private static string CaseId(string folder)
    {
        var marker = System.IO.Path.DirectorySeparatorChar + "Projects" + System.IO.Path.DirectorySeparatorChar;
        var index = folder.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        var relative = index >= 0 ? folder[(index + marker.Length)..] : System.IO.Path.GetFileName(folder);
        return relative.Replace(System.IO.Path.DirectorySeparatorChar, '/').Trim('/');
    }

    private void LaunchExternal(string exeName, string flag, string value)
    {
        try
        {
            var configuredFbd = FbdProgramPath.Text?.Trim();
            var exe = exeName.Equals("SiaPLC-FBD-Mini.exe", StringComparison.OrdinalIgnoreCase)
                && IsFbdDirectory(configuredFbd)
                    ? System.IO.Path.Combine(configuredFbd!, exeName)
                    : FindProgram(exeName);
            if (exe is null)
            {
                _viewModel?.AddProjectError("Не найдена программа: " + exeName);
                return;
            }

            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? string.Empty
            };
            if (!string.IsNullOrWhiteSpace(flag))
            {
                start.ArgumentList.Add(flag);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    start.ArgumentList.Add(value);
                }
            }
            Process.Start(start);
        }
        catch (Exception ex)
        {
            _viewModel?.AddProjectError("Не удалось открыть " + exeName + ": " + ex.Message);
        }
    }

    private static string? FindProgram(string exeName)
    {
        try
        {
            var roots = new[]
            {
                @"C:\SiaGlobe\Arhive\SiaSync\Projects\DEBUG_ZIP",
                @"C:\SiaGlobe\Arhive\SiaSync\Projects\RELEASE"
            };
            foreach (var root in roots)
            {
                if (!System.IO.Directory.Exists(root))
                {
                    continue;
                }

                var direct = System.IO.Directory
                    .EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly)
                    .Select(dir => System.IO.Path.Combine(dir, exeName))
                    .FirstOrDefault(System.IO.File.Exists);
                if (direct is not null)
                {
                    return direct;
                }
            }

            var projects = @"C:\SiaGlobe\Arhive\SiaSync\Projects";
            return System.IO.Directory.Exists(projects)
                ? System.IO.Directory.EnumerateFiles(projects, exeName, SearchOption.AllDirectories)
                    .FirstOrDefault(path => !path.Contains("publish", StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private void OnNavSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex >= 0
            && NavList.SelectedIndex < Tabs.ItemCount
            && Tabs.SelectedIndex != NavList.SelectedIndex)
        {
            Tabs.SelectedIndex = NavList.SelectedIndex;
        }
    }

    private void ShowAuditTab()
    {
        if (CaseWorkspaceViewModel.AuditTab < Tabs.ItemCount)
        {
            Tabs.SelectedIndex = CaseWorkspaceViewModel.AuditTab;
            NavList.SelectedIndex = CaseWorkspaceViewModel.AuditTab;
        }

        if (_viewModel is not null)
        {
            _viewModel.SelectedTabIndex = CaseWorkspaceViewModel.AuditTab;
        }
    }

    private static string HtmlDataUri(string html) =>
        "data:text/html;charset=utf-8," + Uri.EscapeDataString(html);

    private string WebViewDemoHtml() =>
        "<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\">" +
        "<style>html,body{margin:0;height:100%;background:#0b1220;color:#e8f0ff;" +
        "font-family:'Segoe UI',Arial,sans-serif;font-size:" + _uiFontSize + "px}main{padding:28px} " +
        "h1{margin:0 0 12px;font-size:1em;font-weight:600}p{margin:0 0 12px;line-height:1.5}" +
        "pre{margin:0;padding:12px;border:1px solid #24344d;border-radius:10px;" +
        "background:#111c2e;color:#9ad0ff;font-size:1em;white-space:pre-wrap}</style></head>" +
        "<body><main><h1>WebView2 работает</h1>" +
        "<p>Это простой HTML-текст, выведенный внутри SiaPLC-AiStudio.</p>" +
        "<pre>&lt;h1&gt;WebView2 работает&lt;/h1&gt;\n&lt;p&gt;Это простой HTML-текст...&lt;/p&gt;</pre>" +
        "</main></body></html>";

    private static string? AuditFolderArgument()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--audit", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Length && args[i + 1].Length > 0)
            {
                return args[i + 1].Trim('"');
            }

            if (args[i].StartsWith("--audit=", StringComparison.OrdinalIgnoreCase)
                && args[i].Length > "--audit=".Length)
            {
                return args[i]["--audit=".Length..].Trim('"');
            }
        }

        return null;
    }

    private static ProjectCard? CardFrom(object? sender) =>
        (sender as Control)?.DataContext as ProjectCard;

    private void OnProjectsScaleDown(object? sender, RoutedEventArgs e) =>
        _viewModel?.ChangeProjectScale(-1);

    private void OnProjectsScaleUp(object? sender, RoutedEventArgs e) =>
        _viewModel?.ChangeProjectScale(1);

    private void OnProjectBoardChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox combo && combo.SelectedItem is string board && _viewModel is not null)
        {
            _viewModel.ProjectBoard = board;
        }
    }

    private void OnProjectsResetFilters(object? sender, RoutedEventArgs e) =>
        _viewModel?.ResetProjectFilters();

    private void OnOpenProjectCard(object? sender, RoutedEventArgs e)
    {
        var card = CardFrom(sender);
        if (card is null)
        {
            return;
        }

        var project = ProjectRegistry.Get(card.Id);
        if (project is null)
        {
            return;
        }

        LoadProject(project);
        if (_viewModel is not null)
        {
            _viewModel.SelectedTabIndex = CaseWorkspaceViewModel.OverviewTab;
        }
    }

    private async void OnDuplicateProjectCard(object? sender, RoutedEventArgs e)
    {
        var card = CardFrom(sender);
        if (card is null)
        {
            return;
        }

        var name = await NewProjectWindow.ShowAsync(this);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var created = ProjectRegistry.Create(name, card.Id);
            RefreshProjects(created.Id);
            _viewModel?.RefreshProjectCards();
        }
        catch (Exception ex)
        {
            _viewModel?.AddProjectError("Не удалось дублировать проект: " + ex.Message);
        }
    }

    private async void OnDeleteProjectCard(object? sender, RoutedEventArgs e)
    {
        var card = CardFrom(sender);
        if (card is null)
        {
            return;
        }

        var confirmation = new ConfirmationService(() => this);
        var approved = await confirmation.ConfirmAsync(
            "Удалить проект",
            "Удалить проект «" + card.Title + "» вместе с папкой " + card.Directory
            + "? Действие необратимо.");
        if (!approved)
        {
            return;
        }

        try
        {
            var root = Path.GetFullPath(ProjectRegistry.ProjectsRoot);
            var target = Path.GetFullPath(card.Directory);
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                _viewModel?.AddProjectError("Папка проекта вне каталога проектов — удаление отменено.");
                return;
            }

            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }

            var remaining = ProjectRegistry.List()
                .Where(item => !item.Id.Equals(card.Id, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var currentId = _viewModel?.Case.CaseId;
            var nextId = currentId is not null
                         && currentId.Equals(card.Id, StringComparison.OrdinalIgnoreCase)
                ? remaining.FirstOrDefault()?.Id
                : currentId;
            RefreshProjects(nextId);
            _viewModel?.RefreshProjectCards();
        }
        catch (Exception ex)
        {
            _viewModel?.AddProjectError("Не удалось удалить проект: " + ex.Message);
        }
    }

    /// <summary>Кнопки шапки: подписи и подсказки из текущего языка (RU/EN/ZH).</summary>
    private void ConfigureChromeButtons()
    {
        ChromeOptions.SetButtons(
            new ChromeButton
            {
                Text = Loc.T("Пути"),
                Style = ChromeButtonStyle.Soft,
                Tip = Loc.T("Пути стандартов: паспорта, виджеты, секреты"),
                Click = () => OnPathsClick(this, new RoutedEventArgs())
            },
            new ChromeButton
            {
                Glyph = "\uE713",
                Tip = Loc.T("Настройки"),
                Click = () => OnSettingsClick(this, new RoutedEventArgs())
            });
    }

    /// <summary>
    /// Стандарт основной программы: три языка, затем четыре темы. Значения
    /// «RU / EN / ZH» и коды тем — не переводятся: это имена вариантов.
    /// </summary>
    private StackPanel BuildHeaderSwitcher()
    {
        var switcher = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        foreach (string code in Loc.Codes)
        {
            var language = code;
            var button = CreateHeaderPill(language.ToUpperInvariant(), 42);
            button.Click += (_, _) => ChangeLanguage(language);
            _languageButtons[language] = button;
            switcher.Children.Add(button);
        }

        switcher.Children.Add(new Border
        {
            Width = 1,
            Height = 20,
            Margin = new Thickness(8, 0),
            Background = ThemeManager.Br("ThLineBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });

        foreach (string id in new[] { "qubit-11", "luma-1", "vectra-9", "kiber-7" })
        {
            var theme = ThemeManager.Themes.FirstOrDefault(t =>
                t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (theme is null) continue;

            var themeId = theme.Id;
            var button = CreateHeaderPill(theme.DisplayName, 0);
            button.Click += (_, _) =>
            {
                if (!ThemeManager.Current.Id.Equals(themeId, StringComparison.OrdinalIgnoreCase))
                {
                    ThemeManager.Apply(themeId, persist: true);
                }
            };
            _themeButtons[themeId] = button;
            switcher.Children.Add(button);
        }

        return switcher;
    }

    private static Button CreateHeaderPill(string caption, double fixedWidth)
    {
        var button = new Button
        {
            Content = caption,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        button.Classes.Add("header-pill");
        if (fixedWidth > 0) button.Width = fixedWidth;
        return button;
    }

    /// <summary>Подсветить текущий язык и тему после любого способа их смены.</summary>
    private void RefreshHeaderState()
    {
        foreach (var pair in _languageButtons)
        {
            pair.Value.Classes.Set("active", pair.Key == Loc.Language);
            ToolTip.SetTip(pair.Value, Loc.T("Язык интерфейса") + ": " + pair.Key.ToUpperInvariant());
        }

        foreach (var pair in _themeButtons)
        {
            pair.Value.Classes.Set("active",
                pair.Key.Equals(ThemeManager.Current.Id, StringComparison.OrdinalIgnoreCase));
            ToolTip.SetTip(pair.Value, Loc.T("Тема оформления") + ": " + (pair.Value.Content as string ?? pair.Key));
        }
    }

    private void RefreshWebViewHtml()
    {
        if (WebViewDemoHost is not null)
        {
            WebViewDemoHost.Source = HtmlDataUri(WebViewDemoHtml());
        }
    }

    /// <summary>
    /// Масштаб формы — на весь интерфейс: меню, вкладки, карточки, подвал.
    /// Размер текста задаётся FontSize окна, и его наследует каждая подпись: своих
    /// чисел у текста нет. Иначе шрифт применялся бы дважды и размеры «плыли».
    /// </summary>
    private void ApplyFontScale()
    {
        var zoom = Math.Clamp(UiSettingsStore.Current.Zoom, 0.8, 1.4);
        if (GlobalScale is not null)
        {
            GlobalScale.LayoutTransform = new ScaleTransform(zoom, zoom);
        }
        // Масштаб формы теперь один — GlobalScale, как в FBD-Mini.
        if (WorkspaceScale is not null)
        {
            WorkspaceScale.LayoutTransform = null;
        }
    }

    private void OnChatMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Чата в окне больше нет: помощник локальный и живёт вне программы.
        // Пересчёт масштаба оставляем — список сообщений больше не отображается.
        Dispatcher.UIThread.Post(
            () => FontSize = _uiFontSize,
            DispatcherPriority.Background);
    }

    /// Инспектор виджетов — отдельная программа: запускаем её exe.
    private void OnOpenInspector(object? sender, RoutedEventArgs e)
    {
        try
        {
            // Ищем инспектор рядом со студией: в её папке и на 1–3 уровня выше
            // (в Projects\DEBUG_NOZIP он лежит соседней папкой).
            var candidates = new System.Collections.Generic.List<string>();
            var dir = AppContext.BaseDirectory;
            for (var level = 0; level < 4; level++)
            {
                candidates.Add(Path.Combine(dir, "SiaWidgetInspector", "SiaWidgetInspector.exe"));
                candidates.Add(Path.Combine(dir, "SiaWidgetInspector.exe"));
                var parent = Directory.GetParent(dir)?.FullName;
                if (parent is null)
                {
                    break;
                }

                dir = parent;
            }
            var projectsRoot = App.Settings.Paths.ProjectsDirectory;
            if (!string.IsNullOrWhiteSpace(projectsRoot))
            {
                var sibling = Path.GetFullPath(Path.Combine(projectsRoot, "..", "..", "DEBUG_ZIP", "SiaWidgetInspector", "SiaWidgetInspector.exe"));
                candidates.Add(sibling);
            }
            foreach (var exe in candidates)
            {
                if (File.Exists(exe))
                {
                    // Инспектор открывается на единственном стандарте — папке из «Путей».
                    var standard = App.Settings.Paths.WidgetsDirectory;
                    if (string.IsNullOrWhiteSpace(standard) || !Directory.Exists(standard))
                    {
                        standard = Path.Combine(Path.GetDirectoryName(exe)!, "widgets");
                    }

                    Program.Log("инспектор: запуск " + exe + " --root " + standard);
                    var info = new System.Diagnostics.ProcessStartInfo(exe)
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe),
                        UseShellExecute = false
                    };
                    info.ArgumentList.Add("--root");
                    info.ArgumentList.Add(standard);
                    System.Diagnostics.Process.Start(info);
                    return;
                }
            }

            Program.Log("инспектор: exe не найден рядом со студией");
        }
        catch (Exception ex)
        {
            Program.Log("инспектор: ОШИБКА запуска — " + ex.Message);
        }
    }

private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CaseWorkspaceViewModel.SelectedTabIndex))
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    if (_viewModel?.SelectedTabIndex == PanelEditorTab)
                    {
                        EnsurePanelEditor();
                    }

                    if (_viewModel?.SelectedTabIndex == DrawingTab)
                    {
                        DrawingPage.Reload();
                    }

                    FontSize = _uiFontSize;
                    SyncWebViewBounds();
                },
                DispatcherPriority.Loaded);
        }
    }

    private void OnHmiPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HmiPreviewViewModel.IsPhone)
            or nameof(HmiPreviewViewModel.IsTablet)
            or nameof(HmiPreviewViewModel.ViewportWidth))
        {
            Dispatcher.UIThread.Post(ApplyHmiViewport, DispatcherPriority.Loaded);
        }
    }

    private void OnHmiReloadRequested()
    {
        HmiHost.ResetJsErrors();
        WebDiagnostics.Reset();
        UpdateWebJsBadge();
        HmiHost.Reload();
    }

    private void OnWebJsError(string where, string message)
    {
        Program.Log($"js UI ({where}): {message}");
        WebDiagnostics.Report(where, message);
        UpdateWebJsBadge();
    }

    private void UpdateWebJsBadge()
    {
        if (PanelEditorJsStatus is null)
        {
            return;
        }

        var count = (PanelEditorHost?.JsErrorCount ?? 0) + (HmiHost?.JsErrorCount ?? 0);
        PanelEditorJsStatus.Text = count == 0 ? "JS: ошибок нет" : $"JS ошибок: {count}";
        PanelEditorJsStatus.Foreground = new SolidColorBrush(Color.Parse(count == 0 ? "#7DD3A7" : "#F87171"));
        var last = PanelEditorHost?.LastJsError ?? string.Empty;
        if (last.Length == 0)
        {
            last = HmiHost?.LastJsError ?? string.Empty;
        }
        ToolTip.SetTip(PanelEditorJsStatus, last.Length == 0 ? "Ошибок JavaScript не найдено" : last);
    }

    /// <summary>Редактор интерфейса: web\panel-editor, проект в query. Грузится при первом открытии вкладки.</summary>
    private void EnsurePanelEditor()
    {
        var caseId = _viewModel?.Case.CaseId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return;
        }

        if (string.Equals(_editorCase, caseId, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(PanelEditorHost.Source))
        {
            return;
        }

        var url = StudioApi.Url(
            "/panel-editor/panel-editor.html?case=" + Uri.EscapeDataString(caseId) +
            "&v=" + (typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "0"));
        _editorCase = caseId;
        PanelEditorHost.Source = url;
    }

    private void OnPanelEditorReloadClick(object? sender, RoutedEventArgs e)
    {
        PanelEditorHost.ResetJsErrors();
        WebDiagnostics.Reset();
        UpdateWebJsBadge();
        PanelEditorHost.Reload();
    }

    private void OnPanelEditorBrowserClick(object? sender, RoutedEventArgs e)
    {
        var caseId = _viewModel?.Case.CaseId ?? string.Empty;
        if (caseId.Length == 0)
        {
            return;
        }

        try
        {
            var url = StudioApi.Url(
                "/panel-editor/panel-editor.html?case=" + Uri.EscapeDataString(caseId));
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // браузер не открылся — редактор остаётся в окне
        }
    }

    /// <summary>
    /// Снимок предпросмотра для API: /api/render и /api/shot.
    /// device = phone|tablet переключает устройство прямо в окне, чтобы снимок
    /// был ровно того размера, который просили.
    /// </summary>
    private async Task<byte[]> CapturePreviewAsync(string? device)
    {
        await EnsurePreviewVisibleAsync();

        if (!string.IsNullOrWhiteSpace(device) && !await SetPreviewDeviceAsync(device))
        {
            throw new InvalidOperationException("устройство не распознано: " + device + " (phone|tablet)");
        }

        // Смена устройства перестраивает кадр — снимаем, когда он устоялся.
        await Task.Delay(600);

        var done = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            try
            {
                done.TrySetResult(await HmiHost.CapturePreviewPngAsync());
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });

        var bytes = await done.Task;
        RestoreEditorView();
        return bytes;
    }

    private void RestoreEditorView()
    {
        HmiStage.IsVisible = false;
        PanelEditorHost.IsVisible = true;
    }

    private async Task<bool> SetPreviewDeviceAsync(string device)
    {
        var applied = await Dispatcher.UIThread.InvokeAsync(() => _hmi?.SetDeviceByName(device) ?? false);
        if (applied)
        {
            await Task.Delay(450);
        }

        return applied;
    }

    /// <summary>
    /// Предпросмотр живёт на вкладке «Интерфейс» (5). Если вкладка не открыта,
    /// WebView2 ещё не создан — снимок и геометрия не получатся. Открываем её сами.
    /// </summary>
    private async Task EnsurePreviewVisibleAsync()
    {
        var switched = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var changed = false;
            if (_viewModel is not null && _viewModel.SelectedTabIndex != PanelEditorTab)
            {
                _viewModel.SelectedTabIndex = PanelEditorTab;
                changed = true;
            }

            if (!HmiStage.IsVisible || PanelEditorHost.IsVisible)
            {
                PanelEditorHost.IsVisible = false;
                HmiStage.IsVisible = true;
                changed = true;
            }

            var url = _hmi?.PanelUrl ?? string.Empty;
            if (url.Length > 0 && !string.Equals(HmiHost.Source, url, StringComparison.OrdinalIgnoreCase))
            {
                HmiHost.Source = url;
                changed = true;
            }

            return changed;
        });

        if (switched)
        {
            await Task.Delay(900);
        }
    }

    /// <summary>Геометрия предпросмотра: устройство, вьюпорт, масштаб, место на экране.</summary>
    private async Task<string> BuildGeometryJsonAsync()
    {
        await EnsurePreviewVisibleAsync();

        return await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var attached = TopLevel.GetTopLevel(HmiHost) is not null;
            object? screen = null;
            if (attached)
            {
                var topLeft = HmiHost.PointToScreen(new Point(0, 0));
                var bottomRight = HmiHost.PointToScreen(new Point(HmiHost.Bounds.Width, HmiHost.Bounds.Height));
                screen = new
                {
                    x = topLeft.X,
                    y = topLeft.Y,
                    width = bottomRight.X - topLeft.X,
                    height = bottomRight.Y - topLeft.Y
                };
            }

            var work = Screens.Primary?.WorkingArea ?? default;
            var payload = new
            {
                ok = true,
                app = "SiaPLC-AiStudio",
                attached,
                panel = StudioApi.ActivePanelId,
                url = _hmi?.PanelUrl ?? string.Empty,
                device = _hmi?.DeviceName ?? "tablet",
                viewport = new { width = _hmi?.ViewportWidth ?? 0, height = _hmi?.ViewportHeight ?? 0 },
                zoom = HmiHost.ZoomFactor,
                host = new
                {
                    x = HmiHost.Bounds.X,
                    y = HmiHost.Bounds.Y,
                    width = HmiHost.Bounds.Width,
                    height = HmiHost.Bounds.Height
                },
                screen,
                workingArea = new { x = work.X, y = work.Y, width = work.Width, height = work.Height },
                window = new
                {
                    state = WindowState.ToString(),
                    width = ClientSize.Width,
                    height = ClientSize.Height
                }
            };

            var json = System.Text.Json.JsonSerializer.Serialize(payload);
            RestoreEditorView();
            return json;
        });
    }

    private void OnHmiReloadClick(object? sender, RoutedEventArgs e) => _hmi?.ReloadCommand.Execute(null);

    private void OnHmiReady(object? sender, EventArgs e)
    {
        _hmi?.SetWebViewReady();
        ApplyWebLanguage();
        Dispatcher.UIThread.Post(
            () =>
            {
                ApplyHmiViewport();
                HmiHost.RequestViewportMeasurement();
            },
            DispatcherPriority.Loaded);
    }

    private void OnHmiFailed(object? sender, string message) => _hmi?.SetWebViewError(message);

    private void OnHmiViewportMeasured(object? sender, string viewport) => _hmi?.SetMeasuredViewport(viewport);

    /// <summary>
    /// Передать язык web-части: i18n.js применит пакет web/lang/&lt;code&gt;.json
    /// без перезагрузки и продолжит переводить динамически добавленные узлы.
    /// </summary>
    private void ApplyWebLanguage()
    {
        var code = Loc.Language;
        if (code is not ("ru" or "en" or "zh")) code = "ru";
        var script =
            "(function(){document.documentElement.lang='" + code + "';" +
            "if(window.SiaI18n&&window.SiaI18n.set)window.SiaI18n.set('" + code + "');})();";
        foreach (var host in new[] { PanelEditorHost, HmiHost })
        {
            if (host is { IsReady: true })
            {
                try { _ = host.ExecuteScriptAsync(script); }
                catch (Exception ex) { Program.Log("язык web: " + ex.Message); }
            }
        }
    }

    /// <summary>
    /// Вписывает выбранный вьюпорт в сцену. Вместо масштабирования контрола
    /// меняем ZoomFactor WebView2: CSS-вьюпорт остаётся ровно 390×844 или 1024×768.
    /// </summary>
    /// <summary>Окно разворачивается не мгновенно — через секунду ещё раз подгоняем панели.</summary>
    private async System.Threading.Tasks.Task SyncAfterStartAsync()
    {
        await System.Threading.Tasks.Task.Delay(900);
        SyncWebViewBounds();
    }

    /// <summary>Панели WebView2 подгоняются под своё место: после старта, разворота и смены вкладки.</summary>
    private void SyncWebViewBounds()
    {
        PanelEditorHost?.SyncBounds();
        HmiHost?.SyncBounds();
    }
    private void ApplyHmiViewport()
    {
        if (_hmi is null || HmiStage.Bounds.Width <= 1 || HmiStage.Bounds.Height <= 1)
        {
            return;
        }

        const double padding = 26;
        var availableWidth = Math.Max(1, HmiStage.Bounds.Width - padding);
        var availableHeight = Math.Max(1, HmiStage.Bounds.Height - padding);
        var scale = Math.Min(availableWidth / _hmi.ViewportWidth, availableHeight / _hmi.ViewportHeight);
        scale = Math.Clamp(scale, 0.25, 1.0);

        var width = Math.Round(_hmi.ViewportWidth * scale, 1);
        var height = Math.Round(_hmi.ViewportHeight * scale, 1);
        if (Math.Abs(scale - _lastScale) < 0.002
            && Math.Abs(width - _lastWidth) < 0.5
            && Math.Abs(height - _lastHeight) < 0.5)
        {
            return;
        }

        _lastScale = scale;
        _lastWidth = width;
        _lastHeight = height;
        HmiHost.Width = width;
        HmiHost.Height = height;
        HmiHost.ZoomFactor = scale;

        DispatcherTimer.RunOnce(
            () => HmiHost.RequestViewportMeasurement(),
            TimeSpan.FromMilliseconds(220));
        DispatcherTimer.RunOnce(
            () => HmiHost.RequestViewportMeasurement(),
            TimeSpan.FromMilliseconds(900));
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Кнопка «Пути»: папки стандартов и место секретов (выбор сохраняется в local.json).</summary>
    private async void OnPathsClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var viewModel = new PathsViewModel(
                new FolderPickerService(() => this),
                App.Settings,
                App.Passports);

            var saved = await PathsWindow.ShowAsync(this, viewModel);
            if (saved)
            {
                _viewModel?.ReloadCatalog();
            }
        }
        catch (Exception exception)
        {
            _viewModel?.AddProjectError("Пути не сохранены: " + exception.Message);
        }
    }

    /// <summary>MANIFEST-FOOTER-MIT: сайт в подвале — кликабельная ссылка (один клик).</summary>
    private void OnOpenSiteClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://siaplc.ru") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Program.Log("открыть сайт: " + ex.Message);
        }
    }
    private void OnSettingsClick(object? sender, RoutedEventArgs e)
    {
        var context = new SettingsContext
        {
            ProgramId = AppInfo.Name,
            ProgramName = AppInfo.Name,
            Version = AppInfo.Version,
            Mode = AppInfo.Build,
            ProgramDir = AppContext.BaseDirectory,
            GeneralRows = new List<(string, string)>
            {
                ("Проект", _viewModel?.ProjectTitle ?? "—"),
                ("Портов API", StudioApi.Port.ToString()),
                ("Проектов", _projects.Count.ToString()),
                ("Папка данных", AppPaths.LocalDataRoot())
            },
            CheckUpdates = () => Updater.Start(false)
        };

        SettingsWindow.ShowSettings(this, context, ChangeLanguage);
    }

    /// <summary>Язык сменили в новом немодальном окне настроек: config.json, native и web.</summary>
    private void ChangeLanguage(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code == Loc.Language) return;
        Loc.SetLanguage(AppContext.BaseDirectory, code);
    }

    private void OnLanguageChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            UiLocalizer.ReapplyAll();
            ChromeOptions.Subtitle = Loc.T("ИИ-помощник для сборки требований проекта");
            ConfigureChromeButtons();
            // BuildChrome только добавляет новый слой: старую шапку владелец окна
            // снимает сам при смене темы. На смене языка делаем то же до пересборки,
            // иначе прежняя панель перекрывает новую и переключатели исчезают.
            DetachChromePanel();
            BuildChrome();
            RefreshHeaderState();
            ApplyWebLanguage();
            RefreshWebViewHtml();
        });
    }

    private void DetachChromePanel()
    {
        if (_headerSwitcher?.Parent is Panel switcherHost
            && switcherHost.Parent is Border panel
            && panel.Parent is Panel root)
        {
            root.Children.Remove(panel);
        }
    }

    private void OnSettingsChanged()
    {
        Dispatcher.UIThread.Post(ApplyCurrentSettings, DispatcherPriority.ContextIdle);
    }

    private void ApplyCurrentSettings()
    {
        var ui = UiSettingsStore.Current;
        UiSettingsStore.ApplyToWindow(this, ui);
        ApplyKitLook(ui);
        _uiFontSize = (int)Math.Round(ui.FontSize);
        FontSize = _uiFontSize;
        ApplyFontScale();
        RefreshWebViewHtml();
        RefreshHeaderState();
    }

    /// <summary>
    /// Активная тема FBD-Mini → ресурсы старой формы AiStudio. Имена AppBackground/
    /// TextPrimary/AccentBrush остались в разметке, но значения теперь только из
    /// ThemeManager (web/themes/*.json), без собственной палитры окна.
    /// </summary>
    private void ApplyKitLook(UiSettings ui)
    {
        RequestedThemeVariant = Application.Current?.RequestedThemeVariant ?? ThemeVariant.Dark;

        var text = ThemeManager.Br("ThTextBrush");
        var muted = ThemeManager.Br("ThMutedBrush");
        var window = ThemeManager.Br("ThBgBrush");
        var card = ThemeManager.Br("ThPanelBrush");
        var panelAlt = ThemeManager.Br("ThPanelAltBrush");
        var border = ThemeManager.Br("ThLineBrush");
        var accent = ThemeManager.Br("ThAccentBrush");
        var onAccent = ThemeManager.Br("ThPrimaryFgBrush");

        Resources["AppBackground"] = window;
        Resources["CanvasBackdrop"] = ThemeManager.Br("ThBgBrush");
        Resources["ChromeBackground"] = card;
        Resources["StatusBackground"] = panelAlt;
        Resources["SurfaceBackground"] = card;
        Resources["BorderBrushSoft"] = border;
        Resources["DividerBrush"] = border;
        Resources["TextPrimary"] = text;
        Resources["TextSecondary"] = text;
        Resources["TextMuted"] = muted;
        Resources["InputBackground"] = ThemeManager.Br("ThInputBgBrush");
        Resources["InputBorder"] = ThemeManager.Br("ThLineStrongBrush");
        Resources["InputHoverBorder"] = accent;
        Resources["InputForeground"] = text;
        Resources["CaretBrush"] = text;
        Resources["SelectionBrush"] = accent;
        Resources["AccentBrush"] = accent;
        Resources["AccentHoverBrush"] = ThemeManager.Br("ThAccentHoverBrush");
        Resources["OnAccentBrush"] = onAccent;
        Resources["SecondaryBackground"] = panelAlt;
        Resources["SecondaryHover"] = ThemeManager.Br("ThLineBrush");
        Resources["ChipBackground"] = panelAlt;
        Resources["ToolHover"] = panelAlt;
        Resources["ToolPressed"] = ThemeManager.Br("ThLineStrongBrush");
        Resources["ToolboxHover"] = panelAlt;
        Resources["ToolDisabled"] = muted;
        Resources["SuccessBackground"] = ThemeManager.Br("ThGreenSoftBrush");
        Resources["SuccessForeground"] = ThemeManager.Br("ThGreenBrush");
        Resources["DangerBackground"] = ThemeManager.Br("ThAlarmSoftBrush");
        Resources["DangerForeground"] = ThemeManager.Br("ThAlarmBrush");
        Resources["DangerHover"] = ThemeManager.Br("ThAlarmSoftBrush");
        Resources["WarningCardBackground"] = panelAlt;
        Resources["WarningCardBorder"] = border;
        Resources["WarningForeground"] = ThemeManager.Br("ThWarnBrush");

        var headerText = ThemeManager.Br("ThHeaderTextBrush");
        PanelBackground = ThemeManager.Br("ThHeaderBrush");
        Background = window;
        Resources["PanelText"] = headerText;
        Resources["PanelMuted"] = muted;
        Resources["PanelPill"] = panelAlt;
        Resources["PanelHover"] = border;
        if (WorkspaceScale is not null) WorkspaceScale.LayoutTransform = null;
        SyncWebViewBounds();
        WorkspaceRoot.RenderTransformOrigin = new RelativePoint(0, 0, RelativeUnit.Relative);
    }
    /// <summary>Разрешить настоящее закрытие при выходе из трея.</summary>
    public void AllowClose() => _reallyExit = true;

    private void OnChatKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            return;
        }

        if (_viewModel?.SendChatCommand.CanExecute(null) == true)
        {
            _viewModel.SendChatCommand.Execute(null);
        }

        e.Handled = true;
    }
}
