/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Widgets;

/// <summary>Собирает каталог, хранилища и HTTP-сервис виджетов в один объект.</summary>
public sealed class WidgetBoxHost : IDisposable
{
    public WidgetBoxHost(WidgetPaths paths, WidgetConfig config)
    {
        Paths = paths;
        Config = config;
        Paths.Ensure();
        Library = new WidgetLibrary(Paths.WidgetsDir);
        Panels = new PanelStore(Paths.PanelsDir);
        State = new RuntimeState();
        Events = new EventLog();
        Licenses = new LicenseStore(Paths.LicensesFile);
        Server = new WidgetBoxServer(this);
    }

    public static WidgetBoxHost CreateDefault()
    {
        var paths = WidgetPaths.Default;
        return new WidgetBoxHost(paths, WidgetConfig.Load(paths));
    }

    public WidgetPaths Paths { get; }

    public WidgetConfig Config { get; }

    public WidgetLibrary Library { get; }

    public PanelStore Panels { get; }

    public RuntimeState State { get; }

    public EventLog Events { get; }

    public LicenseStore Licenses { get; }

    public WidgetBoxServer Server { get; }

    public void Dispose() => Server.Dispose();
}
