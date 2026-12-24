/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SiaPLC.AiStudio;

/// <summary>Проверка обновления через SiaUpdater.exe рядом с программой.</summary>
internal static class Updater
{
    public static void CheckAtStartup()
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(6));
            Start(silent: true);
        });
    }

    public static void Start(bool silent)
    {
        try
        {
            var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            var updater = Path.Combine(dir, "SiaUpdater.exe");
            if (!File.Exists(updater))
            {
                Program.Log("обновление: рядом нет SiaUpdater.exe");
                return;
            }

            var exe = Path.GetFileName(Environment.ProcessPath ?? "SiaPLC-AiStudio.exe");
            var args = "--check --id " + AppInfo.Name +
                       " --dir \"" + dir + "\"" +
                       " --exe \"" + exe + "\"" +
                       " --pid " + Environment.ProcessId +
                       " --version " + AppInfo.Version +
                       " --mode " + AppInfo.Build +
                       " --name \"" + AppInfo.Name + "\"" +
                       " --kill \"" + exe + "\" --log";

            if (!string.IsNullOrWhiteSpace(AppInfo.Store))
            {
                args += " --store \"" + AppInfo.Store + "\"";
            }

            args += silent ? " --auto" : " --show";
            Program.Log("обновление: SiaUpdater " + args);

            Process.Start(new ProcessStartInfo(updater, args)
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch (Exception ex)
        {
            Program.Log("обновление: " + ex.Message);
        }
    }
}
