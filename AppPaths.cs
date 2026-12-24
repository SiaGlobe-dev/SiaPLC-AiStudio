/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;

namespace SiaPLC.AiStudio;

/// <summary>
/// Единые пути данных программы. Если %LOCALAPPDATA% недоступна
/// (например, процесс запущен службой), берём папку data рядом с exe,
/// но никогда не создаём относительный путь от текущего каталога.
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
                return Path.Combine(local, "SiaPLC-AiStudio");
            }
        }
        catch
        {
            // ниже — запасной путь рядом с программой
        }

        return Path.Combine(AppContext.BaseDirectory, "data");
    }
}
