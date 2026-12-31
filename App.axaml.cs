/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.Views;
using SiaPLC.FbdMini.Controls;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio;

public partial class App : Application
{
    public static AppOptions Options { get; set; } = new();

    /// <summary>Локальные настройки: выбранные пути к стандартам и секретам (local.json).</summary>
    public static IStudioSettingsService Settings { get; set; } = new StudioSettingsService();

    /// <summary>Каталог паспортов из выбранной пользователем папки стандартов.</summary>
    public static IPassportCatalogService Passports { get; set; } = new PassportCatalogService();

    /// <summary>JSON-редакторы Аудита: локальный сервер и его шаблоны (активный проект подставляет Аудит).</summary>
    public static SandboxServer? EditorServer { get; set; }

    public static TemplateRepository? EditorTemplates { get; set; }

    /// <summary>Стандарт сети: флаг веб-авторизации и значения, вшиваемые в прошивку.</summary>
    public static INetworkStandardService NetworkStandard { get; set; } = new NetworkStandardService();

    /// <summary>
    /// Активный проект — единый источник правды для шапки, вкладок и сервисов.
    /// Меняется только в MainWindow.LoadProject (и при создании/дублировании проекта).
    /// </summary>
    public static string ActiveProjectId { get; set; } = string.Empty;

    /// <summary>Название активного проекта для индикатора в шапке.</summary>
    public static string ActiveProjectTitle { get; set; } = string.Empty;

