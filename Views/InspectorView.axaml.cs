/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SiaPLC.AiStudio.Inspector;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio.Views;

/// Мастерская виджетов — как в SiaWidgetInspector: галерея стандартных виджетов,
/// клик по карточке открывает вкладку «Анализ виджета». Сканер сам не запускается.
public partial class InspectorView : UserControl
{
    private InspectorCore? _core;
    private string _pickedWidget = string.Empty;
    private Button? _sizeNormal;
    private Button? _sizeDouble;

    public InspectorView()
    {
        InitializeComponent();
        Program.Log("мастерская: разметка раздела загружена");
        BuildHeaderActions();
    }

    /// Кнопки: размер карточки 172×86 / 2X, обновить, галерея, анализатор.
    private void BuildHeaderActions()
    {
        _sizeNormal = new Button { Content = "172×86", Classes = { "ghost" } };
        _sizeNormal.Click += (_, _) => SetCardSize(43);
        HeaderActions.Children.Add(_sizeNormal);

        _sizeDouble = new Button { Content = "2X", Classes = { "ghost" } };
        _sizeDouble.Click += (_, _) => SetCardSize(86);
        HeaderActions.Children.Add(_sizeDouble);

        HeaderActions.Children.Add(IconAction(
            "M20 11a8 8 0 0 0-14.9-3M4 4v4h4 M4 13a8 8 0 0 0 14.9 3M20 20v-4h-4",
            "Обновить галерею", false, ReloadGallery));
        HeaderActions.Children.Add(IconAction(
            "M3 5h18v14H3z M3 15l5-5 4 4 3-3 5 5",
            "Галерея", true, () => Tabs.SelectedIndex = 0));
        HeaderActions.Children.Add(IconAction(
            "M10 17a7 7 0 1 0 0-14 7 7 0 0 0 0 14z M21 21l-5-5",
            "Анализатор", false, () => Tabs.SelectedIndex = 1));
    }

