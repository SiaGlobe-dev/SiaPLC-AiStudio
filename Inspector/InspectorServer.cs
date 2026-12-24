/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Inspector;

namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Локальный HTTP-сервер SiaWidgetInspector на 127.0.0.1: свой HTTP/1.1 поверх
/// TcpListener (паттерн WidgetBoxServer из SiaPLC-AiStudio). Маршруты:
/// /__harness/* — страница-харнесс; /files/** — папка виджетов; /api/** — управление.
/// </summary>
public sealed class InspectorServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".md"] = "text/markdown; charset=utf-8",
        [".txt"] = "text/plain; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2"
    };

    private readonly InspectorCore _core;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private int _requestCount;
    private readonly List<HarnessCell> _specCells = new();
    private string _specJobId = string.Empty;

    public InspectorServer(InspectorCore core)
    {
        _core = core;
    }

    public int Port { get; private set; }

    public bool Started { get; private set; }

    public string Error { get; private set; } = string.Empty;

    public string BaseUrl => Started ? $"http://127.0.0.1:{Port}" : string.Empty;

    public int Requests => _requestCount;

    public string LastRequest { get; private set; } = string.Empty;

    /// <summary>Харнесс прислал метрики ячеек (jobId, массив клеток).</summary>
    public event Action<string, JsonArray>? MetricsReceived;

    /// <summary>Спецификация сетки для текущего прогона: её читает харнесс через /__harness/spec.</summary>
    public void SetSpec(string jobId, IReadOnlyList<HarnessCell> cells)
    {
        _specJobId = jobId;
        _specCells.Clear();
        _specCells.AddRange(cells);
    }

    public void Start()
    {
        try
        {
            _listener = Bind(_core.Settings.Port > 0 ? _core.Settings.Port : ReadConfigPort());
            _listener.Start(256);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Started = true;

            // Токен нужен внешним скриптам ещё до первого открытия HTML.
            _ = ApiToken.Value;
            Program.Log($"SiaWidgetInspector API: {BaseUrl}");
            _ = Task.Run(AcceptLoopAsync);
        }
        catch (Exception ex)
        {
            Started = false;
            Error = ex.Message;
            Program.Log($"API не запустился: {ex.Message}");
        }
    }

    private static int ReadConfigPort()
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (File.Exists(file)
                && JsonNode.Parse(File.ReadAllText(file))?["port"] is JsonValue value
                && value.TryGetValue<int>(out var port))
            {
                return port;
            }
        }
        catch
        {
            // ниже — запасной порт
        }

        return 4180;
    }

    private static TcpListener Bind(int preferredPort)
    {
        for (var port = preferredPort; port < preferredPort + 12; port++)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return listener;
            }
            catch (SocketException)
            {
                // порт занят — пробуем следующий
            }
        }

        var fallback = new TcpListener(IPAddress.Loopback, 0);
        fallback.Start();
        return fallback;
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
                var cookie = string.Empty;
                var tokenHeader = string.Empty;

                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    var name = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();

                    if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(value, out var length))
                    {
                        contentLength = length;
                    }
                    else if (name.Equals("Cookie", StringComparison.OrdinalIgnoreCase))
                    {
                        cookie = value;
                    }
                    else if (name.Equals("X-Sia-Token", StringComparison.OrdinalIgnoreCase))
                    {
                        tokenHeader = value;
                    }
                }

                var body = string.Empty;
                if (contentLength > 0)
                {
                    var bodyBytes = new byte[Math.Min(contentLength, 1_048_576)];
                    var offset = 0;
                    while (offset < bodyBytes.Length)
                    {
                        var read = await stream.ReadAsync(
                            bodyBytes.AsMemory(offset, bodyBytes.Length - offset), _cts.Token);
                        if (read == 0)
                        {
                            break;
                        }

                        offset += read;
                    }

                    body = Encoding.UTF8.GetString(bodyBytes, 0, offset);
                }

                Interlocked.Increment(ref _requestCount);
                LastRequest = $"{method} {target}";

                var uri = ParseTarget(target);
                var rawPath = uri.AbsolutePath;
                var path = Unescape(rawPath);
                if (path.Length > 1 && path.EndsWith('/'))
                {
                    path = path.TrimEnd('/');
                }

                var query = ParseQuery(uri.Query);
                var response = Dispatch(method, path, query, body, cookie, tokenHeader);
                await WriteResponseAsync(stream, response);
            }
        }
        catch (Exception ex)
        {
            if (ex is not IOException and not SocketException and not OperationCanceledException
                and not ObjectDisposedException)
            {
                Program.Log("API: " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }

    private static Uri ParseTarget(string target)
    {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(target);
        }

        var path = target.StartsWith('/') ? target : "/" + target;
        return new Uri("http://127.0.0.1" + path);
    }

    private Response Dispatch(
        string method,
        string path,
        IReadOnlyDictionary<string, string> query,
        string body,
        string cookie,
        string tokenHeader)
    {
        if (method == "OPTIONS")
        {
            return new Response(204, "application/json; charset=utf-8", Array.Empty<byte>());
        }

        // Читаем всё без токена, меняем — только с локальным ключом.
        if (method is "POST" or "PUT" or "PATCH" or "DELETE")
        {
            var token = query.TryGetValue("token", out var queryToken) ? queryToken : tokenHeader;
            if (token.Length == 0)
            {
                token = ApiToken.FromCookie(cookie);
            }

            if (!ApiToken.Matches(token))
            {
                return Fail(403, "нет локального токена (api.token)");
            }
        }

        if (path is "/" or "/__harness")
        {
            return new Response(302, "text/html; charset=utf-8", Array.Empty<byte>())
            {
                Location = "/__harness/index.html"
            };
        }

        if (path.StartsWith("/__harness", StringComparison.OrdinalIgnoreCase))
        {
            return HarnessRoute(method, path, query);
        }

        if (path.StartsWith("/files/", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET" ? FileRoute(path["/files/".Length..]) : Fail(405, "Нужен GET");
        }

        if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return ApiRoute(method, path, query, body);
        }

        return Fail(404, "неизвестный путь: " + path);
    }

    // ---------- харнесс ----------

    private Response HarnessRoute(
        string method,
        string path,
        IReadOnlyDictionary<string, string> query)
    {
        if (path.Equals("/__harness/spec", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            return Json(200, SpecJson());
        }

        if (method != "GET")
        {
            return Fail(405, "Нужен GET");
        }

        var relative = path.Equals("/__harness", StringComparison.OrdinalIgnoreCase)
            ? "index.html"
            : path["/__harness/".Length..];
        if (relative.Length == 0)
        {
            relative = "index.html";
        }
        var file = Path.Combine(WebDir(), relative.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(file))
        {
            return Fail(404, "нет файла web/" + relative);
        }

        var contentType = ContentTypes.TryGetValue(Path.GetExtension(file), out var type)
            ? type
            : "application/octet-stream";
        var response = new Response(200, contentType, File.ReadAllBytes(file));
        if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            // Страница мастерской должна иметь локальный токен: иначе POST /api/pick
            // (клик по карточке) получает 403 и вкладка анализа не открывается.
            response = response with { Cookie = ApiToken.SetCookie };
        }
        return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
            ? response with { Cookie = ApiToken.SetCookie }
            : response;
    }

    private JsonObject SpecJson()
    {
        var cells = new JsonArray();
        foreach (var cell in _specCells)
        {
            cells.Add(new JsonObject
            {
                ["id"] = cell.Id,
                ["widgetId"] = cell.WidgetId,
                ["path"] = cell.Path,
                ["name"] = cell.Name,
                ["device"] = cell.Device,
                ["url"] = cell.Url,
                ["query"] = cell.Query,
                ["w"] = cell.W,
                ["h"] = cell.H,
                ["props"] = cell.Props?.DeepClone(),
                ["captionName"] = cell.CaptionName,
                ["overview"] = cell.Overview
            });
        }

        return new JsonObject
        {
            ["ok"] = true,
            ["jobId"] = _specJobId,
            ["gridBg"] = "#0d1626",
            ["cells"] = cells
        };
    }

    // ---------- файлы виджетов ----------

    private Response FileRoute(string relative)
    {
        var normalized = Unescape(relative).Replace('\\', '/').Trim('/');
        if (normalized.Length == 0
            || normalized.Contains("..", StringComparison.Ordinal)
            || normalized.Contains(':', StringComparison.Ordinal))
        {
            return Fail(404, "нет файла");
        }

        var root = _core.EffectiveRoot;
        if (root.Length == 0)
        {
            return Fail(503, "папка виджетов не выбрана");
        }

        var fullRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(
            Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return Fail(404, "нет файла: " + relative);
        }

        try
        {
            var contentType = ContentTypes.TryGetValue(Path.GetExtension(candidate), out var type)
                ? type
                : "application/octet-stream";
            var response = new Response(200, contentType, File.ReadAllBytes(candidate));
            return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                ? response with { Cookie = ApiToken.SetCookie }
                : response;
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    // ---------- API ----------

    private Response ApiRoute(
        string method,
        string path,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new
                {
                    ok = true,
                    app = "SiaWidgetInspector",
                    api = "1.0",
                    version = AppInfo.Version,
                    url = BaseUrl,
                    catalog = _core.Catalog.FormatKey,
                    widgets = _core.Catalog.Count,
                    requests = Requests,
                    lastRequest = LastRequest,
                    hostReady = _core.HostReady,
                    job = _core.ActiveJob?.State ?? "—",
                    time = DateTime.Now.ToString("HH:mm:ss")
                })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/version", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new
                {
                    ok = true,
                    app = "SiaWidgetInspector",
                    apiVersion = "1.0",
                    assemblyVersion = AppInfo.Version,
                    mode = AppInfo.Build
                })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/state", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new
                {
                    ok = true,
                    version = AppInfo.Version,
                    mode = AppInfo.Build,
                    port = Port,
                    root = _core.EffectiveRoot,
                    rootDefault = InspectorCore.DefaultRoot,
                    rootManual = _core.Settings.RootManual,
                    catalog = _core.Catalog.FormatKey,
                    widgets = _core.Catalog.Count,
                    hostReady = _core.HostReady,
                    summary = new
                    {
                        widgets = _core.LastResults.Count,
                        issues = _core.LastResults.Sum(result => result.Issues.Count),
                        high = _core.LastResults.Sum(result =>
                            result.Issues.Count(issue => issue.Severity == Severity.High)),
                        jsErrors = _core.LastJsErrors().Count
                    },
                    report = new
                    {
                        file = _core.ReportFile,
                        loaded = _core.LastReportLoaded,
                        readFrom = _core.LastReportFile,
                        at = _core.LastReportAt,
                        widgets = _core.LastReportWidgets,
                        issues = _core.LastReportIssues,
                        @fixed = _core.LastReportFixed
                    },
                    job = JobJson(_core.ActiveJob),
                    requests = Requests
                })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/metrics", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var parsed = ParseBody(body);
            if (parsed.Error.Length > 0)
            {
                return Fail(400, parsed.Error);
            }

            var metricsJobId = GetString(parsed.Value!, "jobId");
            var cells = parsed.Value!["cells"] as JsonArray ?? new JsonArray();
            MetricsReceived?.Invoke(metricsJobId, cells);
            return Json(200, new { ok = true, received = cells.Count });
        }

        if (path.Equals("/api/window", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            App.ShowMainWindow();
            return Json(200, new { ok = true, shown = true });
        }

        if (path.Equals("/api/tree", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new { ok = true, root = _core.EffectiveRoot, categories = _core.Catalog.TreeJson() })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/source", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                return Json(200, new
                {
                    ok = true,
                    root = _core.EffectiveRoot,
                    format = _core.Catalog.FormatKey,
                    formatLabel = _core.Catalog.Format,
                    widgets = _core.Catalog.Count,
                    recentRoots = _core.Settings.RecentRoots
                });
            }

            if (method == "POST")
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                var root = GetString(parsed.Value!, "root");
                if (root.Length == 0)
                {
                    return Fail(400, "нужно поле root");
                }

                // SetRoot уже запускает скан нового корня (план §2.2).
                var sourceJob = _core.SetRootAndScan(root);
                return Json(200, new { ok = true, root = _core.EffectiveRoot, jobId = sourceJob?.Id ?? "" });
            }

            return Fail(405, "Нужен GET или POST");
        }

        if (path.Equals("/api/widgets", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var list = new JsonArray();
            foreach (var widget in _core.Catalog.All)
            {
                var verdict = VerdictOf(widget.Id);
                list.Add(new JsonObject
                {
                    ["id"] = widget.Id,
                    ["name"] = widget.Meta.Name,
                    ["path"] = widget.Path,
                    ["category"] = widget.Meta.Category,
                    ["status"] = widget.Meta.Status,
                    ["issues"] = verdict.Issues,
                    ["high"] = verdict.High
                });
            }

            return Json(200, new { ok = true, count = list.Count, widgets = list });
        }

        if (path.StartsWith("/api/widgets/", StringComparison.OrdinalIgnoreCase))
        {
            return WidgetRoute(method, path, query, body);
        }

        if (path.Equals("/api/scan", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            string[]? rules = null;
            var root = string.Empty;
            if (!string.IsNullOrWhiteSpace(body))
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                root = GetString(parsed.Value!, "root");
                if (parsed.Value!["rules"] is JsonArray array)
                {
                    rules = array.Select(node => node?.GetValue<string>() ?? string.Empty)
                        .Where(text => text.Length > 0)
                        .ToArray();
                }
            }

            if (root.Length > 0)
            {
                _core.SetRoot(root);
            }

            var job = _core.StartScan(rules);
            return job is null
                ? Fail(409, "скан уже идёт")
                : Json(202, new { ok = true, jobId = job.Id, cells = job.TotalCells });
        }

        if (path.Equals("/api/pick", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var widgetId = string.Empty;
            if (!string.IsNullOrWhiteSpace(body))
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                widgetId = GetString(parsed.Value!, "widgetId");
                if (widgetId.Length == 0)
                {
                    widgetId = GetString(parsed.Value!, "id");
                }
            }

            if (widgetId.Length == 0 && query.TryGetValue("widget", out var fromQuery))
            {
                widgetId = fromQuery;
            }

            if (widgetId.Length == 0)
            {
                return Fail(400, "нужно поле widgetId");
            }

            if (_core.Catalog.Find(widgetId) is null)
            {
                return Fail(404, "виджет не найден: " + widgetId);
            }

            _core.PickWidget(widgetId);
            return Json(200, new { ok = true, widgetId });
        }

        if (path.Equals("/api/job", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var id = query.TryGetValue("id", out var value) ? value : string.Empty;
            var job = _core.ActiveJob;
            if (job is null || (id.Length > 0 && !job.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))
            {
                return Fail(404, "прогон не найден: " + id);
            }

            return Json(200, new { ok = true, job = JobJson(job) });
        }

        if (path.Equals("/api/js-errors", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var errors = new JsonArray();
            foreach (var (widgetId, text) in _core.LastJsErrors())
            {
                errors.Add(new JsonObject { ["widgetId"] = widgetId, ["text"] = text });
            }

            return Json(200, new { ok = true, count = errors.Count, errors });
        }

        if (path.Equals("/api/report/last", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var file = File.Exists(_core.ReportFile) ? _core.ReportFile : _core.LastReportFile;
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
            {
                return Fail(404, "отчёт ещё не создан: " + _core.ReportFile);
            }

            return new Response(
                200,
                "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes(File.ReadAllText(file)));
        }

        if (path.Equals("/api/report", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var format = query.TryGetValue("format", out var formatValue) ? formatValue : "json";
            if (format.Equals("json", StringComparison.OrdinalIgnoreCase))
            {
                return new Response(200, "application/json; charset=utf-8",
                    Encoding.UTF8.GetBytes(_core.BuildReportJson()));
            }

            var file = _core.WriteReportFile(format);
            return file is null
                ? Fail(500, "отчёт не записан")
                : Json(200, new { ok = true, file });
        }

        if (path.Equals("/api/rules", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                return Json(200, new
                {
                    ok = true,
                    enabled = _core.Settings.EnabledRules.Count == 0
                        ? new JsonArray((JsonNode?)JsonValue.Create("all"))
                        : new JsonArray(_core.Settings.EnabledRules.Select(node => (JsonNode?)JsonValue.Create(node)!).ToArray()),
                    thresholds = JsonSerializer.SerializeToNode(_core.Settings.Thresholds)
                });
            }

            if (method == "POST")
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                if (parsed.Value!["enabled"] is JsonArray enabled)
                {
                    _core.Settings.EnabledRules = enabled
                        .Select(node => node?.GetValue<string>() ?? string.Empty)
                        .Where(text => text.Length > 0)
                        .ToList();
                }

                if (parsed.Value!["thresholds"] is JsonObject thresholds)
                {
                    foreach (var pair in thresholds)
                    {
                        if (pair.Value is JsonValue number
                            && (number.TryGetValue<double>(out var parsedDouble)
                                || double.TryParse(number.ToString(), out parsedDouble)))
                        {
                            _core.Settings.Thresholds[pair.Key] = parsedDouble;
                        }
                    }
                }

                _core.Settings.Save();
                return Json(200, new { ok = true });
            }

            return Fail(405, "Нужен GET или POST");
        }

        if (path.Equals("/api/settings", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                return Json(200, new
                {
                    ok = true,
                    root = _core.EffectiveRoot,
                    cell = _core.Settings.Cell,
                    port = Port,
                    token = _core.Settings.Token,
                    watch = _core.Settings.Watch,
                    thresholds = JsonSerializer.SerializeToNode(_core.Settings.Thresholds),
                    device = JsonSerializer.SerializeToNode(_core.Settings.Device),
                    recentRoots = _core.Settings.RecentRoots
                });
            }

            if (method == "POST")
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                var settings = _core.Settings;
                var root = GetString(parsed.Value!, "root");
                if (root.Length > 0 && !root.Equals(settings.Root, StringComparison.OrdinalIgnoreCase))
                {
                    _core.SetRoot(root);
                }

                if (parsed.Value!["cell"] is JsonValue cellValue
                    && cellValue.TryGetValue<int>(out var cell)
                    && cell is >= 10 and <= 200)
                {
                    settings.Cell = cell;
                }

                if (parsed.Value!["watch"] is JsonValue watchValue && watchValue.TryGetValue<bool>(out var watch))
                {
                    settings.Watch = watch;
                }

                if (parsed.Value!["token"] is JsonValue tokenValue && tokenValue.TryGetValue<string>(out var token))
                {
                    settings.Token = token;
                }

                if (parsed.Value!["thresholds"] is JsonObject thresholds)
                {
                    foreach (var pair in thresholds)
                    {
                        if (pair.Value is JsonValue number
                            && double.TryParse(number.ToString(), out var parsedDouble))
                        {
                            settings.Thresholds[pair.Key] = parsedDouble;
                        }
                    }
                }

                settings.Save();
                _core.ReloadCatalog();
                return Json(200, new { ok = true });
            }

            return Fail(405, "Нужен GET или POST");
        }

        if (path.Equals("/api/events", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var since = 0L;
            if (query.TryGetValue("since", out var raw) && long.TryParse(raw, out var parsedSince))
            {
                since = parsedSince;
            }

            var events = _core.Events.Since(since);
            var list = new JsonArray();
            foreach (var entry in events)
            {
                list.Add(new JsonObject
                {
                    ["id"] = entry.Id,
                    ["ts"] = entry.Ts,
                    ["type"] = entry.Type,
                    ["text"] = entry.Text
                });
            }

            return Json(200, new { ok = true, last = _core.Events.LastId, events = list });
        }

        if (path.Equals("/api/fix-all", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var confirm = false;
            if (!string.IsNullOrWhiteSpace(body))
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                confirm = parsed.Value!["confirm"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value;
            }

            var suggestions = _core.BuildAllSuggestions();
            var applied = 0;
            if (confirm)
            {
                foreach (var suggestion in suggestions)
                {
                    var result = _core.ApplyFix(suggestion.WidgetId, new[] { suggestion.Suggestion.RuleId });
                    if (result.Ok)
                    {
                        applied++;
                    }
                }
            }

            return Json(200, new
            {
                ok = true,
                applied,
                suggestions = suggestions.Count
            });
        }

        if (path.Equals("/api/webview/state", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            Views.WebView2Panel? previewPanel = null;
            var measurePanel = (_core.MeasureHost as InspectorMeasureHost)?.Panel;

            // Свойства COM читаются только из UI-потока, иначе вечно null.
            var (pReady, pUrl, pError) = ReadPanel(previewPanel);
            var (mReady, mUrl, mError) = ReadPanel(measurePanel);

            return Json(200, new
            {
                ok = true,
                preview = new { ready = pReady, url = pUrl, error = pError },
                measure = new { ready = mReady, url = mUrl, error = mError }
            });
        }

        if (path.Equals("/api/shot", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/render", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var mode = query.TryGetValue("mode", out var modeValue) ? modeValue : "preview";
            var host = mode.Equals("measure", StringComparison.OrdinalIgnoreCase)
                ? (_core.MeasureHost ?? _core.HarnessHost)
                : _core.HarnessHost;

            if (host is null)
            {
                return Fail(503, "окно программы не открыто");
            }

            byte[] png;
            try
            {
                png = Avalonia.Threading.Dispatcher.UIThread
                    .InvokeAsync(async () => await host.CapturePreviewPngAsync())
                    .GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                return Fail(500, "снимок не получился: " + ex.Message);
            }

            if (png.Length == 0)
            {
                return Fail(503, "снимок пуст (WebView2 ещё не готов)");
            }

            var width = ReadPngDimension(png, 16);
            var height = ReadPngDimension(png, 20);

            var fileName = query.TryGetValue("file", out var fileValue)
                ? Path.GetFileName(fileValue.Trim())
                : string.Empty;
            if (fileName.Length == 0)
            {
                return new Response(200, "image/png", png);
            }

            try
            {
                var dir = Path.Combine(AppPaths.ScansRoot(), "shots");
                Directory.CreateDirectory(dir);
                var full = Path.Combine(dir, fileName);
                File.WriteAllBytes(full, png);
                return Json(200, new
                {
                    ok = true,
                    mode,
                    file = full,
                    bytes = png.Length,
                    w = width,
                    h = height
                });
            }
            catch (Exception ex)
            {
                return Fail(500, "не удалось сохранить снимок: " + ex.Message);
            }
        }

        return Fail(404, "неизвестный путь: " + path);
    }

    private Response WidgetRoute(
        string method,
        string path,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        var rest = path["/api/widgets/".Length..];
        var separator = rest.IndexOf('/');
        var idPart = separator >= 0 ? rest[..separator] : rest;
        var action = separator >= 0 ? rest[(separator + 1)..] : string.Empty;

        var id = Unescape(idPart);
        if (query.TryGetValue("path", out var pathValue) && pathValue.Length > 0)
        {
            id = pathValue;
        }

        var widget = _core.Catalog.Find(id);
        if (widget is null)
        {
            return Fail(404, "виджет не найден: " + id);
        }

        if (action.Equals("issues", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            return Json(200, new { ok = true, widget = widget.Id, issues = IssuesJson(widget.Id) });
        }

        if (action.Equals("fix", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var parsed = ParseBody(body);
            if (parsed.Error.Length > 0)
            {
                return Fail(400, parsed.Error);
            }

            string[] rules;
            if (parsed.Value!["rules"] is JsonArray array)
            {
                rules = array.Select(node => node?.GetValue<string>() ?? string.Empty)
                    .Where(text => text.Length > 0)
                    .ToArray();
            }
            else
            {
                rules = _core.LastResultOf(widget.Id)?.Issues
                    .Select(issue => issue.RuleId)
                    .Distinct()
                    .ToArray() ?? Array.Empty<string>();
            }

            var confirm = parsed.Value!["confirm"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value;

            // Без confirm — только предложение, ничего не пишем.
            var suggestion = _core.BuildSuggestion(widget.Id, rules.FirstOrDefault() ?? string.Empty);
            if (!confirm)
            {
                return Json(200, new
                {
                    ok = true,
                    applied = false,
                    suggestion = suggestion?.PreviewPatch
                });
            }

            var result = _core.ApplyFix(widget.Id, rules);
            return result.Ok
                ? Json(200, new { ok = true, applied = true, message = result.Message })
                : Fail(500, result.Message);
        }

        if (action.Equals("revert", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var result = _core.RevertFix(widget.Id);
            return result.Ok
                ? Json(200, new { ok = true, reverted = true, message = result.Message })
                : Fail(500, result.Message);
        }

        if (action.Equals("preview.png", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            try
            {
                var png = _core.HarnessHost?.CapturePreviewPngAsync().GetAwaiter().GetResult();
                return png is null
                    ? Fail(503, "превью недоступно")
                    : new Response(200, "image/png", png);
            }
            catch (Exception ex)
            {
                return Fail(500, ex.Message);
            }
        }

        if (action.Length > 0)
        {
            return Fail(404, "неизвестный путь: " + path);
        }

        if (method != "GET")
        {
            return Fail(405, "Нужен GET");
        }

        var widgetJson = new JsonObject
        {
            ["id"] = widget.Id,
            ["name"] = widget.Meta.Name,
            ["path"] = widget.Path,
            ["folder"] = widget.Folder,
            ["category"] = widget.Meta.Category,
            ["status"] = widget.Meta.Status,
            ["sizes"] = widget.Meta.Sizes?.DeepClone(),
            ["demo"] = widget.Meta.Demo?.DeepClone(),
            ["params"] = widget.Meta.Params?.DeepClone()
        };

        var cases = new JsonArray();
        foreach (var previewCase in _core.Catalog.Cases(widget, _core.Settings.Cell))
        {
            cases.Add(new JsonObject
            {
                ["id"] = previewCase.Id,
                ["device"] = previewCase.Device,
                ["w"] = previewCase.Size.PxW,
                ["h"] = previewCase.Size.PxH,
                ["cells"] = previewCase.Size.CellsLabel,
                ["query"] = previewCase.Query,
                ["props"] = previewCase.Props?.DeepClone()
            });
        }

        return Json(200, new
        {
            ok = true,
            widget = widgetJson,
            cases,
            issues = IssuesJson(widget.Id)
        });
    }

    private JsonArray IssuesJson(string widgetId)
    {
        var array = new JsonArray();
        var result = _core.LastResultOf(widgetId);
        if (result is null)
        {
            return array;
        }

        foreach (var issue in result.Issues)
        {
            array.Add(IssueJson(issue));
        }

        return array;
    }

    private static JsonObject IssueJson(Issue issue)
    {
        var metrics = new JsonObject();
        foreach (var pair in issue.Metrics)
        {
            metrics[pair.Key] = pair.Value;
        }

        return new JsonObject
        {
            ["ruleId"] = issue.RuleId,
            ["severity"] = SeverityText.Of(issue.Severity),
            ["title"] = issue.Title,
            ["detail"] = issue.Detail,
            ["metrics"] = metrics,
            ["evidence"] = issue.Evidence
        };
    }

    private static JsonObject? JobJson(ScanJob? job)
    {
        if (job is null)
        {
            return null;
        }

        return new JsonObject
        {
            ["id"] = job.Id,
            ["state"] = job.State,
            ["root"] = job.Root,
            ["widgets"] = job.Widgets,
            ["totalCells"] = job.TotalCells,
            ["doneCells"] = job.DoneCells,
            ["error"] = job.Error,
            ["startedAt"] = job.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"),
            ["reportFile"] = job.ReportFile,
            ["gridPng"] = job.GridPng
        };
    }

    private (int Issues, int High) VerdictOf(string widgetId)
    {
        var result = _core.LastResultOf(widgetId);
        if (result is null)
        {
            return (0, 0);
        }

        return (result.Issues.Count, result.Issues.Count(issue => issue.Severity == Severity.High));
    }

    // ---------- служебное ----------

    private static string WebDir() =>
        Path.Combine(AppContext.BaseDirectory, "web", "inspector");

    private static (bool Ready, string? Url, string? Error) ReadPanel(Views.WebView2Panel? panel)
    {
        if (panel is null)
        {
            return (false, null, null);
        }

        try
        {
            return Avalonia.Threading.Dispatcher.UIThread
                .InvokeAsync(() => (panel.IsReady, panel.CurrentUrl, panel.LastError))
                .GetAwaiter().GetResult();
        }
        catch
        {
            return (false, null, "не удалось прочитать состояние");
        }
    }

    private static int ReadPngDimension(byte[] png, int offset)
    {
        if (png.Length < offset + 4)
        {
            return 0;
        }

        return (png[offset] << 24) | (png[offset + 1] << 16) | (png[offset + 2] << 8) | png[offset + 3];
    }

    private static (JsonObject? Value, string Error) ParseBody(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, "нужно JSON-тело");
        }

        try
        {
            return JsonNode.Parse(body) is JsonObject obj
                ? (obj, string.Empty)
                : (null, "нужен JSON-объект");
        }
        catch (JsonException ex)
        {
            return (null, "некорректный JSON: " + ex.Message);
        }
    }

    private static string GetString(JsonObject root, string name) =>
        root.TryGetPropertyValue(name, out var node)
        && node is JsonValue value
        && value.TryGetValue<string>(out var text)
            ? text
            : string.Empty;

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            var key = separator >= 0 ? part[..separator] : part;
            var value = separator >= 0 ? part[(separator + 1)..] : string.Empty;
            result[Unescape(key)] = Unescape(value.Replace('+', ' '));
        }

        return result;
    }

    private static string Unescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }

    private static Response Json(int status, object payload) =>
        new(status, "application/json; charset=utf-8",
            JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions));

    private static Response Fail(int status, string message) =>
        Json(status, new { ok = false, error = message });

    private static async Task WriteResponseAsync(NetworkStream stream, Response response)
    {
        var header = $"HTTP/1.1 {response.Status} {StatusText(response.Status)}\r\n" +
                     $"Content-Type: {response.ContentType}\r\n" +
                     "Access-Control-Allow-Origin: *\r\n" +
                     "Access-Control-Allow-Methods: GET, POST, PUT, DELETE, OPTIONS\r\n" +
                     "Access-Control-Allow-Headers: Content-Type, X-Sia-Token\r\n" +
                     "Cache-Control: no-store\r\n" +
                     "X-Content-Type-Options: nosniff\r\n" +
                     (string.IsNullOrWhiteSpace(response.Cookie) ? "" : $"Set-Cookie: {response.Cookie}\r\n") +
                     (string.IsNullOrWhiteSpace(response.Location) ? "" : $"Location: {response.Location}\r\n") +
                     $"Content-Length: {response.Body.Length}\r\n" +
                     "Connection: close\r\n\r\n";

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        if (response.Body.Length > 0)
        {
            await stream.WriteAsync(response.Body);
        }

        await stream.FlushAsync();
    }

    private static string StatusText(int status) => status switch
    {
        200 => "OK",
        202 => "Accepted",
        204 => "No Content",
        302 => "Found",
        400 => "Bad Request",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        409 => "Conflict",
        500 => "Internal Server Error",
        503 => "Service Unavailable",
        _ => "Error"
    };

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

    private sealed record Response(int Status, string ContentType, byte[] Body)
    {
        public string? Cookie { get; init; }

        public string? Location { get; init; }
    }
}