    private static MainWindow? _window;
    private static TrayIcon? _tray;
    private static TrayIcons? _trayIcons;
    private static NativeMenuItem? _trayOpenItem;
    private static NativeMenuItem? _trayExitItem;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ChromeOptions.Use(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Штатная оболочка, настройки, язык и темы — из SiaGlobe.UI.Kit.
            // Прикладной WebView-холст получает цветовые пресеты из color-presets.
            UiSettingsStore.Load(AppContext.BaseDirectory);
            ThemeManager.Initialize(Path.Combine(AppContext.BaseDirectory, "web", "color-presets"));
            Loc.Init(AppContext.BaseDirectory);
            bool hadKitState = File.Exists(Path.Combine(AppContext.BaseDirectory, "ui-kit.json"));
            KitUi.Initialize(AppConfig.ProgramId, AppConfig.Version, AppInfo.Build);
            if (!hadKitState && KitUi.Runtime is { } kit)
            {
                // Первый пуск после перехода на Kit: выбор темы и языка из прежнего config.json
                // переносится в каноническое состояние ui-kit.json, дальше источник — только Kit.
                kit.SetTheme(AppConfig.ReadTheme(AppContext.BaseDirectory));
                kit.SetLanguage(Loc.Language);
            }

            _window = new MainWindow();

            var icon = LoadTrayIcon();
            if (icon is not null)
            {
                _window.Icon = icon;
            }

            _tray = BuildTray(_window, icon);

            UiSettingsStore.Changed += () => Dispatcher.UIThread.Post(ApplyTrayIcon);
            Loc.Changed += () => Dispatcher.UIThread.Post(RefreshTrayTexts);

            // Старт в трей — по галочке нового окна настроек. Явные ключи запуска
            // (проект, HMI, мастерская, чертёж) всё равно показывают окно.
            var requested = !string.IsNullOrWhiteSpace(App.Options.ProjectId)
                || !string.IsNullOrWhiteSpace(App.Options.AuditFolder)
                || App.Options.HmiPreview || App.Options.WidgetsPreview
                || App.Options.Workshop || App.Options.Drawing;
            if (!UiSettingsStore.Current.StartInTray || requested)
            {
                ShowMainWindow();
            }

            desktop.Exit += (_, _) =>
            {
                _tray?.Dispose();
                _tray = null;
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Показать окно из трея или по просьбе второй копии.</summary>
    public static void ShowMainWindow()
    {
        if (_window is null)
        {
            return;
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _window;
        }

        _window.ShowInTaskbar = true;
        if (!_window.IsVisible)
        {
            _window.Show();
        }

        _window.WindowState = WindowState.Maximized;
        _window.Activate();

        if (_window.TryGetPlatformHandle() is { } handle)
        {
            SetForegroundWindow(handle.Handle);
        }
    }

    /// <summary>Вторая копия передала папку проекта: показать окно и открыть Аудит.</summary>
    public static void OpenAuditFromSecondInstance(string folder)
    {
        ShowMainWindow();
        _window?.OpenAuditFolderFromSecondInstance(folder);
    }

    public static void ExitApp()
    {
        if (_window is not null)
        {
            _window.AllowClose();
        }

        _tray?.Dispose();
        _tray = null;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    private static TrayIcon? BuildTray(MainWindow window, WindowIcon? icon)
    {
        try
        {
            var menu = new NativeMenu();

            _trayOpenItem = new NativeMenuItem(Loc.T("Открыть SiaPLC-AiStudio"));
            _trayOpenItem.Click += (_, _) => ShowMainWindow();
            menu.Items.Add(_trayOpenItem);

            menu.Items.Add(new NativeMenuItemSeparator());

            _trayExitItem = new NativeMenuItem(Loc.T("Выход"));
            _trayExitItem.Click += (_, _) => ExitApp();
            menu.Items.Add(_trayExitItem);

            var tray = new TrayIcon
            {
                Icon = icon ?? window.Icon,
                ToolTipText = Loc.T("SiaPLC-AiStudio — ИИ-помощник для сборки требований проекта"),
                Menu = menu,
                IsVisible = true
            };

            tray.Clicked += (_, _) => ShowMainWindow();

            if (Application.Current is { } app)
            {
                _trayIcons ??= new TrayIcons();
                TrayIcon.SetIcons(app, _trayIcons);
                _trayIcons.Add(tray);
            }

            Program.Log("трей: значок поставлен");
            return tray;
        }
        catch (Exception ex)
        {
            Program.Log("трей: " + ex.Message);
            return null;
        }
    }

    private static void ApplyTrayIcon()
    {
        var fresh = LoadTrayIcon();
        if (fresh is null)
        {
            return;
        }

        if (_window is not null)
        {
            _window.Icon = fresh;
        }

        if (_tray is not null)
        {
            _tray.Icon = fresh;
            // Windows кэширует значок по GUID: снимаем и ставим заново.
            _tray.IsVisible = false;
            _tray.IsVisible = true;
        }
    }

    private static void RefreshTrayTexts()
    {
        if (_trayOpenItem is not null) _trayOpenItem.Header = Loc.T("Открыть SiaPLC-AiStudio");
        if (_trayExitItem is not null) _trayExitItem.Header = Loc.T("Выход");
        if (_tray is not null) _tray.ToolTipText = Loc.T("SiaPLC-AiStudio — ИИ-помощник для сборки требований проекта");
    }

    /// <summary>Значок трея из локальной папки данных, иначе — собственный синий значок с «AI».</summary>
    private static WindowIcon? LoadTrayIcon()
    {
        try
        {
            foreach (var path in new[]
                     {
                         Path.Combine(AppContext.BaseDirectory, "SiaPLC-AiStudioTray.ico"),
                         Path.Combine(AppPaths.LocalDataRoot(), "SiaPLC-AiStudioTray.ico")
                     })
            {
                if (File.Exists(path))
                {
                    using var stream = File.OpenRead(path);
                    return new WindowIcon(stream);
                }
            }
        }
        catch (Exception ex)
        {
            Program.Log("значок трея: " + ex.Message);
        }

        return BuildIcon();
    }

    /// <summary>Простой значок для окна и трея: синий квадрат с «AI».</summary>
    private static WindowIcon? BuildIcon()
    {
        try
        {
            var bitmap = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(96, 96));

            using (var context = bitmap.CreateDrawingContext())
            {
                context.DrawRectangle(
                    new SolidColorBrush(Color.Parse("#1A56DB")),
                    null,
                    new Rect(0, 0, 32, 32),
                    8,
                    8);

                var text = new FormattedText(
                    "AI",
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold),
                    14,
                    Brushes.White);

                context.DrawText(text, new Point((32 - text.Width) / 2, (32 - text.Height) / 2));
            }

            return new WindowIcon(bitmap);
        }
        catch (Exception ex)
        {
            Program.Log("значок: " + ex.Message);
            return null;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
