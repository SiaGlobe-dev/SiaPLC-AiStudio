/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
using System.IO.Ports;
using System.Management;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Codegen;

using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Hardware;

public sealed record SerialPortInfo(
    string Port,
    string Description,
    string Manufacturer,
    string PnpDeviceId,
    string Status,
    bool LikelyEsp32);

public sealed record ProbeResult(
    bool Ok,
    string Port,
    string Chip,
    string Revision,
    string Features,
    string Mac,
    string FlashSize,
    string FlashType,
    string Error,
    string Raw);

public sealed record FlashResult(
    bool Ok,
    string Port,
    string ProjectDirectory,
    int ExitCode,
    string Output,
    string Error,
    long ElapsedMs);

public sealed record MonitorResult(
    bool Ok,
    string Port,
    IReadOnlyList<string> Lines,
    string Error);

/// <summary>Итог записи Wi-Fi в NVS платы по COM-порту.</summary>
public sealed record ProvisionResult(bool Ok, string Port, string Message, string Output);

public sealed record BoardResult(
    bool Ok,
    string Host,
    JsonNode? Health,
    JsonNode? State,
    string Error);

/// <summary>
/// Поиск платы, COM-порта, прошивка и чтение serial.
/// Всё локально: WMI для портов, esptool и PlatformIO для ESP32-S3.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class HardwareService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    private readonly CaseRepository _case;

    public HardwareService(CaseRepository repository)
    {
        _case = repository;
    }

    public IReadOnlyList<SerialPortInfo> ListPorts()
    {
        var ports = new Dictionary<string, SerialPortInfo>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Description, Manufacturer, PNPDeviceID, Status FROM Win32_PnPEntity WHERE PNPClass = 'Ports'");
            foreach (ManagementObject item in searcher.Get())
            {
                var name = item["Name"]?.ToString() ?? string.Empty;
                var match = Regex.Match(name, @"(COM\d+)", RegexOptions.IgnoreCase);
                if (!match.Success)
                {
                    continue;
                }

                var port = match.Groups[1].Value.ToUpperInvariant();
                var description = item["Description"]?.ToString() ?? name;
                var manufacturer = item["Manufacturer"]?.ToString() ?? string.Empty;
                var pnp = item["PNPDeviceID"]?.ToString() ?? string.Empty;
                var status = item["Status"]?.ToString() ?? string.Empty;
                ports[port] = new SerialPortInfo(
                    port,
                    description,
                    manufacturer,
                    pnp,
                    status,
                    IsLikelyEsp32(description, pnp));
            }
        }
        catch
        {
            // WMI может быть недоступен — останутся имена портов ниже.
        }

        foreach (var name in SerialPort.GetPortNames())
        {
            var port = name.Trim().ToUpperInvariant();
            if (!ports.ContainsKey(port))
            {
                ports[port] = new SerialPortInfo(port, "Последовательный порт", string.Empty, string.Empty, string.Empty, false);
            }
        }

        return ports.Values
            .OrderBy(p => ComNumber(p.Port))
            .ThenBy(p => p.Port, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<ProbeResult> ProbeAsync(string port, CancellationToken cancellationToken = default)
    {
        port = NormalizePort(port);
        if (port.Length == 0)
        {
            return ErrorProbe(port, "Не указан COM-порт");
        }

        var esptool = ResolveEsptool();
        if (esptool is null)
        {
            return ErrorProbe(port, "esptool.py не найден. Установите PlatformIO.");
        }

        var chip = await RunToolAsync(
            esptool,
            new[] { "-p", port, "-b", "115200", "chip_id" },
            60000,
            cancellationToken);

        if (chip.ExitCode != 0)
        {
            return ErrorProbe(port, Trim(chip.Output + "\n" + chip.Error, 6000));
        }

        var flash = await RunToolAsync(
            esptool,
            new[] { "-p", port, "-b", "115200", "flash_id" },
            60000,
            cancellationToken);

        var raw = (chip.Output + "\n" + chip.Error + "\n" + flash.Output + "\n" + flash.Error).Trim();
        var chipMatch = Regex.Match(raw, @"Chip is (.+?) \(revision ([^)]+)\)", RegexOptions.IgnoreCase);
        var macMatch = Regex.Match(raw, @"MAC:\s*([0-9A-Fa-f:]{17})");
        var featuresMatch = Regex.Match(raw, @"Features:\s*(.+)", RegexOptions.IgnoreCase);
        var flashSizeMatch = Regex.Match(raw, @"Detected flash size:\s*(\S+)", RegexOptions.IgnoreCase);
        var flashTypeMatch = Regex.Match(raw, @"Flash type set in eFuse:\s*(.+)", RegexOptions.IgnoreCase);

        var ok = chipMatch.Success && macMatch.Success;
        return new ProbeResult(
            ok,
            port,
            chipMatch.Success ? chipMatch.Groups[1].Value.Trim() : string.Empty,
            chipMatch.Success ? chipMatch.Groups[2].Value.Trim() : string.Empty,
            featuresMatch.Success ? featuresMatch.Groups[1].Value.Trim() : string.Empty,
            macMatch.Success ? macMatch.Groups[1].Value.Trim() : string.Empty,
            flashSizeMatch.Success ? flashSizeMatch.Groups[1].Value.Trim() : string.Empty,
            flashTypeMatch.Success ? flashTypeMatch.Groups[1].Value.Trim() : string.Empty,
            ok ? string.Empty : "Плата не ответила как ESP32",
            Trim(raw, 8000));
    }

    public GeneratedProject Generate()
    {
        // WifiProvisioning читается внутри Esp32ProjectGenerator:
        // файл %LOCALAPPDATA%\SiaPLC-AiStudio\wifi.json не попадает в репозиторий.
        return Esp32ProjectGenerator.Generate(_case, App.Passports);
    }

    public async Task<FlashResult> FlashAsync(string port, CancellationToken cancellationToken = default)
    {
        port = NormalizePort(port);
        if (port.Length == 0)
        {
            return new FlashResult(false, port, string.Empty, -1, string.Empty, "Не указан COM-порт", 0);
        }

        // buildGate: release — только после ручного утверждения.
        // В тестовом режиме допускается стендовая прошивка по временному допуску ИИ.
        var approval = UiApproval.Evaluate(_case);
        if (!approval.Allowed)
        {
            var testApproval = TestApprovalService.Evaluate(_case, approval);
            if (!testApproval.Allowed)
            {
                return new FlashResult(
                    false,
                    port,
                    string.Empty,
                    -1,
                    string.Empty,
                    "Прошивка запрещена buildGate: " + string.Join("; ", approval.Reasons) +
                    (testApproval.Reasons.Count > 0 ? " · тест: " + string.Join("; ", testApproval.Reasons) : string.Empty),
                    0);
            }

            if (!testApproval.AllowFlash)
            {
                return new FlashResult(
                    false,
                    port,
                    string.Empty,
                    -1,
                    string.Empty,
                    "Тестовый допуск ИИ не разрешает прошивку стенда",
                    0);
            }
        }

        var pio = ResolvePio();
        if (pio is null)
        {
            return new FlashResult(false, port, string.Empty, -1, string.Empty, "PlatformIO (pio) не найден", 0);
        }

        GeneratedProject project;
        try
        {
            project = Generate();
        }
        catch (Exception ex)
        {
            return new FlashResult(false, port, string.Empty, -1, string.Empty, "Генерация: " + ex.Message, 0);
        }

        var stopwatch = Stopwatch.StartNew();
        var args = new List<string>
        {
            "run",
            "-d", project.Directory,
            "-t", "upload",
            "--upload-port", port
        };

        var result = await RunToolAsync(pio, args, 600000, cancellationToken);

        // Образ LittleFS (data/templates) — вместе с прошивкой: на плате должны быть JSON.
        var dataDirectory = Path.Combine(project.Directory, "data");
        if (result.ExitCode == 0 && Directory.Exists(dataDirectory))
        {
            var fsArgs = new List<string>
            {
                "run",
                "-d", project.Directory,
                "-t", "uploadfs",
                "--upload-port", port
            };
            var fsResult = await RunToolAsync(pio, fsArgs, 600000, cancellationToken);
            result = new ToolRun(
                result.ExitCode == 0 && fsResult.ExitCode != 0 ? fsResult.ExitCode : result.ExitCode,
                result.Output + "\n--- uploadfs ---\n" + fsResult.Output,
                result.Error + (fsResult.Error.Length > 0 ? "\n" + fsResult.Error : string.Empty));
        }

        stopwatch.Stop();
        var output = Trim(result.Output + "\n" + result.Error, 20000);
        var ok = result.ExitCode == 0
                 && (output.Contains("SUCCESS", StringComparison.OrdinalIgnoreCase)
                     || output.Contains("Hash of data verified", StringComparison.OrdinalIgnoreCase));

        return new FlashResult(
            ok,
            port,
            project.Directory,
            result.ExitCode,
            output,
            ok ? string.Empty : "PlatformIO upload завершился с ошибкой",
            stopwatch.ElapsedMilliseconds);
    }

    /// <summary>
    /// Записать SSID/пароль домашней сети в NVS платы по COM-порту.
    /// Плата ждёт строку "wifi SSID|ПАРОЛЬ", сохраняет в NVS и перезапускается.
    /// </summary>
    public async Task<ProvisionResult> ProvisionWifiAsync(
        string port,
        string ssid,
        string password,
        CancellationToken cancellationToken = default)
    {
        port = NormalizePort(port);
        ssid = (ssid ?? string.Empty).Trim();
        password ??= string.Empty;

        if (port.Length == 0)
        {
            return new ProvisionResult(false, port, "Не указан COM-порт", string.Empty);
        }

        if (ssid.Length == 0 || ssid.Length > 32)
        {
            return new ProvisionResult(false, port, "SSID должен быть от 1 до 32 символов", string.Empty);
        }

        if (password.Length > 0 && password.Length < 8)
        {
            return new ProvisionResult(false, port, "Пароль короче 8 символов", string.Empty);
        }

        var output = new StringBuilder();
        try
        {
            using var serial = new SerialPort(port, 115200, Parity.None, 8, StopBits.One)
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                NewLine = "\n",
                ReadTimeout = 500,
                WriteTimeout = 1500,
                DtrEnable = false,
                RtsEnable = false
            };

            serial.Open();
            await Task.Delay(250, cancellationToken);
            serial.Write("wifi " + ssid + "|" + password + "\n");
            serial.BaseStream.Flush();

            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var line = serial.ReadLine().Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    output.AppendLine(line);
                    if (line.Contains("перезапуск", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("сохранён", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
                catch (TimeoutException)
                {
                    // ждём дальше
                }
            }

            return new ProvisionResult(
                true,
                port,
                "Wi-Fi отправлен в NVS платы, плата перезапускается",
                Trim(output.ToString(), 2000));
        }
        catch (UnauthorizedAccessException)
        {
            return new ProvisionResult(false, port, "COM-порт занят другой программой", Trim(output.ToString(), 2000));
        }
        catch (Exception ex)
        {
            return new ProvisionResult(false, port, "Ошибка записи Wi-Fi: " + ex.Message, Trim(output.ToString(), 2000));
        }
    }

    public async Task<MonitorResult> MonitorAsync(
        string port,
        int seconds,
        bool reset,
        CancellationToken cancellationToken = default)
    {
        port = NormalizePort(port);
        seconds = Math.Clamp(seconds <= 0 ? 8 : seconds, 3, 30);

        try
        {
            using var serial = new SerialPort(port, 115200, Parity.None, 8, StopBits.One)
            {
                Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                NewLine = "\n",
                ReadTimeout = 400,
                WriteTimeout = 400
            };

            serial.Open();
            if (reset)
            {
                try
                {
                    serial.DtrEnable = false;
                    serial.RtsEnable = true;
                    await Task.Delay(120, cancellationToken);
                    serial.RtsEnable = false;
                    await Task.Delay(80, cancellationToken);
                }
                catch
                {
                    // некоторые USB-UART не умеют управлять линиями
                }
            }

            var builder = new StringBuilder();
            var deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var chunk = serial.ReadExisting();
                    if (chunk.Length > 0)
                    {
                        builder.Append(chunk);
                    }
                }
                catch (TimeoutException)
                {
                    // штатно
                }

                await Task.Delay(100, cancellationToken);
            }

            var lines = builder.ToString()
                .Replace("\r", string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd())
                .Where(line => line.Length > 0)
                .TakeLast(250)
                .ToArray();

            return new MonitorResult(true, port, lines, string.Empty);
        }
        catch (Exception ex)
        {
            return new MonitorResult(false, port, Array.Empty<string>(), ex.Message);
        }
    }

    public async Task<BoardResult> BoardAsync(
        string host,
        bool includeState,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return new BoardResult(false, host, null, null, "Не указан host");
        }

        var baseUrl = host.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? host
            : "http://" + host;
        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        try
        {
            var healthText = await Http.GetStringAsync(new Uri(baseUrl + "api/health"), cancellationToken);
            var health = JsonNode.Parse(healthText);

            JsonNode? state = null;
            if (includeState)
            {
                // Стандарт сети студии: в прошивку попадает только при bake = true.
            var wifi = NetworkStandard.Load()?.ForFirmware();
                var user = wifi?.WebUser ?? "admin";
                var password = wifi?.WebPassword ?? "autoclave";
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl + "api/state"));
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));
                using var response = await Http.SendAsync(request, cancellationToken);
                var stateText = await response.Content.ReadAsStringAsync(cancellationToken);
                state = JsonNode.Parse(stateText);
            }

            return new BoardResult(true, baseUrl, health, state, string.Empty);
        }
        catch (Exception ex)
        {
            return new BoardResult(false, baseUrl, null, null, ex.Message);
        }
    }

    // ─────────────────────────── Поиск инструментов ───────────────────────────

    private sealed record ToolCommand(string FileName, IReadOnlyList<string> PrefixArgs);

    private sealed record ToolRun(int ExitCode, string Output, string Error);

    private static async Task<ToolRun> RunToolAsync(
        ToolCommand tool,
        IReadOnlyList<string> args,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        var error = new StringBuilder();

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = tool.FileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
            startInfo.Environment["PYTHONUNBUFFERED"] = "1";

            foreach (var prefix in tool.PrefixArgs)
            {
                startInfo.ArgumentList.Add(prefix);
            }

            foreach (var arg in args)
            {
                startInfo.ArgumentList.Add(arg);
            }

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (output)
                    {
                        output.AppendLine(e.Data);
                    }
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (error)
                    {
                        error.AppendLine(e.Data);
                    }
                }
            };

            if (!process.Start())
            {
                return new ToolRun(-1, string.Empty, "Не удалось запустить " + tool.FileName);
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // ignore
                }

                return new ToolRun(-1, output.ToString(), "Таймаут выполнения " + tool.FileName);
            }

            process.WaitForExit();
            lock (output)
            {
                lock (error)
                {
                    return new ToolRun(process.ExitCode, output.ToString(), error.ToString());
                }
            }
        }
        catch (Exception ex)
        {
            lock (output)
            {
                lock (error)
                {
                    return new ToolRun(-1, output.ToString(), error + ex.Message);
                }
            }
        }
    }

    private static ToolCommand? ResolveEsptool()
    {
        var script = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".platformio",
            "packages",
            "tool-esptoolpy",
            "esptool.py");

        if (!File.Exists(script))
        {
            return null;
        }

        var python = FindOnPath("python.exe") ?? FindKnownPython();
        if (python is not null)
        {
            return new ToolCommand(python, new[] { script });
        }

        var py = FindOnPath("py.exe");
        return py is not null
            ? new ToolCommand(py, new[] { "-3", script })
            : new ToolCommand("python", new[] { script });
    }

    private static ToolCommand? ResolvePio()
    {
        var direct = FindOnPath("pio.exe");
        if (direct is not null)
        {
            return new ToolCommand(direct, Array.Empty<string>());
        }

        var candidates = new List<string>
        {
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".platformio",
                "penv",
                "Scripts",
                "pio.exe")
        };

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (Directory.Exists(appData))
        {
            foreach (var directory in Directory.GetDirectories(appData, "Python*"))
            {
                candidates.Add(Path.Combine(directory, "Scripts", "pio.exe"));
            }
        }

        var localPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "Python");
        if (Directory.Exists(localPrograms))
        {
            foreach (var directory in Directory.GetDirectories(localPrograms, "Python*"))
            {
                candidates.Add(Path.Combine(directory, "Scripts", "pio.exe"));
            }
        }

        candidates.Add(@"C:\Python314\Scripts\pio.exe");

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return new ToolCommand(candidate, Array.Empty<string>());
            }
        }

        var python = FindOnPath("python.exe") ?? FindKnownPython();
        return python is not null
            ? new ToolCommand(python, new[] { "-m", "platformio" })
            : null;
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // ignore bad PATH entry
            }
        }

        return null;
    }

    private static string? FindKnownPython()
    {
        var candidates = new[]
        {
            @"C:\Python314\python.exe",
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "Python",
                "Python314",
                "python.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    // ─────────────────────────── Утилиты ───────────────────────────

    private static bool IsLikelyEsp32(string description, string pnp)
    {
        var text = description + " " + pnp;
        return text.Contains("VID_303A", StringComparison.OrdinalIgnoreCase)
               || text.Contains("CH343", StringComparison.OrdinalIgnoreCase)
               || text.Contains("CH340", StringComparison.OrdinalIgnoreCase)
               || text.Contains("CP210", StringComparison.OrdinalIgnoreCase)
               || text.Contains("ESP32", StringComparison.OrdinalIgnoreCase)
               || text.Contains("USB-SERIAL", StringComparison.OrdinalIgnoreCase)
               || text.Contains("USB-Enhanced-SERIAL", StringComparison.OrdinalIgnoreCase);
    }

    private static int ComNumber(string port) =>
        int.TryParse(port.AsSpan(3), out var number) ? number : int.MaxValue;

    private static string NormalizePort(string port)
    {
        var text = (port ?? string.Empty).Trim().ToUpperInvariant();
        if (text.StartsWith("COM", StringComparison.Ordinal) && int.TryParse(text.AsSpan(3), out _))
        {
            return text;
        }

        return text;
    }

    private static ProbeResult ErrorProbe(string port, string error) =>
        new(false, port, string.Empty, string.Empty, string.Empty, string.Empty,
            string.Empty, string.Empty, error, error);

    private static string Trim(string text, int max) =>
        text.Length <= max ? text : text[^max..];
}
