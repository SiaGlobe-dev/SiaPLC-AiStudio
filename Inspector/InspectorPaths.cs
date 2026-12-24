/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;

namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Единые пути данных программы. Если %LOCALAPPDATA% недоступна,
/// берём папку data рядом с exe.
/// </summary>
public static class AppPaths
{
    public static string LocalDataRoot()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                return Path.Combine(local, "SiaWidgetInspector");
            }
        }
        catch
        {
            // ниже — запасной путь рядом с программой
        }

        return Path.Combine(AppContext.BaseDirectory, "data");
    }

    public static string ScansRoot() => Path.Combine(LocalDataRoot(), "scans");

    /// <summary>
    /// Постоянный отчёт рядом с папкой виджетов: &lt;папка программы&gt;\widgets-report.json.
    /// Имя без даты и времени — программа читает его при следующем запуске и видит,
    /// что уже зафиксировано у виджетов. Если папка программы не пишется — профиль.
    /// </summary>
    public static string ReportFile() => Path.Combine(AppContext.BaseDirectory, "widgets-report.json");

    /// <summary>Запасной путь отчёта, когда папка программы только для чтения.</summary>
    public static string ReportFileFallback() => Path.Combine(LocalDataRoot(), "widgets-report.json");

    /// <summary>Журнал программы: logs\app.log рядом с exe.</summary>
    public static string LogFile() => Path.Combine(AppContext.BaseDirectory, "logs", "app.log");
}
