/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio;

/// <summary>Паспорт программы: имя, режим, версия и адрес магазина.</summary>
public static class AppInfo
{
    public const string Name = "SiaPLC-AiStudio";

    /// <summary>Назначение программы — одно и то же в паспорте сборки и блоке «О программе».</summary>
    public const string Description =
        "SiaPLC-AiStudio — ИИ-помощник для сборки требований проекта: настройки, программы, пины, детали и желаемый интерфейс";

    public static string Build =>
#if DEBUG
        "debug";
#else
        "release";
#endif

    public static string Version
    {
        get
        {
            try
            {
                var exe = Path.Combine(AppContext.BaseDirectory, "SiaPLC-AiStudio.exe");
                if (File.Exists(exe))
                {
                    var text = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "0.0.0";
                    var plus = text.IndexOf('+');
                    return plus > 0 ? text[..plus] : text;
                }
            }
            catch
            {
                // ниже — запасное значение
            }

            return "0.0.0";
        }
    }

    public static string Store
    {
        get
        {
            try
            {
                var file = Path.Combine(AppContext.BaseDirectory, "config.json");
                if (File.Exists(file))
                {
                    var store = JsonNode.Parse(File.ReadAllText(file))?["store"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(store))
                    {
                        return store.TrimEnd('/');
                    }
                }
            }
            catch
            {
                // ниже — запасной адрес
            }

            return Build == "debug" ? "http://192.168.100.128" : "https://siaplc.ru";
        }
    }
}
