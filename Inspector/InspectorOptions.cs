/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Параметры запуска SiaWidgetInspector.
///   --root &lt;папка&gt;     папка коллекции виджетов или панели (иначе — из settings.json)
///   --port &lt;номер&gt;     порт локального API (иначе — из config.json)
///   --check              один прогон без окна: просканировать и выйти
///   --json               результат прогона в JSON (для ИИ и CI)
///   --report &lt;файл&gt;    путь отчёта JSON для --check
///   --serve              только API, окно-хост скрыто
///   --no-ui              не показывать окно вовсе (как --serve)
/// </summary>
public sealed class InspectorOptions
{
    public string Root { get; init; } = string.Empty;

    public int Port { get; init; }

    public bool Check { get; init; }

    public bool Json { get; init; }

    public string Report { get; init; } = string.Empty;

    public bool Serve { get; init; }

    public bool NoUi { get; init; }

    /// <summary>Не запускать автоскан при старте: в студии анализ запускает человек.</summary>
    public bool NoAutoScan { get; init; }

    public static InspectorOptions Parse(string[] args)
    {
        var root = string.Empty;
        var port = 0;
        var check = false;
        var json = false;
        var report = string.Empty;
        var serve = false;
        var noUi = false;

        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg.Equals("--check", StringComparison.OrdinalIgnoreCase))
            {
                check = true;
            }
            else if (arg.Equals("--json", StringComparison.OrdinalIgnoreCase))
            {
                json = true;
            }
            else if (arg.Equals("--serve", StringComparison.OrdinalIgnoreCase))
            {
                serve = true;
            }
            else if (arg.Equals("--no-ui", StringComparison.OrdinalIgnoreCase))
            {
                noUi = true;
            }
            else if (arg.Equals("--root", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                root = args[++index];
            }
            else if (arg.StartsWith("--root=", StringComparison.OrdinalIgnoreCase))
            {
                root = arg["--root=".Length..];
            }
            else if (arg.Equals("--port", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                _ = int.TryParse(args[++index], out port);
            }
            else if (arg.Equals("--report", StringComparison.OrdinalIgnoreCase) && index + 1 < args.Length)
            {
                report = args[++index];
            }
            else if (arg.StartsWith("--report=", StringComparison.OrdinalIgnoreCase))
            {
                report = arg["--report=".Length..];
            }
        }

        return new InspectorOptions
        {
            Root = root,
            Port = port,
            Check = check,
            Json = json,
            Report = report,
            Serve = serve,
            NoUi = noUi
        };
    }
}
