/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using SiaGlobe.UI.Kit.Updates;

namespace SiaPLC.AiStudio;

/// <summary>Обновление через универсальный SiaSetup.exe из родительской папки комплекта.</summary>
internal static class Updater
{
    /// <summary>Автозапуск убран: SiaSetup открывается только по кнопке человека.</summary>
    public static void CheckAtStartup() { }

    /// <summary>Открыть универсальный установщик; результат хранит ожидаемый путь и причину отказа.</summary>
    public static SiaSetupLaunchResult Start(bool silent)
    {
        _ = silent;
        return SiaSetupLauncher.TryLaunch(AppContext.BaseDirectory, "SiaSetup.exe",
            message => Program.Log("обновление: " + message));
    }
}
