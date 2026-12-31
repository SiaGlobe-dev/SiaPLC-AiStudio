/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;

namespace SiaPLC.AiStudio;

internal enum UpdaterLaunchResult
{
    Started,
    MissingInstaller,
    Failed
}

/// <summary>Обновление через SiaSetup-SiaPLC.exe из родительской папки комплекта.</summary>
internal static class Updater
{
    /// <summary>Автозапуск убран: SiaSetup открывается только по кнопке человека.</summary>
    public static void CheckAtStartup() { }

    /// <summary>
    /// Открыть именной установщик из родительской папки комплекта. Отсутствие exe и
    /// ошибка запуска различаются, чтобы главное окно показало понятное сообщение.
    /// </summary>
    public static UpdaterLaunchResult Start(bool silent, out string? error)
    {
        _ = silent;
        error = null;
        try
        {
            var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var installDir = Directory.GetParent(appDir)?.FullName ?? appDir;
            var setup = Path.Combine(installDir, "SiaSetup-SiaPLC.exe");
            if (!File.Exists(setup))
            {
                Program.Log("обновление: в папке комплекта нет SiaSetup-SiaPLC.exe");
                return UpdaterLaunchResult.MissingInstaller;
            }
            Process.Start(new ProcessStartInfo(setup)
            {
                WorkingDirectory = installDir,
                UseShellExecute = true
            });
            Program.Log("обновление: открыт SiaSetup из папки комплекта");
            return UpdaterLaunchResult.Started;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Program.Log("обновление: не удалось открыть SiaSetup: " + ex.Message);
            return UpdaterLaunchResult.Failed;
        }
    }
}
