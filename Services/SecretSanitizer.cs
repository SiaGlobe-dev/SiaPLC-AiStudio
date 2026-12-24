/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SiaPLC.AiStudio.Services;

/// <summary>Найденная утечка секрета: где и какой ключ (значение не показываем).</summary>
public sealed record SecretLeak(string RelativeFile, string SecretId);

/// <summary>
/// Проверка проекта и сгенерированных файлов на реальные значения из «Секретов».
/// Секреты нельзя использовать даже как примеры/placeholder — только нейтральные
/// (MyHomeWiFi, 192.0.2.10). Утечка блокирует публикацию/прошивку как ошибка проекта.
/// </summary>
public static class SecretSanitizer
{
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".md", ".txt", ".cs", ".js", ".css", ".html", ".tpl", ".ini",
        ".cpp", ".h", ".axaml", ".xml", ".ps1", ".bat", ".cfg", ".yaml", ".yml"
    };

    private static readonly HashSet<string> SkipDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pio", ".git", "bin", "obj", "publish", "publish-debug", "node_modules", ".vs"
    };

    public static IReadOnlyList<SecretLeak> Scan(params string[] directories)
    {
        var secrets = SecretsInventory.Values();
        if (secrets.Count == 0)
        {
            return Array.Empty<SecretLeak>();
        }

        var leaks = new List<SecretLeak>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in directories.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (var file in EnumerateTextFiles(directory))
            {
                string text;
                try
                {
                    var info = new FileInfo(file);
                    if (info.Length > 4 * 1024 * 1024)
                    {
                        continue;
                    }

                    text = File.ReadAllText(file, Encoding.UTF8);
                }
                catch
                {
                    continue;
                }

                foreach (var (id, value) in secrets)
                {
                    if (!text.Contains(value, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var relative = Path.GetRelativePath(directory, file);
                    var marker = relative + "|" + id;
                    if (seen.Add(marker))
                    {
                        leaks.Add(new SecretLeak(relative, id));
                    }
                }
            }
        }

        return leaks;
    }

    private static IEnumerable<string> EnumerateTextFiles(string directory)
    {
        var stack = new Stack<string>();
        stack.Push(directory);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current);
            }
            catch
            {
                continue;
            }

            foreach (var entry in entries)
            {
                if (Directory.Exists(entry))
                {
                    if (!SkipDirectories.Contains(Path.GetFileName(entry)))
                    {
                        stack.Push(entry);
                    }

                    continue;
                }

                if (TextExtensions.Contains(Path.GetExtension(entry)))
                {
                    yield return entry;
                }
            }
        }
    }
}