    /// <summary>Кнопка-иконка 40×40 по новому стандарту (вектор 24×24, тема активна).</summary>
    private static Button IconAction(string pathData, string tip, bool primary, Action click)
    {
        var theme = ThemeManager.Current;
        var icon = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(pathData),
            Stroke = ThemeManager.Br(primary ? "ThPrimaryFgBrush" : "ThTextBrush"),
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
            Stretch = Stretch.Uniform,
            Width = 20,
            Height = 20,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        var button = new Button
        {
            Width = 40,
            Height = 40,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(theme.ButtonRadius),
            Content = icon,
            Background = ThemeManager.Br(primary ? "ThPrimaryBgBrush" : "ThPanelAltBrush"),
            BorderBrush = ThemeManager.Br(primary ? "ThPrimaryBorderBrush" : "ThLineBrush"),
            BorderThickness = new Thickness(1.5),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        UiLocalizer.SetTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    /// Открыть мастерскую: стандартная папка виджетов и галерея в режиме 172×86.
    public void Attach(string? projectDirectory)
    {
        try
        {
            var root = InspectorRuntime.StandardWorkshopRoot();
            var url = InspectorRuntime.EnsureStarted(root);
            _core = InspectorRuntime.Core;

            // По умолчанию — 172×86 · tablet, каждый запуск.
            if (_core is not null && _core.Settings.Cell != 43)
            {
                _core.Settings.Cell = 43;
                _core.ReloadCatalog();
            }

            if (_core is not null)
            {
                _core.WidgetPicked += OnWidgetPicked;
            }

            // Клик внутри iframe не всегда доходит до сервера — ловим сообщение страницы.
            GalleryHost.WidgetPicked += (_, widgetId) => OnWidgetPicked(widgetId);

            RootText.Text = url.Length == 0
                ? "Мастерская не запустилась: " + InspectorRuntime.Error
                : root;

            Program.Log("мастерская: корень «" + root + "», сервер «" + url + "», клетка " + (_core?.Settings.Cell ?? 0));
            BuildGallery();
            SyncSizeButtons();
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА Attach — " + ex);
            Program.LogCrash(ex);
        }
    }

    /// Галерея: спецификация ячеек из каталога, без запуска сканера.
    private void BuildGallery()
    {
        try
        {
            if (_core is null)
            {
                return;
            }

            var url = InspectorRuntime.Url;
            if (url.Length == 0)
            {
                return;
            }

            var cells = _core.Scanner.BuildSpecCells().Where(cell => cell.Overview).ToList();
            _core.Server.SetSpec("gallery", cells);

            Program.Log("мастерская: галерея — ячеек " + cells.Count + ", виджетов " + _core.Catalog.Count);
            GalleryHost.Source = url + "__harness/index.html?v=" + DateTime.Now.Ticks;
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА галереи — " + ex);
            Program.LogCrash(ex);
        }
    }

    private void ReloadGallery()
    {
        Program.Log("мастерская: обновление галереи");
        _core?.ReloadCatalog();
        BuildGallery();
    }

    /// Клетка галереи: 43 → карточка 172×86, 86 → двойная.
    private void SetCardSize(int cell)
    {
        try
        {
            if (_core is null)
            {
                return;
            }

            _core.Settings.Cell = cell;
            _core.ReloadCatalog();
            Program.Log("мастерская: размер карточки " + cell + " → " + (cell == 86 ? "2X" : "172×86"));
            BuildGallery();
            SyncSizeButtons();
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА размера — " + ex);
        }
    }

    private void SyncSizeButtons()
    {
        if (_core is null)
        {
            return;
        }

        var doubleSize = _core.Settings.Cell >= 86;
        if (_sizeNormal is not null)
        {
            _sizeNormal.IsEnabled = doubleSize;
        }

        if (_sizeDouble is not null)
        {
            _sizeDouble.IsEnabled = !doubleSize;
        }
    }

    private void OnWidgetPicked(string widgetId)
    {
        Program.Log("мастерская: выбор из галереи «" + widgetId + "»");
        // Выбор приходит из HTTP-потока сервера — трогать окно можно только из UI-потока.
        if (!Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => OnWidgetPicked(widgetId));
            return;
        }

        try
        {
            if (_core is null)
            {
                return;
            }

            var widget = _core.Catalog.Find(widgetId);
            if (widget is null)
            {
                Program.Log("мастерская: клик по неизвестному виджету «" + widgetId + "»");
                return;
            }

            _pickedWidget = widgetId;
            WidgetTitle.Text = widget.Meta.Name.Length > 0 ? widget.Meta.Name : widget.Folder;
            AnalyzeTitle.Text = "Замечаний нет — нажмите «Проверить»";

            // Мастерская ничего не переписывает: спецификация у стенда одна, она
            // построена при открытии раздела. Здесь только показываем сам виджет.
            AnalyzerPreview.Source = InspectorRuntime.Url
                                     + "files/" + string.Join("/", widget.Path
                                         .Split('/', StringSplitOptions.RemoveEmptyEntries)
                                         .Select(Uri.EscapeDataString)) + "/widget.html";

            Tabs.SelectedIndex = 1;
            Program.Log("мастерская: выбран «" + widgetId + "» → анализ");
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА выбора виджета — " + ex);
        }
    }

    private void OnAnalyze(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_core is null || _pickedWidget.Length == 0)
            {
                AnalyzeTitle.Text = "Сначала выберите виджет в галерее";
                return;
            }

            Program.Log("мастерская: проверка «" + _pickedWidget + "»");
            AnalyzeTitle.Text = "Идёт проверка…";
            Issues.ItemsSource = null;
            _core.AnalyzeWidget(_pickedWidget);
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА проверки — " + ex);
        }
    }

    private async void OnPickFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "Папка виджетов", AllowMultiple = false });

            if (folders.FirstOrDefault()?.Path.LocalPath is not { Length: > 0 } path)
            {
                return;
            }

            Program.Log("мастерская: выбрана папка «" + path + "»");
            _core?.SetRoot(path);
            RootText.Text = path;
            BuildGallery();
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: ОШИБКА выбора папки — " + ex);
            Program.LogCrash(ex);
        }
    }

    private void OnReloadGallery(object? sender, RoutedEventArgs e) => ReloadGallery();

    private void OnOpenBrowser(object? sender, RoutedEventArgs e)
    {
        if (_core?.Catalog.Find(_pickedWidget) is not { } widget)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                InspectorRuntime.Url + "files/" + string.Join("/", widget.Path
                    .Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Select(Uri.EscapeDataString)) + "/widget.html")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Program.Log("мастерская: браузер — " + ex.Message);
        }
    }
}
