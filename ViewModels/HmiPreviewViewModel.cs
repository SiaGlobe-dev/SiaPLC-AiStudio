/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Threading;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hmi;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.Widgets;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// HMI-предпросмотр: реальные HTML/CSS/JS из IR, локальный HMI-сервер
/// и два вьюпорта — телефон 390×844 и планшет 1024×768.
/// </summary>
public sealed class HmiPreviewViewModel : ViewModelBase, IDisposable
{
    private readonly CaseRepository _case;
    private readonly WidgetsViewModel? _widgets;
    private bool _isPhone;
    private bool _disposed;
    private HmiBundle? _bundle;
    private HmiSimulator? _simulator;
    private DispatcherTimer? _stateTimer;
    private string _startupError = string.Empty;
    private string _webViewError = string.Empty;
    private string _measuredViewport = "—";
    private DateTime _lastTickAt = DateTime.MinValue;

    public HmiPreviewViewModel()
        : this(CaseRepository.Load())
    {
    }

    public HmiPreviewViewModel(CaseRepository repository)
        : this(repository, null)
    {
    }

    public HmiPreviewViewModel(CaseRepository repository, WidgetsViewModel? widgets)
    {
        _case = repository;
        _widgets = widgets;

        ShowPhoneCommand = new RelayCommand(() => SetDevice(true));
        ShowTabletCommand = new RelayCommand(() => SetDevice(false));
        ReloadCommand = new RelayCommand(() => ReloadRequested?.Invoke());
        OpenInBrowserCommand = new RelayCommand(OpenInBrowser, () => PanelUrl.Length > 0);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        RegenerateCommand = new RelayCommand(Regenerate);

        StartDemo();
    }

    public event Action? ReloadRequested;

    public ICommand ShowPhoneCommand { get; }

    public ICommand ShowTabletCommand { get; }

    public RelayCommand ReloadCommand { get; }

    public RelayCommand OpenInBrowserCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public RelayCommand RegenerateCommand { get; }

    public string PanelUrl => !string.IsNullOrWhiteSpace(StudioApi.ActivePanelId)
        ? StudioApi.Url("/panel.html?id=" + Uri.EscapeDataString(StudioApi.ActivePanelId))
        : StudioApi.Started
            ? StudioApi.Url("/demo.html")
            : string.Empty;

    public string FilesPath => _bundle?.Directory ?? HmiGenerator.DefaultDirectory(_case.CaseId);

    public bool IsPhone
    {
        get => _isPhone;
        private set
        {
            if (SetProperty(ref _isPhone, value))
            {
                OnPropertyChanged(nameof(IsTablet));
                OnPropertyChanged(nameof(ViewportWidth));
                OnPropertyChanged(nameof(ViewportHeight));
                OnPropertyChanged(nameof(ViewportLabel));
                OnPropertyChanged(nameof(PhoneButtonBackground));
                OnPropertyChanged(nameof(TabletButtonBackground));
                OnPropertyChanged(nameof(PhoneButtonForeground));
                OnPropertyChanged(nameof(TabletButtonForeground));
            }
        }
    }

    public bool IsTablet => !IsPhone;

    /// <summary>Имя устройства для API: phone / tablet.</summary>
    public string DeviceName => IsPhone ? "phone" : "tablet";

