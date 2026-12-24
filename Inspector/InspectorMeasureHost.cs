/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SiaPLC.AiStudio.Views;

namespace SiaPLC.AiStudio.Inspector;

/// Скрытое окно с панелью замеров: инспектор навигирует её на харнесс и снимает
/// метрики/скриншоты, как это делало отдельное окно SiaWidgetInspector.
public sealed class InspectorMeasureHost : Window, IHarnessHost
{
    private readonly WebView2Panel _panel = new();

    public InspectorMeasureHost()
    {
        Width = 1100;
        Height = 800;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(-4000, -4000);
        ShowInTaskbar = false;
        WindowDecorations = Avalonia.Controls.WindowDecorations.None;
        CanResize = false;
        Opacity = 0;
        IsHitTestVisible = false;

        _panel.UserDataName = "measure";
        _panel.BootstrapScript = JsErrorProbe.Script;
        _panel.Ready += (_, _) => Core?.NotifyMeasureHostReady();
        _panel.Failed += (_, message) => Program.Log("панель замеров: " + message);

        Content = _panel;
    }

    /// Ядро инспектора: хост сообщает ему о готовности панели.
    public InspectorCore? Core { get; set; }

    public WebView2Panel Panel => _panel;

    public bool IsReady => _panel.IsReady;

    public Task NavigateToAsync(string url)
    {
        Dispatcher.UIThread.Post(() => _panel.Source = url);
        return Task.CompletedTask;
    }

    public Task<byte[]> CapturePreviewPngAsync() => _panel.CapturePreviewPngAsync();
}