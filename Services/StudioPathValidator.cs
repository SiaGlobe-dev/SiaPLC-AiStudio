/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.IO;
using System.Linq;

namespace SiaPLC.AiStudio.Services;

/// <summary>Результат проверки одного пути: годится / пусто / чем именно плох.</summary>
public sealed record PathCheck(bool Ok, bool IsEmpty, string Text);

/// <summary>
/// Проверка выбранных путей до сохранения: папка существует и в ней есть
/// ожидаемое (паспорта: hardware+logic; виджеты: папки с widget.json; секреты: место).
/// </summary>
public static class StudioPathValidator
{
    public static PathCheck CheckPassports(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new PathCheck(true, true, "паспорта: не выбрано");
        }

        if (!Directory.Exists(path))
        {
            return new PathCheck(false, false, "паспорта: папка не найдена — " + path);
        }

        var hardware = CountJson(path, "hardware");
        var logic = CountJson(path, "logic");
        if (hardware < 0 || logic < 0)
        {
            return new PathCheck(false, false, "паспорта: нужны подпапки hardware и logic");
        }

        if (hardware + logic == 0)
        {
            return new PathCheck(false, false, "паспорта: в hardware и logic нет JSON-файлов");
        }

        return new PathCheck(true, false, "паспорта: " + hardware + " hardware + " + logic + " logic");
    }

    public static PathCheck CheckWidgets(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new PathCheck(true, true, "виджеты: не выбрано");
        }

        if (!Directory.Exists(path))
        {
            return new PathCheck(false, false, "виджеты: папка не найдена — " + path);
        }

        int widgets;
        try
        {
            widgets = Directory.EnumerateDirectories(path)
                .Count(dir => File.Exists(Path.Combine(dir, "widget.json")));
        }
        catch
        {
            return new PathCheck(false, false, "виджеты: папка не читается — " + path);
        }

        if (widgets == 0)
        {
            return new PathCheck(false, false, "виджеты: нет ни одной папки с widget.json");
        }

        var standard = File.Exists(Path.Combine(path, "STANDARD.json")) ? "STANDARD.json есть" : "STANDARD.json нет";
        return new PathCheck(true, false, "виджеты: " + widgets + " шт., " + standard);
    }

    public static PathCheck CheckSecrets(string? path)    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new PathCheck(true, true, "секреты: не выбрано");
        }

        var value = path.Trim();
        if (File.Exists(value))
        {
            return new PathCheck(true, false, "секреты: файл " + value);
        }

        if (Directory.Exists(value))
        {
            return new PathCheck(true, false, "секреты: папка " + value);
        }

        var parent = Path.GetDirectoryName(value);
        if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
        {
            return new PathCheck(true, false, "секреты: файл будет создан — " + value);
        }

        return new PathCheck(false, false, "секреты: место не найдено — " + value);
    }

    /// <summary>Папка проектов семейства: внутри — папки проектов, у каждого свой Passports.</summary>
    public static PathCheck CheckProjects(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new PathCheck(true, true, "проекты: не выбрано");
        }

        if (!Directory.Exists(path))
        {
            return new PathCheck(false, false, "проекты: папка не найдена — " + path);
        }

        int projects;
        try
        {
            projects = Directory.EnumerateDirectories(path).Count();
        }
        catch
        {
            return new PathCheck(false, false, "проекты: папка не читается — " + path);
        }

        if (projects == 0)
        {
            return new PathCheck(false, false, "проекты: в папке нет ни одного проекта");
        }

        return new PathCheck(true, false, "проекты: " + projects + " шт.");
    }

    private static int CountJson(string root, string subfolder)
    {
        var folder = Path.Combine(root, subfolder);
        if (!Directory.Exists(folder))
        {
            return -1;
        }

        try
        {
            return Directory.EnumerateFiles(folder, "*.json").Count();
        }
        catch
        {
            return -1;
        }
    }
}