    /// <summary>Выбор устройства по имени из API. Пустое имя — планшет.</summary>
    public bool SetDeviceByName(string? name)
    {
        switch ((name ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "" or "tablet" or "планшет":
                SetDevice(false);
                return true;
            case "phone" or "телефон":
                SetDevice(true);
                return true;
            default:
                return false;
        }
    }

    public double ViewportWidth => IsPhone ? 390 : 1024;

    public double ViewportHeight => IsPhone ? 844 : 768;

    public string ViewportLabel => $"{ViewportWidth:0} × {ViewportHeight:0}";

    public string MeasuredViewport
    {
        get => _measuredViewport;
        private set
        {
            if (SetProperty(ref _measuredViewport, value))
            {
                OnPropertyChanged(nameof(MeasuredViewportLabel));
            }
        }
    }

    public string MeasuredViewportLabel => $"CSS: {MeasuredViewport}";

    public string GeneratedText => _bundle is null
        ? "Файлы не сгенерированы"
        : $"{_bundle.Files.Count} файлов · {_bundle.GeneratedAt:HH:mm:ss} · из project.ir.json";

    public string SourceNote => "Демо-данные из IR · этот же HTML уходит на ESP32-S3";

    public string ErrorText => _webViewError.Length > 0 ? _webViewError : _startupError;

    public bool HasError => ErrorText.Length > 0;

    public IBrush PhoneButtonBackground => IsPhone ? AppTheme.AccentBrush : AppTheme.MutedBrush;
    public IBrush TabletButtonBackground => IsTablet ? AppTheme.AccentBrush : AppTheme.MutedBrush;
    public IBrush PhoneButtonForeground => Brushes.White;
    public IBrush TabletButtonForeground => Brushes.White;

    public void SetPhoneOrTablet(bool tablet) => SetDevice(!tablet);

    public void SetWebViewReady()
    {
        if (_webViewError.Length == 0)
        {
            return;
        }

        _webViewError = string.Empty;
        NotifyError();
    }

    public void SetWebViewError(string message)
    {
        _webViewError = message;
        NotifyError();
    }

    public void SetMeasuredViewport(string viewport) => MeasuredViewport = viewport;

    private void SetDevice(bool phone) => IsPhone = phone;

    private void StartDemo()
    {
        try
        {
            _bundle = HmiGenerator.Generate(_case);
            _simulator = new HmiSimulator(_bundle.Model);
            var simulator = _simulator;
            HmiPreviewBridge.RegisterCommand(_case.CaseId, command => simulator.Command(command));
            _startupError = string.Empty;
            StartStateBridge();
        }
        catch (Exception ex)
        {
            _startupError = ex.Message;
            Console.Error.WriteLine("HMI generation failed: " + ex);
            Program.LogCrash(ex);
        }

        NotifyServerState();
    }

    private void Regenerate()
    {
        try
        {
            _stateTimer?.Stop();
            _stateTimer = null;
            _lastTickAt = DateTime.MinValue;
            _bundle = null;
            _simulator = null;
            StartDemo();
            ReloadRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _startupError = ex.Message;
            NotifyError();
        }
    }

    private void OpenInBrowser()
    {
        if (PanelUrl.Length == 0)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(PanelUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetWebViewError("Не удалось открыть браузер: " + ex.Message);
        }
    }

    private void OpenFolder()
    {
        var path = FilesPath;
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // папка не критична
        }
    }

    private void NotifyServerState()
    {
        OnPropertyChanged(nameof(PanelUrl));
        OnPropertyChanged(nameof(FilesPath));
        OnPropertyChanged(nameof(GeneratedText));
        OpenInBrowserCommand.RaiseCanExecuteChanged();
        NotifyError();
    }

    private void NotifyError()
    {
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stateTimer?.Stop();
        _stateTimer = null;
    }

    /// <summary>Состояние демо-движка → /api/state для виджетной панели.</summary>
    private void StartStateBridge()
    {
        _stateTimer?.Stop();
        _lastTickAt = DateTime.UtcNow;
        _stateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _stateTimer.Tick += (_, _) => PublishState();
        _stateTimer.Start();
        PublishState();
    }

    private void PublishState()
    {
        if (_widgets is null || _simulator is null)
        {
            return;
        }

        try
        {
            // Демо-движок должен жить: без Tick температура и цикл стоят.
            var now = DateTime.UtcNow;
            if (_lastTickAt != DateTime.MinValue)
            {
                var elapsed = (now - _lastTickAt).TotalSeconds;
                if (elapsed > 0 && elapsed < 10)
                {
                    _simulator.Tick(elapsed * _simulator.TimeScale);
                }
            }
            _lastTickAt = now;

            if (JsonSerializer.SerializeToNode(_simulator.Snapshot()) is JsonObject root)
            {
                // Полный снимок нужен редактору: hmi_list/hmi_form читают presets,
                // log, settings, bench и operator.json.
                HmiPreviewBridge.Publish(_case.CaseId, _bundle?.OperatorJson ?? string.Empty, root);

                // Виджетам обычной панели достаточно values.
                var values = root["values"] as JsonObject ?? root;
                _widgets.PublishState(values);
            }
        }
        catch
        {
            // состояние не должно ронять HMI
        }
    }
}
