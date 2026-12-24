/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Hardware;

/// <summary>
/// Внутренний HTTP API оборудования. Наружу — только через 48820/api/hardware.
/// Позволяет найти COM-порт и плату, сгенерировать проект, прошить ESP32-S3,
/// прочитать serial и проверить HTTP-состояние платы.
/// </summary>
public sealed class HardwareApiServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly HardwareService _hardware;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private int _requestCount;

    public HardwareApiServer(HardwareService hardware)
    {
        _hardware = hardware;
    }

    public int Port { get; private set; }

    public bool Started { get; private set; }

    public string Error { get; private set; } = string.Empty;

    public string Url => Started ? $"http://127.0.0.1:{Port}" : string.Empty;

    public int RequestCount => _requestCount;

    public void Start()
    {
        try
        {
            _listener = BindEphemeral();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            StudioApi.HardwarePort = Port;
            Started = true;
            _ = Task.Run(AcceptLoopAsync);
        }
        catch (Exception ex)
        {
            Started = false;
            Error = ex.Message;
        }
    }

    private static TcpListener BindEphemeral()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                var headerBytes = new List<byte>(1024);
                var single = new byte[1];
                while (headerBytes.Count < 65536)
                {
                    var read = await stream.ReadAsync(single, _cts.Token);
                    if (read == 0)
                    {
                        return;
                    }

                    headerBytes.Add(single[0]);
                    if (headerBytes.Count >= 4
                        && headerBytes[^4] == (byte)'\r' && headerBytes[^3] == (byte)'\n'
                        && headerBytes[^2] == (byte)'\r' && headerBytes[^1] == (byte)'\n')
                    {
                        break;
                    }
                }

                var headerText = Encoding.UTF8.GetString(headerBytes.ToArray());
                var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0)
                {
                    return;
                }

                var requestParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (requestParts.Length < 2)
                {
                    return;
                }

                var method = requestParts[0].ToUpperInvariant();
                var target = requestParts[1];
                var contentLength = 0;
                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    if (line[..separator].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(line[(separator + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var length))
                    {
                        contentLength = length;
                    }
                }

                var body = string.Empty;
                if (contentLength > 0)
                {
                    var bodyBytes = new byte[Math.Min(contentLength, 1_048_576)];
                    var offset = 0;
                    while (offset < bodyBytes.Length)
                    {
                        var read = await stream.ReadAsync(bodyBytes.AsMemory(offset, bodyBytes.Length - offset), _cts.Token);
                        if (read == 0)
                        {
                            break;
                        }

                        offset += read;
                    }

                    body = Encoding.UTF8.GetString(bodyBytes, 0, offset);
                }

                Interlocked.Increment(ref _requestCount);
                var uri = new Uri("http://127.0.0.1" + target);
                var (status, payload) = await DispatchAsync(method, uri.AbsolutePath, uri.Query, body);
                var json = payload is null ? string.Empty : JsonSerializer.Serialize(payload, JsonOptions);
                await WriteResponseAsync(stream, status, json);
            }
        }
        catch (Exception ex)
        {
            // клиент отвалился или упал обработчик — пишем причину в журнал.
            try { SiaPLC.AiStudio.Program.Log("hardware api: " + ex); } catch { }
        }
    }

    private async Task<(int Status, object? Body)> DispatchAsync(string method, string path, string query, string body)
    {
        if (method == "OPTIONS")
        {
            return (204, null);
        }

        var route = path.TrimEnd('/').ToLowerInvariant();
        var parameters = ParseQuery(query);

        if (route is "/api/hardware" or "/api/hardware/help")
        {
            return (200, Help());
        }

        if (route == "/api/hardware/ports")
        {
            if (method != "GET")
            {
                return (405, new { ok = false, error = "Нужен GET" });
            }

            var ports = _hardware.ListPorts();
            return (200, new { ok = true, ports, recommended = ports.FirstOrDefault(p => p.LikelyEsp32)?.Port });
        }

        if (route == "/api/hardware/probe")
        {
            if (method != "GET")
            {
                return (405, new { ok = false, error = "Нужен GET" });
            }

            var port = ResolvePort(parameters.GetValueOrDefault("port"));
            if (port.Length == 0)
            {
                return (400, new { ok = false, error = "COM-порт не найден" });
            }

            var result = await _hardware.ProbeAsync(port, _cts.Token);
            return (result.Ok ? 200 : 500, result);
        }

        if (route == "/api/hardware/generate")
        {
            if (method != "POST")
            {
                return (405, new { ok = false, error = "Нужен POST" });
            }

            var project = _hardware.Generate();
            return (200, new
            {
                ok = true,
                directory = project.Directory,
                main = project.MainPath,
                lockFile = project.LockPath,
                files = project.Files,
                deploymentAllowed = project.DeploymentAllowed,
                reasons = project.BlockedReasons
            });
        }

        if (route == "/api/hardware/generate-all")
        {
            if (method != "POST")
            {
                return (405, new { ok = false, error = "Нужен POST" });
            }

            var generated = new List<object>();
            foreach (var info in SiaPLC.AiStudio.Cases.ProjectRegistry.List())
            {
                try
                {
                    var repository = SiaPLC.AiStudio.Cases.CaseRepository.Load(info.Id);
                    var project = new HardwareService(repository).Generate();
                    generated.Add(new { id = info.Id, ok = true, directory = project.Directory });
                }
                catch (Exception ex)
                {
                    generated.Add(new { id = info.Id, ok = false, error = ex.Message });
                }
            }

            return (200, new { ok = true, count = generated.Count, projects = generated });
        }

        if (route == "/api/hardware/sync-libs")
        {
            if (method != "POST")
            {
                return (405, new { ok = false, error = "Нужен POST" });
            }

            var started = SiaPLC.AiStudio.Codegen.LibrarySync.Start();
            return (200, new { ok = true, started });
        }

        if (route == "/api/hardware/sync-libs/status")
        {
            return (200, new
            {
                ok = true,
                running = SiaPLC.AiStudio.Codegen.LibrarySync.IsRunning,
                message = SiaPLC.AiStudio.Codegen.LibrarySync.LastMessage,
                added = SiaPLC.AiStudio.Codegen.LibrarySync.LastAdded
            });
        }

        if (route == "/api/hardware/flash")
        {
            if (method != "POST")
            {
                return (405, new { ok = false, error = "Нужен POST" });
            }

            var request = ParseBody(body);
            var port = ResolvePort(GetString(request, "port"));
            if (port.Length == 0)
            {
                return (400, new { ok = false, error = "COM-порт не найден" });
            }

            try
            {
                var result = await _hardware.FlashAsync(port, _cts.Token);
                return (result.Ok ? 200 : 500, result);
            }
            catch (Exception ex)
            {
                SiaPLC.AiStudio.Program.Log("hardware flash: " + ex);
                return (500, new { ok = false, error = "прошивка: " + ex.Message });
            }
        }

        if (route == "/api/hardware/provision-wifi")
        {
            if (method != "POST")
            {
                return (405, new { ok = false, error = "Нужен POST" });
            }

            var request = ParseBody(body);
            var port = ResolvePort(GetString(request, "port"));
            if (port.Length == 0)
            {
                return (400, new { ok = false, error = "COM-порт не найден" });
            }

            try
            {
                var result = await _hardware.ProvisionWifiAsync(
                    port,
                    GetString(request, "ssid"),
                    GetString(request, "pass"),
                    _cts.Token);
                return (result.Ok ? 200 : 500, result);
            }
            catch (Exception ex)
            {
                SiaPLC.AiStudio.Program.Log("hardware provision-wifi: " + ex);
                return (500, new { ok = false, error = "запись Wi-Fi: " + ex.Message });
            }
        }

        if (route == "/api/hardware/monitor")
        {
            if (method != "GET")
            {
                return (405, new { ok = false, error = "Нужен GET" });
            }

            var port = ResolvePort(parameters.GetValueOrDefault("port"));
            if (port.Length == 0)
            {
                return (400, new { ok = false, error = "COM-порт не найден" });
            }

            var seconds = ParseInt(parameters.GetValueOrDefault("seconds"), 8);
            var reset = ParseBool(parameters.GetValueOrDefault("reset"), true);
            var result = await _hardware.MonitorAsync(port, seconds, reset, _cts.Token);
            return (result.Ok ? 200 : 500, result);
        }

        if (route == "/api/hardware/board")
        {
            if (method != "GET")
            {
                return (405, new { ok = false, error = "Нужен GET" });
            }

            var host = parameters.GetValueOrDefault("host") ?? string.Empty;
            var includeState = ParseBool(parameters.GetValueOrDefault("state"), false);
            var result = await _hardware.BoardAsync(host, includeState, _cts.Token);
            return (result.Ok ? 200 : 500, result);
        }

        return (404, new { ok = false, error = "неизвестный путь: " + path });
    }

    private string ResolvePort(string? requested)
    {
        var port = (requested ?? string.Empty).Trim().ToUpperInvariant();
        if (port.Length > 0)
        {
            return port;
        }

        var ports = _hardware.ListPorts();
        return ports.FirstOrDefault(p => p.LikelyEsp32)?.Port ?? ports.FirstOrDefault()?.Port ?? string.Empty;
    }

    private object Help() => new
    {
        app = "SiaPLC-AiStudio hardware API",
        api = StudioApi.Started ? StudioApi.Url("/api/hardware") : Url,
        endpoints = new[]
        {
            "GET  /api/hardware/ports",
            "GET  /api/hardware/probe?port=COM5",
            "POST /api/hardware/generate",
            "POST /api/hardware/flash   {\"port\":\"COM5\"}",
            "GET  /api/hardware/monitor?port=COM5&seconds=10&reset=1",
            "GET  /api/hardware/board?host=192.168.1.50&state=1"
        },
        note = "Порт можно не указывать — API выберет первый похожий на ESP32."
    };

    private static JsonObject ParseBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new JsonObject();
        }

        return JsonNode.Parse(body) as JsonObject ?? new JsonObject();
    }

    private static string? GetString(JsonObject body, string name)
    {
        try
        {
            return body[name]?.GetValue<string>();
        }
        catch
        {
            return body[name]?.ToJsonString().Trim('"');
        }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return result;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            result[Uri.UnescapeDataString(parts[0])] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
        }

        return result;
    }

    private static int ParseInt(string? text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private static bool ParseBool(string? text, bool fallback) =>
        text switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => fallback
        };

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string json)
    {
        var statusText = status switch
        {
            200 => "OK",
            204 => "No Content",
            400 => "Bad Request",
            405 => "Method Not Allowed",
            500 => "Internal Server Error",
            _ => "Error"
        };

        var body = Encoding.UTF8.GetBytes(json);
        var header = $"HTTP/1.1 {status} {statusText}\r\n" +
                     "Content-Type: application/json; charset=utf-8\r\n" +
                     "Access-Control-Allow-Origin: *\r\n" +
                     "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                     "Access-Control-Allow-Headers: Content-Type\r\n" +
                     "Cache-Control: no-store\r\n" +
                     $"Content-Length: {body.Length}\r\n" +
                     "Connection: close\r\n\r\n";

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        if (body.Length > 0)
        {
            await stream.WriteAsync(body);
        }

        await stream.FlushAsync();
    }

    public void Dispose()
    {
        try
        {
            _cts.Cancel();
            _listener?.Stop();
        }
        catch
        {
            // ignore
        }
    }
}
