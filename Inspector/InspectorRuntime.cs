/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;

namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Мастерская виджетов внутри студии: одно ядро инспектора, один локальный сервер,
/// скрытая панель замеров. Поднимается при первом открытии раздела.
/// </summary>
public static class InspectorRuntime
{
    private static InspectorCore? _core;
    private static InspectorMeasureHost? _host;

    public static bool Started => _core?.Server.Started == true;

    public static string Error { get; private set; } = string.Empty;

    /// <summary>Адрес страницы мастерской для WebView2 раздела.</summary>
    public static string Url => _core is null ? string.Empty : _core.Server.BaseUrl + "/";

    public static InspectorCore? Core => _core;

    /// <summary>Запустить инспектор (повторный вызов безопасен).</summary>
    public static string EnsureStarted(string? root = null)
    {
        if (_core?.Server.Started == true)
        {
            return Url;
        }

        try
        {
            var options = new InspectorOptions
            {
                Root = string.IsNullOrWhiteSpace(root) ? InspectorCore.DefaultRoot : root,
                Port = 0,
                NoAutoScan = true
            };

            var core = new InspectorCore(options);
            var host = new InspectorMeasureHost { Core = core };

            // Панель замеров должна быть подключена до Start(): сканер берёт её адрес.
            core.MeasureHost = host;

            // Start загружает каталог, поднимает сервер и включает наблюдение за папкой.
            core.Start();

            // Хосту нужен живой WebView: показываем окно и сразу уводим за экран.
            host.Show();
            host.Opacity = 0;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (host.TryGetPlatformHandle() is { } handle)
                {
                    SetWindowPos(handle.Handle, IntPtr.Zero, -32000, -32000, 0, 0, 0x0001 | 0x0010);
                }
            }, Avalonia.Threading.DispatcherPriority.Loaded);

            _core = core;
            _host = host;
            Error = string.Empty;

            Program.Log("мастерская виджетов: " + core.Server.BaseUrl + ", корень " + core.EffectiveRoot);
            return Url;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            Program.Log("мастерская виджетов: не запустилась — " + ex);
            return string.Empty;
        }
    }

    /// Стандартный набор виджетов редактора интерфейса (19 виджетов HMI).
    public static string StandardWorkshopRoot()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Standards", "Widgets");
        return Directory.Exists(root) ? root : InspectorCore.DefaultRoot;
    }
    /// <summary>Корень виджетов проекта: <папка проекта>\widgets, иначе папка программы.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    /// <summary>Корень виджетов проекта: <папка проекта>\widgets, иначе папка программы.</summary>
    public static string RootForProject(string? projectDirectory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(projectDirectory))
            {
                var widgets = Path.Combine(projectDirectory!, "widgets");
                if (Directory.Exists(widgets))
                {
                    return widgets;
                }


            }
        }
        catch
        {
            // ниже — общая папка
        }

        return InspectorCore.DefaultRoot;
    }
}
