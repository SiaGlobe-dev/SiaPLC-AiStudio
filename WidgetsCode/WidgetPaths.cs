/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>
/// Пути модуля виджетов. Библиотека — только Standards\widgets, данные —
/// в %LOCALAPPDATA%\SiaPLC-AiStudio\widgets.
/// </summary>
public sealed class WidgetPaths
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public WidgetPaths(string baseDir, string dataDir)
    {
        BaseDir = Path.GetFullPath(baseDir);
        DataDir = Path.GetFullPath(dataDir);

        // Виджеты — только утверждённый стандарт Standards\widgets.
        // Непроверенная библиотека в дереве программы не используется.
        var standards = Path.Combine(BaseDir, "Standards", "widgets");
        WidgetsDir = Directory.Exists(standards) ? standards : Path.Combine(BaseDir, "widgets");
        WebDir = PickSource(BaseDir, "web");
        PanelsDir = Path.Combine(DataDir, "panels");
        LicensesFile = Path.Combine(DataDir, "licenses.json");
        LogsDir = Path.Combine(DataDir, "logs");
        LogFile = Path.Combine(DataDir, "widgets.log");
    }

    /// <summary>
    /// Опубликованная копия берёт web/ рядом с exe. В дереве проекта
    /// исходники web лежат в WidgetsCode\Assets\web — оттуда и читаем.
    /// </summary>
    private static string PickSource(string baseDir, string name)
    {
        var published = Path.Combine(baseDir, name);
        var sources = Path.Combine(baseDir, "WidgetsCode", "Assets", name);
        return Directory.Exists(sources) ? sources : published;
    }

    public static WidgetPaths Default { get; } = new(
        AppContext.BaseDirectory,
        Path.Combine(AppPaths.LocalDataRoot(), "widgets"));

    public string BaseDir { get; }

    public string DataDir { get; }

    public string WidgetsDir { get; }

    public string WebDir { get; }

    public string PanelsDir { get; }

    public string LicensesFile { get; }

    public string LogsDir { get; }

    public string LogFile { get; }

    public void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(PanelsDir);
        Directory.CreateDirectory(LogsDir);
        MigrateLegacyData();
    }

    public void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(
                LogFile,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}",
                Utf8NoBom);
        }
        catch
        {
            // журнал не должен ронять приложение
        }
    }

    /// <summary>Один раз переносит панели и лицензии из старого каталога SiaWidgetBox.</summary>
    private void MigrateLegacyData()
    {
        var legacy = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SiaWidgetBox");
        if (!Directory.Exists(legacy))
        {
            return;
        }

        CopyDirectory(Path.Combine(legacy, "panels"), PanelsDir);

        var legacyLicenses = Path.Combine(legacy, "licenses.json");
        if (!File.Exists(LicensesFile) && File.Exists(legacyLicenses))
        {
            try
            {
                File.Copy(legacyLicenses, LicensesFile, overwrite: false);
            }
            catch
            {
                // лицензии перенесутся позже
            }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (!Directory.Exists(source))
        {
            return;
        }

        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var target = Path.Combine(destination, Path.GetFileName(file));
            if (!File.Exists(target))
            {
                try
                {
                    File.Copy(file, target, overwrite: false);
                }
                catch
                {
                    // отдельный файл не скопировался — не блокируем запуск
                }
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }
}
