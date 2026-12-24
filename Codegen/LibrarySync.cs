/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
using System.Text.Json;

namespace SiaPLC.AiStudio.Codegen;

/// <summary>
/// Синхронизация библиотек из паспортов в общую папку _pio\libs.
/// PlatformIO с lib_extra_dirs сам ничего не скачивает: новая библиотека в паспорте
/// должна быть заранее положена в общее хранилище. Класс читает
/// passports/**/codegen.libraries и ставит недостающие прямо в общую папку
/// (pio pkg install --global --storage-dir), без временных проектов.
/// </summary>
public static class LibrarySync
{
    private static readonly object Gate = new();

    public static bool IsRunning { get; private set; }

    public static string LastMessage { get; private set; } = string.Empty;

    public static IReadOnlyList<string> LastAdded { get; private set; } = Array.Empty<string>();

    /// <summary>Ставит синхронизацию в фон, чтобы HTTP-запрос не ждал установку.</summary>
    public static bool Start()
    {
        lock (Gate)
        {
            if (IsRunning)
            {
                return false;
            }

            IsRunning = true;
            LastMessage = "идёт проверка библиотек...";
            LastAdded = Array.Empty<string>();
        }

        _ = Task.Run(() =>
        {
            try
            {
                var added = Sync(out var message);
                lock (Gate)
                {
                    LastAdded = added;
                    LastMessage = message;
                }
            }
            catch (Exception ex)
            {
                lock (Gate)
                {
                    LastMessage = "ошибка: " + ex.Message;
                }

                Program.Log("синхронизация библиотек: " + ex);
            }
            finally
            {
                lock (Gate)
                {
                    IsRunning = false;
                }
            }
        });

        return true;
    }

    public static IReadOnlyList<string> Sync(out string message)
    {
        var added = new List<string>();
        var specs = CollectSpecs();
        var target = Esp32ProjectGenerator.SharedLibsDirectory();
        var before = new HashSet<string>(
            Directory.EnumerateDirectories(target).Select(Path.GetFileName)!,
            StringComparer.OrdinalIgnoreCase);

        var pio = ResolvePio();
        if (pio is null)
        {
            message = "PlatformIO (pio) не найден";
            return added;
        }

        foreach (var spec in specs)
        {
            // Быстрая проверка: папка библиотеки уже есть — pio не зовём.
            var name = SpecName(spec);
            if (name.Length > 0 && Directory.Exists(Path.Combine(target, name)))
            {
                continue;
            }

            try
            {
                var psi = new ProcessStartInfo(pio)
                {
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("pkg");
                psi.ArgumentList.Add("install");
                psi.ArgumentList.Add("--global");
                psi.ArgumentList.Add("--library");
                psi.ArgumentList.Add(spec);
                psi.ArgumentList.Add("--storage-dir");
                psi.ArgumentList.Add(target);
                psi.ArgumentList.Add("--no-save");

                var coreDir = ResolveCoreDir();
                if (!string.IsNullOrWhiteSpace(coreDir))
                {
                    psi.Environment["PLATFORMIO_CORE_DIR"] = coreDir;
                }

                using var process = Process.Start(psi);
                if (process is null)
                {
                    continue;
                }

                process.StandardInput.Close();
                var output = new System.Text.StringBuilder();
                process.OutputDataReceived += (_, e) => { if (e.Data is not null) { lock (output) { output.AppendLine(e.Data); } } };
                process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { lock (output) { output.AppendLine(e.Data); } } };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit(180_000);
                if (!process.HasExited)
                {
                    try { process.Kill(true); } catch { }
                }
                else if (process.ExitCode != 0)
                {
                    Program.Log($"синхронизация библиотек: {spec}: код {process.ExitCode}: {output.ToString().Trim()}");
                }
            }
            catch (Exception ex)
            {
                Program.Log($"синхронизация библиотек: {spec}: {ex.Message}");
            }
        }

        var after = Directory.EnumerateDirectories(target).Select(Path.GetFileName)!.ToList();
        added.AddRange(after.Where(name => !before.Contains(name)));

        message = added.Count == 0
            ? $"все библиотеки на месте ({specs.Count} спецификаций)"
            : "добавлено: " + string.Join(", ", added);
        Program.Log("синхронизация библиотек: " + message);
        return added;
    }

    private static string SpecName(string spec)
    {
        var value = spec;
        var at = value.IndexOf('@');
        if (at >= 0)
        {
            value = value[..at];
        }

        var slash = value.LastIndexOf('/');
        return slash >= 0 ? value[(slash + 1)..].Trim() : value.Trim();
    }

    private static SortedSet<string> CollectSpecs()
    {
        var specs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in Esp32ProjectGenerator.StandardLibraries)
        {
            specs.Add(spec);
        }

        var passports = App.Settings?.Paths?.PassportsDirectory ?? string.Empty;
        if (!Directory.Exists(passports))
        {
            return specs;
        }

        foreach (var file in Directory.EnumerateFiles(passports, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.TryGetProperty("codegen", out var codegen)
                    && codegen.TryGetProperty("libraries", out var libraries)
                    && libraries.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in libraries.EnumerateArray())
                    {
                        var spec = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(spec))
                        {
                            specs.Add(spec!);
                        }
                    }
                }
            }
            catch
            {
                // битый паспорт не должен ломать синхронизацию
            }
        }

        return specs;
    }

    private static string? ResolveCoreDir()
    {
        var configured = Environment.GetEnvironmentVariable("PLATFORMIO_CORE_DIR");
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return configured;
        }

        var userProfile = Environment.GetEnvironmentVariable("USERPROFILE");
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            var candidate = Path.Combine(userProfile!, ".platformio");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        try
        {
            foreach (var userDirectory in Directory.EnumerateDirectories(@"C:\Users"))
            {
                var candidate = Path.Combine(userDirectory, ".platformio");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // нет доступа к списку профилей
        }

        var fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SiaGlobe",
            "SiaPLC-AiStudio",
            "platformio-core");
        Directory.CreateDirectory(fallback);
        return fallback;
    }

    private static string? ResolvePio()
    {
        var direct = FindOnPath("pio.exe") ?? FindOnPath("pio");
        if (direct is not null)
        {
            return direct;
        }

        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".platformio", "penv", "Scripts", "pio.exe")
        };

        foreach (var localRoot in new[]
                 {
                     Environment.GetEnvironmentVariable("LOCALAPPDATA"),
                     Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                 })
        {
            if (!string.IsNullOrWhiteSpace(localRoot))
            {
                candidates.Add(Path.Combine(localRoot!, "Programs", "Python", "Python312", "Scripts", "pio.exe"));
            }
        }

        try
        {
            foreach (var userDirectory in Directory.EnumerateDirectories(@"C:\Users"))
            {
                var pythonRoot = Path.Combine(userDirectory, "AppData", "Local", "Programs", "Python");
                if (!Directory.Exists(pythonRoot))
                {
                    continue;
                }

                foreach (var pythonDirectory in Directory.EnumerateDirectories(pythonRoot, "Python*"))
                {
                    candidates.Add(Path.Combine(pythonDirectory, "Scripts", "pio.exe"));
                }
            }
        }
        catch
        {
            // нет доступа к списку профилей — остаются кандидаты выше
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindOnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // некорректная запись в PATH
            }
        }

        return null;
    }
}
