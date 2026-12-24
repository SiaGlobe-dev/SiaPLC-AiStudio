/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text;
using Avalonia;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var options = AppOptions.Parse(args);
        if (!SingleInstance.TryAcquire())
        {
            SingleInstance.RequestShow(options.AuditFolder);
            return;
        }

        try
        {
            App.Options = options;

            var settings = new StudioSettingsService();
            settings.Load();
            App.Settings = settings;
            LogSettings(settings);

            // Редакторы рецептов и настроек: локальный SandboxServer + статика из web\json-editors.
            // Активный проект выбирает TemplateRepository, когда Аудит открывает папку.
            App.EditorTemplates = new TemplateRepository(
                Path.Combine(AppContext.BaseDirectory, "editor-templates"), string.Empty);
            App.EditorServer = new SandboxServer(
                EditorSandboxSettings.ReadPort(AppContext.BaseDirectory), App.EditorTemplates);
            App.EditorServer.Start();
            Log(App.EditorServer.Started
                ? "JSON-редактор: " + App.EditorServer.BaseUrl + " · шаблоны " + App.EditorTemplates.TemplatesDir
                : "JSON-редактор не запущен: " + App.EditorServer.Error);

            // SiaPLC-AiStudio — только Аудит. Собственной папки проектов у студии нет:
            // проекты создаёт и хранит SiaPLC-FBD-Mini в <FBD>\Projects\<пользователь>\<проект>.
            // Сюда приходит уже готовая папка FBD-проекта (--audit или кнопка «Открыть папку…»).
            App.Passports = new PassportCatalogService(settings);

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                LogCrash(e.ExceptionObject as Exception);

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                LogCrash(e.Exception);
                e.SetObserved();
            };

            Updater.CheckAtStartup();
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            App.EditorServer?.Dispose();
            App.EditorServer = null;
            SingleInstance.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    /// <summary>Пишет в журнал, какие пути к стандартам выбраны (или что их ещё нет).</summary>
    private static void LogSettings(IStudioSettingsService settings)
    {
        if (settings.LastError.Length > 0)
        {
            Log("настройки путей: " + settings.LastError);
        }

        Log(settings.Paths.IsEmpty
            ? "пути стандартов не заданы — студия пустая (файл " + settings.SettingsFile + ")"
            : "пути стандартов: " + settings.Paths);
    }

    /// <summary>Пишет необработанное исключение в logs\, чтобы падение можно было разобрать.</summary>
    public static void LogCrash(Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "logs");
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(
                    Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd}.log"),
                    Format(exception),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                folder = Path.Combine(AppPaths.LocalDataRoot(), "logs");
                Directory.CreateDirectory(folder);
                File.AppendAllText(
                    Path.Combine(folder, $"crash-{DateTime.Now:yyyyMMdd}.log"),
                    Format(exception),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch
        {
            // логирование не должно само ронять приложение
        }
    }

    /// <summary>Журнал программы: SiaPLC-AiStudio.log рядом с exe (иначе — в профиле).</summary>
    public static void Log(string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";

        foreach (var file in LogFiles())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.AppendAllText(file, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return;
            }
            catch
            {
                // пробуем следующее место
            }
        }
    }

    private static IEnumerable<string> LogFiles()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "SiaPLC-AiStudio.log");
        yield return Path.Combine(AppPaths.LocalDataRoot(), "SiaPLC-AiStudio.log");
        yield return Path.Combine(AppPaths.LocalDataRoot(), "logs", "app.log");
    }

    private static string Format(Exception exception) =>
        $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ====={Environment.NewLine}" +
        $"{exception}{Environment.NewLine}{Environment.NewLine}";
}
