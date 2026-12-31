/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hmi;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>
/// Локальный виджетный сервис SiaPLC-AiStudio на 127.0.0.1: каталог, панели,
/// состояние, команды, события и лицензии. Порт — из конфига, при занятости соседний.
/// </summary>
public sealed class WidgetBoxServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Dictionary<string, string> WebFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/widgets.js"] = "widgets.js",
        ["/widget-runtime.js"] = "widget-runtime.js",
        ["/theme.css"] = "theme.css",
        ["/panel.html"] = "panel-runtime.html",
        ["/panel-runtime.js"] = "panel-runtime.js",
        ["/panel.css"] = "panel.css",
        ["/demo.html"] = "demo.html",
        ["/i18n.js"] = "i18n.js",
        ["/lang/current.js"] = "lang/current.js",
        ["/lang/ru.json"] = "lang/ru.json",
        ["/lang/en.json"] = "lang/en.json",
        ["/lang/zh.json"] = "lang/zh.json",
        ["/flags/ru.png"] = "flags/ru.png",
        ["/flags/en.png"] = "flags/en.png",
        ["/flags/zh.png"] = "flags/zh.png",
        ["/color-presets/qubit-11.json"] = "color-presets/qubit-11.json",
        ["/color-presets/luma-1.json"] = "color-presets/luma-1.json",
        ["/color-presets/vectra-9.json"] = "color-presets/vectra-9.json",
        ["/color-presets/kiber-7.json"] = "color-presets/kiber-7.json",
    };

    private const string DefaultDemoJson = """
        {
          "title": "Температура и ожидание",
          "layout": "row",
          "height": 360,
          "columns": 2,
          "items": [
            { "path": "Индикаторы Приборы/Температура (крупная)" },
            { "path": "Текст и данные/Текст (плашка)", "params": { "orientation": "vertical" } }
          ]
        }
        """;

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".md"] = "text/markdown; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2"
    };

    private static readonly Regex WidgetIdPattern = new("^[a-zA-Z0-9_.-]{1,128}$", RegexOptions.Compiled);

    // Один клиент на приложение: через него шлюз ходит к HMI и hardware.
    // Таймаут задаётся на запрос: прошивка идёт минутами, остальные вызовы — быстро.
    private static readonly HttpClient ProxyClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly WidgetBoxHost _host;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private int _requestCount;

    public WidgetBoxServer(WidgetBoxHost host)
    {
        _host = host;
    }

    public int Port { get; private set; }

    public bool Started { get; private set; }

    public string Error { get; private set; } = string.Empty;

    public string BaseUrl => Started ? $"http://127.0.0.1:{Port}" : string.Empty;

    public int Requests => _requestCount;

    public string LastRequest { get; private set; } = string.Empty;

    public void Start()
    {
        try
        {
            _listener = Bind(_host.Config.Port);
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Started = true;
            StudioApi.Port = Port;
            StudioApi.Started = true;

            // Токен нужен внешним скриптам ещё до первого открытия HTML.
            _ = ApiToken.Value;
            _host.Paths.Log($"SiaPLC-AiStudio API: {BaseUrl} · widgets={_host.Library.Count}");
            _ = Task.Run(AcceptLoopAsync);
        }
        catch (Exception ex)
        {
            Started = false;
            StudioApi.Started = false;
            Error = ex.Message;
            _host.Paths.Log($"API не запустился: {ex.Message}");
        }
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
                var delegationHeader = string.Empty;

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
                    else if (name.Equals("X-Sia-Delegation", StringComparison.OrdinalIgnoreCase))
                    {
                        delegationHeader = value;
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
                var path = Unescape(uri.AbsolutePath);
                if (path.Length > 1 && path.EndsWith('/'))
                {
                    path = path.TrimEnd('/');
                }

                var query = ParseQuery(uri.Query);
                var response = await DispatchAsync(method, path, query, body, uri.Query, cookie, tokenHeader, delegationHeader);
                await WriteResponseAsync(stream, response);
            }
        }
        catch (Exception ex)
        {
            // клиент отвалился — это нормально для WebView2 при перезагрузке;
            // всё остальное пишем в журнал, иначе ошибка выглядит как «соединение закрыто»
            if (ex is not IOException and not SocketException and not OperationCanceledException
                and not ObjectDisposedException)
            {
                _host.Paths.Log("API: " + ex.GetType().Name + ": " + ex.Message);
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

    private async Task<Response> DispatchAsync(
        string method,
        string path,
        IReadOnlyDictionary<string, string> query,
        string body,
        string rawQuery,
        string cookie,
        string tokenHeader,
        string delegationHeader)
    {
        if (method == "OPTIONS")
        {
            return new Response(204, "application/json; charset=utf-8", Array.Empty<byte>());
        }

        // Список живых JSON и их текст для вкладки «JSON» в панели: тот же контракт, что у платы.
        if (path.Equals("/api/templates", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            var templatesCase = query.TryGetValue("case", out var templatesCaseValue) && templatesCaseValue.Trim().Length > 0
                ? templatesCaseValue.Trim()
                : ResolveDefaultCase();
            return JsonWeb(200, ExternalJsonService.TemplatesIndex(templatesCase));
        }

        if (path.Equals("/api/template", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            var templateCase = query.TryGetValue("case", out var templateCaseValue) && templateCaseValue.Trim().Length > 0
                ? templateCaseValue.Trim()
                : ResolveDefaultCase();
            var templateName = query.TryGetValue("file", out var templateNameValue) ? templateNameValue.Trim() : string.Empty;
            var templateText = ExternalJsonService.ReadText(templateCase, templateName);
            if (templateText is null)
            {
                return JsonWeb(404, new JsonObject
                {
                    ["ok"] = false,
                    ["error"] = "Файл не найден в LittleFS: " + ExternalJsonService.BoardPath(templateName),
                    ["path"] = ExternalJsonService.BoardPath(templateName),
                    ["name"] = templateName
                });
            }

            return new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(templateText));
        }
        // Живые JSON проекта (программы/группы/очередь/настройки) — для контрольной вкладки «JSON».
        // Набор у каждого проекта свой: у «Автоклава» два файла, у «Ёлки» — только настройки.
        if (path.StartsWith("/api/external-json", StringComparison.OrdinalIgnoreCase))
        {
            var jsonCase = query.TryGetValue("case", out var jsonCaseValue) ? jsonCaseValue.Trim() : string.Empty;
            if (jsonCase.Length == 0)
            {
                jsonCase = ResolveDefaultCase();
            }

            if (path.Equals("/api/external-json/status", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                return JsonWeb(200, ExternalJsonService.Status(jsonCase));
            }

            if (path.Equals("/api/external-json/raw", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var fileName = query.TryGetValue("file", out var fileNameValue) ? fileNameValue.Trim() : string.Empty;
                var text = ExternalJsonService.ReadText(jsonCase, fileName);
                return text is null
                    ? Fail(404, "нет файла: " + fileName)
                    : new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(text));
            }
        }

        // Тестовое подтверждение ИИ: отдельный временный допуск вместо человеческого
        // токена. Пишет только test-approvals.json, answers.json не меняет.
        if (path.Equals("/api/test-approval/answer", StringComparison.OrdinalIgnoreCase)
            && method == "POST")
        {
            if (delegationHeader.Length == 0)
            {
                return Fail(403, "нужен заголовок X-Sia-Delegation");
            }

            var parsedTest = ParseBody(body);
            if (parsedTest.Value is null)
            {
                return Fail(400, parsedTest.Error);
            }

            var testCase = GetString(parsedTest.Value, "case");
            var testQuestion = GetString(parsedTest.Value, "questionId");
            var testAnswer = GetString(parsedTest.Value, "answer");
            var testProject = ProjectRegistry.Get(testCase);
            if (testProject is null)
            {
                return Fail(404, "проект не найден: " + (testCase.Length == 0 ? "не указан" : testCase));
            }

            var approvalResult = TestApprovalService.Approve(
                CaseRepository.Load(testProject.Id), delegationHeader, testQuestion, testAnswer);
            return approvalResult.Ok
                ? Json(200, new
                {
                    ok = true,
                    testOnly = true,
                    caseId = testProject.Id,
                    questionId = testQuestion
                })
                : Fail(403, approvalResult.Error);
        }

        // Читаем всё без токена, меняем — только с локальным ключом.
        // Страницы Studio получают ключ в cookie при загрузке HTML.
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

        // Оформление студии: шрифт и масштаб. GET — прочитать, POST — задать.
        // Читает кто угодно, меняет только с локальным токеном (проверка выше).
        if (path.Equals("/api/settings", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                var ui = SiaPLC.FbdMini.Services.UiSettingsStore.Current;
                return JsonWeb(200, new JsonObject
                {
                    ["ok"] = true,
                    ["font_size"] = ui.FontSize,
                    ["zoom"] = ui.Zoom,
                    ["theme"] = Avalonia.Application.Current?.RequestedThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? "dark" : "light",
                    ["theme_id"] = SiaPLC.FbdMini.Services.ThemeManager.Current.Id,
                    ["language"] = SiaPLC.FbdMini.Services.Loc.Language,
                    ["path"] = Path.Combine(AppContext.BaseDirectory, "ui.json"),
                    ["hint"] = "POST {\"font_size\":20,\"zoom\":1.0}; шрифт 14…40, масштаб 0.8…1.4"
                });
            }

            if (method == "POST")
            {
                var parsed = ParseBody(body);
                if (parsed.Value is null)
                {
                    return Fail(400, parsed.Error);
                }

                double? font = null;
                double? zoom = null;
                if (parsed.Value["font_size"] is JsonValue fontValue && fontValue.TryGetValue<double>(out var fontNumber))
                {
                    font = fontNumber;
                }
                if (parsed.Value["zoom"] is JsonValue zoomValue && zoomValue.TryGetValue<double>(out var zoomNumber))
                {
                    zoom = zoomNumber;
                }
                if (font is null && zoom is null)
                {
                    return Fail(400, "укажите font_size или zoom");
                }

                // Настройки читает и пишет UI-поток: окно применяет их сразу, без перезапуска.
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    SiaPLC.FbdMini.Services.UiSettingsStore.Update(state =>
                    {
                        if (font is not null)
                        {
                            state.FontSize = Math.Clamp(font.Value, 14, 40);
                        }
                        if (zoom is not null)
                        {
                            state.Zoom = Math.Clamp(Math.Round(zoom.Value, 2), 0.8, 1.4);
                        }
                    });
                });

                var applied = SiaPLC.FbdMini.Services.UiSettingsStore.Current;
                return JsonWeb(200, new JsonObject
                {
                    ["ok"] = true,
                    ["font_size"] = applied.FontSize,
                    ["zoom"] = applied.Zoom
                });
            }
        }

        // Показать окно: программа живёт в трее, ярлык и вторая копия просят именно это.
        if (path.Equals("/api/window", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(App.ShowMainWindow);
            return JsonWeb(200, new JsonObject { ["ok"] = true, ["shown"] = true });
        }

        // Тестовый допуск ИИ: управление только с локальным токеном студии.
        if (path.Equals("/api/test-delegation", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                var listCase = query.TryGetValue("case", out var listValue) ? listValue.Trim() : string.Empty;
                var list = TestDelegationService.Shared.List(listCase.Length == 0 ? null : listCase)
                    .Select(x => new
                    {
                        id = x.Id,
                        project = x.Project,
                        subject = x.Subject,
                        createdAt = x.CreatedAt,
                        expiresAt = x.ExpiresAt,
                        permissions = x.Permissions,
                        allowSafety = x.AllowSafety,
                        revoked = x.Revoked,
                        active = TestDelegationService.Shared.IsActive(x)
                    })
                    .ToArray();
                return Json(200, new { ok = true, delegations = list });
            }

            if (method == "POST")
            {
                var parsedDelegation = ParseBody(body);
                if (parsedDelegation.Value is null)
                {
                    return Fail(400, parsedDelegation.Error);
                }

                var delegationCase = GetString(parsedDelegation.Value, "case");
                var delegationProject = ProjectRegistry.Get(delegationCase);
                if (delegationProject is null)
                {
                    return Fail(404, "проект не найден: " + (delegationCase.Length == 0 ? "не указан" : delegationCase));
                }

                var subject = GetString(parsedDelegation.Value, "subject");
                var hours = 2;
                if (parsedDelegation.Value["hours"] is JsonValue hoursValue
                    && hoursValue.TryGetValue<int>(out var parsedHours))
                {
                    hours = parsedHours;
                }
                var flash = parsedDelegation.Value["flash"] is JsonValue flashValue
                            && flashValue.TryGetValue<bool>(out var parsedFlash) && parsedFlash;
                var safety = parsedDelegation.Value["safety"] is JsonValue safetyValue
                             && safetyValue.TryGetValue<bool>(out var parsedSafety) && parsedSafety;
                var (record, token) = TestDelegationService.Shared.Create(
                    delegationProject.Id, subject, hours, flash, safety);
                return Json(200, new
                {
                    ok = true,
                    id = record.Id,
                    token,
                    project = record.Project,
                    expiresAt = record.ExpiresAt,
                    permissions = record.Permissions
                });
            }

            if (method == "DELETE")
            {
                var id = query.TryGetValue("id", out var idValue) ? idValue.Trim() : string.Empty;
                var delegationCase = query.TryGetValue("case", out var caseValue) ? caseValue.Trim() : string.Empty;
                var revoked = TestDelegationService.Shared.Revoke(
                    id, delegationCase.Length == 0 ? null : delegationCase);
                return revoked ? Json(200, new { ok = true, id }) : Fail(404, "допуск не найден");
            }

            return Fail(405, "Нужен GET, POST или DELETE");
        }

        // Сцена демонстрации — данные в web, без пересборки.
        if (path.Equals("/api/demo", StringComparison.OrdinalIgnoreCase))
        {
            var file = Path.Combine(_host.Paths.WebDir, "demo.json");
            if (method == "GET")
            {
                if (!File.Exists(file))
                {
                    return new Response(200, "application/json; charset=utf-8",
                        Encoding.UTF8.GetBytes(DefaultDemoJson));
                }

                return new Response(200, "application/json; charset=utf-8", File.ReadAllBytes(file));
            }

            if (method is "POST" or "PUT")
            {
                try
                {
                    JsonNode.Parse(body);
                    Directory.CreateDirectory(_host.Paths.WebDir);
                    File.WriteAllText(file, body, WidgetPaths.Utf8NoBom);
                    return Json(200, new { ok = true, file });
                }
                catch (JsonException ex)
                {
                    return Fail(400, "Некорректный JSON сцены: " + ex.Message);
                }
                catch (Exception ex)
                {
                    return Fail(500, "Не удалось сохранить сцену: " + ex.Message);
                }
            }

            return Fail(405, "Нужен GET или POST");
        }

        // Паспорт файла панели: что и куда сохраняется (для подписи в редакторе).
        if (path.Equals("/api/panel-editor/info", StringComparison.OrdinalIgnoreCase))
        {
            var infoCase = query.TryGetValue("case", out var infoValue) ? infoValue.Trim() : string.Empty;
            if (infoCase.Length == 0)
            {
                infoCase = ResolveDefaultCase();
            }
            var infoProject = ProjectRegistry.Get(infoCase);
            if (infoProject is null)
            {
                return Fail(404, "проект не найден: " + (infoCase.Length == 0 ? "не указан" : infoCase));
            }

            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var infoFile = Path.Combine(infoProject.Directory, "panel.json");
            var infoExists = File.Exists(infoFile);
            var infoDevice = "ESP32-S3";
            try
            {
                var irFile = Path.Combine(infoProject.Directory, "project.ir.json");
                if (File.Exists(irFile))
                {
                    var ir = JsonNode.Parse(File.ReadAllText(irFile, Encoding.UTF8));
                    var boardName = ir?["board"]?["name"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(boardName))
                    {
                        infoDevice = boardName;
                    }
                }
            }
            catch
            {
                // имя платы необязательно: оставляем стандартное
            }

            return Json(200, new
            {
                ok = true,
                caseId = infoProject.Id,
                name = infoProject.Title,
                device = infoDevice,
                file = infoFile,
                relative = Path.Combine(ProjectRegistry.ProjectsRoot, infoProject.Id, "panel.json"),
                exists = infoExists,
                savedAt = infoExists ? File.GetLastWriteTime(infoFile).ToString("HH:mm:ss") : string.Empty
            });
        }

        // Панель редактора: <ProjectsRoot>\<case>\panel.json — формат sia-panel/2.
        if (path.Equals("/api/panel-editor", StringComparison.OrdinalIgnoreCase))
        {
            var caseId = query.TryGetValue("case", out var caseValue) ? caseValue.Trim() : string.Empty;
            if (caseId.Length == 0 && method == "GET")
            {
                // Только чтение: запись без явного case не должна угадывать проект.
                caseId = ResolveDefaultCase();
            }
            var project = ProjectRegistry.Get(caseId);
            if (project is null)
            {
                return Fail(404, "проект не найден: " + (caseId.Length == 0 ? "не указан" : caseId));
            }

            var file = Path.Combine(project.Directory, "panel.json");
            if (method == "GET")
            {
                if (!File.Exists(file))
                {
                    return Json(200, new JsonObject
                    {
                        ["format"] = "sia-panel/2",
                        ["name"] = project.Title
                    });
                }

                return new Response(200, "application/json; charset=utf-8", File.ReadAllBytes(file));
            }

            if (method is "POST" or "PUT")
            {
                try
                {
                    if (JsonNode.Parse(body) is not JsonObject)
                    {
                        return Fail(400, "Ожидается JSON-объект панели");
                    }

                    if (File.Exists(file))
                    {
                        File.Copy(file, file + ".bak", overwrite: true);
                    }

                    var temp = file + ".tmp";
                    File.WriteAllText(temp, body, WidgetPaths.Utf8NoBom);
                    File.Move(temp, file, overwrite: true);
                    return Json(200, new
                    {
                        ok = true,
                        file,
                        relative = Path.Combine(ProjectRegistry.ProjectsRoot, project.Id, "panel.json"),
                        savedAt = DateTime.Now.ToString("HH:mm:ss")
                    });
                }
                catch (JsonException ex)
                {
                    return Fail(400, "Некорректный JSON панели: " + ex.Message);
                }
                catch (Exception ex)
                {
                    return Fail(500, "Не удалось сохранить панель: " + ex.Message);
                }
            }

            return Fail(405, "Нужен GET или POST");
        }

        // Один внешний порт: HMI и hardware идут через этот же шлюз.
        if (path.StartsWith("/hmi", StringComparison.OrdinalIgnoreCase))
        {
            // Старый HMI открывают как /hmi: без слэша относительные operator.css
            // и operator.js уходят в корень и страница висит на «Загрузка…».
            if (path is "/hmi" or "/hmi/")
            {
                return new Response(302, "text/html; charset=utf-8", Array.Empty<byte>())
                {
                    Location = "/hmi/panel.html"
                };
            }

            // Редактор интерфейса: данные берутся из HMI-симулятора студии,
            // отдельный HMI-сервер для предпросмотра больше не обязателен.
            var hmiCase = query.TryGetValue("case", out var hmiCaseValue) ? hmiCaseValue.Trim() : string.Empty;
            // Прямой заход в редактор/HMI без ?case= (например, из закладки):
            // без проекта отдавали 503 на каждый опрос. Подставляем последний
            // изменённый проект — это безопасный READ-дефолт для предпросмотра.
            if (hmiCase.Length == 0)
            {
                hmiCase = ResolveDefaultCase();
            }
            // Живые JSON проекта для демо-сервера: те же файлы, что уходят в LittleFS платы.
            if (path.StartsWith("/hmi/data/", StringComparison.OrdinalIgnoreCase) && method == "GET")
            {
                var dataName = path["/hmi/data/".Length..];
                var dataText = ExternalJsonService.ReadText(hmiCase, dataName);
                return dataText is null
                    ? Fail(404, "нет файла: " + dataName)
                    : new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(dataText));
            }
            if (hmiCase.Length > 0)
            {
                if (path.Equals("/hmi/api/state", StringComparison.OrdinalIgnoreCase) && method == "GET")
                {
                    // Обычный путь — HMI-вкладка уже опубликовала состояние.
                    // Если редактор интерфейса открыт без HMI-вкладки, поднимаем
                    // симулятор проекта лениво: иначе страница получает 503 и
                    // засыпает консоль ошибками (реальный баг из отчёта).
                    var bridgeState = HmiPreviewBridge.State(hmiCase);
                    if (bridgeState is null)
                    {
                        bridgeState = EnsureEditorHmiState(hmiCase);
                    }
                    if (bridgeState is not null)
                    {
                        // Живые программы/группы/очередь из файла проекта — для виджета programs_board.
                        var programsFile = ExternalJsonService.ReadJson(hmiCase, "programs.json");
                        if (programsFile is not null)
                        {
                            bridgeState["programsData"] = new JsonObject
                            {
                                ["programs"] = programsFile["programs"]?.DeepClone() ?? new JsonArray(),
                                ["purgeProfiles"] = programsFile["purgeProfiles"]?.DeepClone() ?? new JsonArray(),
                                ["groups"] = programsFile["groups"]?.DeepClone() ?? new JsonArray(),
                                ["queue"] = programsFile["queue"]?.DeepClone() ?? new JsonArray(),
                                ["queueEnabled"] = programsFile["queueEnabled"]?.DeepClone() ?? true,
                                ["fields"] = programsFile["fields"]?.DeepClone() ?? new JsonArray()
                            };
                        }
                    }
                    return bridgeState is null
                        ? Json(200, EmptyHmiState())
                        : Json(200, bridgeState);
                }

                if (path.Equals("/hmi/operator.json", StringComparison.OrdinalIgnoreCase) && method == "GET")
                {
                    var bridgeUi = HmiPreviewBridge.Ui(hmiCase);
                    if (string.IsNullOrWhiteSpace(bridgeUi))
                    {
                        var hmiProject = ProjectRegistry.Get(hmiCase);
                        var operatorFile = hmiProject is null
                            ? string.Empty
                            : Path.Combine(hmiProject.Directory, "hmi", "operator.json");
                        if (operatorFile.Length > 0 && File.Exists(operatorFile))
                        {
                            bridgeUi = File.ReadAllText(operatorFile, Encoding.UTF8);
                        }
                    }

                    return string.IsNullOrWhiteSpace(bridgeUi)
                        ? new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes("{}"))
                        : new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(bridgeUi));
                }

                if (path.Equals("/hmi/api/programs/save", StringComparison.OrdinalIgnoreCase) && method == "POST")
                {
                    var parsedPrograms = ParseBody(body);
                    if (parsedPrograms.Value is not JsonObject programsPatch)
                    {
                        return Fail(400, "Нужен объект JSON: programs/groups/queue");
                    }

                    var saveResult = ExternalJsonService.SaveProgramsPatch(hmiCase, programsPatch);
                    return saveResult.Ok
                        ? Json(200, new { ok = true, message = saveResult.Message, clamped = saveResult.Clamped })
                        : Fail(400, saveResult.Message);
                }
                if (path.Equals("/hmi/api/command", StringComparison.OrdinalIgnoreCase) && method == "POST")
                {
                    var parsedCommand = ParseBody(body);
                    if (parsedCommand.Value is null)
                    {
                        return Fail(400, parsedCommand.Error);
                    }

                    // Настройки формы живут в device-settings.json: сохраняем в файл проекта,
                    // чтобы вкладка «JSON» показывала те же цифры, что и форма.
                    if (parsedCommand.Value["action"]?.GetValue<string>() == "settings.save"
                        && parsedCommand.Value["values"] is JsonObject postedSettings)
                    {
                        ExternalJsonService.UpdateSettingValues(hmiCase, postedSettings);
                    }

                    var commandResult = HmiPreviewBridge.Command(hmiCase, parsedCommand.Value);
                    if (commandResult is null)
                    {
                        EnsureEditorHmiState(hmiCase);
                        commandResult = HmiPreviewBridge.Command(hmiCase, parsedCommand.Value);
                    }
                    if (commandResult is null)
                    {
                        // Предпросмотр без симулятора: отвечаем 200, чтобы fetch не
                        // считал это сетевым сбоем; команда просто не применяется.
                        return Json(200, new
                        {
                            ok = false,
                            message = "Предпросмотр: команда недоступна"
                        });
                    }

                    var bodyNode = JsonSerializer.SerializeToNode(commandResult.Body);
                    var message = bodyNode?["message"]?.GetValue<string>()
                                  ?? bodyNode?["error"]?.GetValue<string>()
                                  ?? string.Empty;
                    return commandResult.Status == 200
                        ? Json(200, new
                        {
                            ok = true,
                            message,
                            state = HmiPreviewBridge.State(hmiCase)
                        })
                        : Fail(commandResult.Status, message.Length == 0 ? "Команда отклонена" : message);
                }
            }

            if (StudioApi.HmiPort <= 0)
            {
                return Fail(503, "HMI-сервер не запущен");
            }

            return await ProxyAsync(
                method,
                "http://127.0.0.1:" + StudioApi.HmiPort + path + rawQuery,
                body,
                setCookie: true);
        }

        if (path.Equals("/api/board/state", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/board/command", StringComparison.OrdinalIgnoreCase))
        {
            // Редактор интерфейса: тумблер «Плата» читает состояние и шлёт
            // команды прямо на ESP (через студию), чтобы первая страница
            // совпадала с устройством, а не показывала demo-симулятор.
            var boardHost = query.TryGetValue("host", out var hostValue) ? hostValue.Trim() : string.Empty;
            if (boardHost.Length == 0)
            {
                return Fail(400, "не указан host платы");
            }
            if (!boardHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !boardHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                boardHost = "http://" + boardHost;
            }
            if (!Uri.TryCreate(boardHost.TrimEnd('/') + "/", UriKind.Absolute, out var boardBase))
            {
                return Fail(400, "некорректный host платы");
            }

            var isCommand = path.EndsWith("/command", StringComparison.OrdinalIgnoreCase);
            if (isCommand ? method != "POST" : method != "GET")
            {
                return Fail(405, isCommand ? "Нужен POST" : "Нужен GET");
            }

            try
            {
                var target = new Uri(boardBase, isCommand ? "api/command" : "api/state");
                using var request = new HttpRequestMessage(new HttpMethod(method), target);
                if (isCommand)
                {
                    request.Content = new StringContent(body ?? "{}", Encoding.UTF8, "application/json");
                }
                using var response = await ProxyClient.SendAsync(request, _cts.Token);
                var payload = await response.Content.ReadAsByteArrayAsync(_cts.Token);
                var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/json";
                return new Response((int)response.StatusCode, contentType, payload);
            }
            catch (Exception ex)
            {
                return Fail(502, "плата недоступна: " + ex.Message);
            }
        }

        if (path.StartsWith("/api/hardware", StringComparison.OrdinalIgnoreCase))
        {
            if (StudioApi.HardwarePort <= 0)
            {
                return Fail(503, "Hardware API не запущен");
            }

            return await ProxyAsync(
                method,
                "http://127.0.0.1:" + StudioApi.HardwarePort + path + rawQuery,
                body,
                setCookie: false);
        }

        if (WebFiles.TryGetValue(path, out var webFile))
        {
            return method == "GET" ? WebFile(webFile) : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/web/js-errors/report", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }
            var report = ParseBody(body);
            if (report.Value is null)
            {
                return Fail(400, report.Error);
            }
            var kind = report.Value["type"]?.GetValue<string>() ?? "js";
            var text = report.Value["text"]?.GetValue<string>() ?? "ошибка без текста";
            WebDiagnostics.Report("editor:" + kind, text);
            return Json(200, new { ok = true });
        }

        if (path.Equals("/api/web/js-errors", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, WebDiagnostics.Snapshot())
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new
                {
                    ok = true,
                    app = "SiaPLC-AiStudio-Widgets",
                    api = "1.0",
                    schema = 2,
                    version = Version(),
                    url = BaseUrl,
                    widgets = _host.Library.Count,
                    categories = _host.Library.Categories.Count,
                    panels = _host.Panels.Count,
                    events = _host.Events.Count,
                    requests = Requests,
                    lastRequest = LastRequest,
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
                    app = "SiaPLC-AiStudio-Widgets",
                    apiVersion = "1.0",
                    schemaVersion = 2,
                    assemblyVersion = Version(),
                    widgets = _host.Library.Count,
                    categories = _host.Library.Categories.Count
                })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/catalog", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            // Для ИИ-сборщика: список утверждённых паспортов стандарта 2.0
            // (?all=1 — весь каталог, включая черновики). Дерево категорий — рядом.
            var includeAll = query.TryGetValue("all", out var allValue) && allValue != "0";
            var approved = new JsonArray();

            foreach (var entry in _host.Library.All)
            {
                var document = _host.Library.LoadWidget(entry.Path);
                if (document?.Root is not JsonObject root)
                {
                    continue;
                }

                if (!includeAll
                    && (document.Status != "approved" || document.Standard != WidgetStandard.Current))
                {
                    continue;
                }

                approved.Add(new JsonObject
                {
                    ["path"] = document.Path,
                    ["id"] = document.Id,
                    ["name"] = document.Name,
                    ["category"] = document.Category,
                    ["standard"] = document.Standard,
                    ["status"] = document.Status,
                    ["stale"] = document.Stale,
                    ["sizes"] = root["sizes"]?.DeepClone(),
                    ["minSize"] = root["minSize"]?.DeepClone(),
                    ["phoneRows"] = root["phoneRows"]?.GetValue<int>() ?? 1,
                    ["params"] = root["params"]?.DeepClone(),
                    ["bindings"] = root["bindings"]?.DeepClone(),
                    ["events"] = root["events"]?.DeepClone()
                });
            }

            return Json(200, new
            {
                ok = true,
                standard = WidgetStandard.Current,
                count = approved.Count,
                widgets = approved,
                categories = _host.Library.CatalogJson()
            });
        }

        // Витринный кадр всего главного окна Studio (не только WebView-предпросмотра).
        if (path.Equals("/api/showcase-shot", StringComparison.OrdinalIgnoreCase))
        {
            if (method is not ("GET" or "POST"))
                return Fail(405, "Нужен GET или POST");
            var showcase = PreviewBridge.ShowcaseShot;
            if (showcase is null)
                return Fail(503, "окно программы не открыто");
            try
            {
                var json = await Task.Run(() => showcase(query));
                return new Response(200, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
            }
            catch (Exception ex)
            {
                return Fail(500, "витринный снимок не получился: " + ex.Message);
            }
        }

        // Снимки предпросмотра: то же окно, что «Телефон / Планшет».
        if (path.Equals("/api/geometry", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var geometry = PreviewBridge.GeometryJson;
            if (geometry is null)
            {
                return Fail(503, "окно программы не открыто");
            }

            try
            {
                return new Response(200, "application/json; charset=utf-8",
                    Encoding.UTF8.GetBytes(await geometry()));
            }
            catch (Exception ex)
            {
                return Fail(500, "геометрия не прочиталась: " + ex.Message);
            }
        }

        if (path.Equals("/api/render", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var capture = PreviewBridge.Capture;
            if (capture is null)
            {
                return Fail(503, "окно программы не открыто");
            }

            try
            {
                return new Response(200, "image/png", await capture(null));
            }
            catch (Exception ex)
            {
                return Fail(500, "снимок не получился: " + ex.Message);
            }
        }

        if (path.Equals("/api/shot", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var capture = PreviewBridge.Capture;
            if (capture is null)
            {
                return Fail(503, "окно программы не открыто");
            }

            var device = query.TryGetValue("device", out var deviceValue) ? deviceValue : null;
            byte[] png;
            try
            {
                png = await capture(device);
            }
            catch (Exception ex)
            {
                return Fail(400, "снимок не получился: " + ex.Message);
            }

            // Без file — отдаём PNG, с file — кладём рядом с данными и отдаём путь.
            var fileName = query.TryGetValue("file", out var fileValue)
                ? Path.GetFileName(fileValue.Trim())
                : string.Empty;

            if (fileName.Length == 0)
            {
                return new Response(200, "image/png", png);
            }

            try
            {
                var dir = Path.Combine(AppPaths.LocalDataRoot(), "shots");
                Directory.CreateDirectory(dir);
                var full = Path.Combine(dir, fileName);
                await File.WriteAllBytesAsync(full, png);
                return Json(200, new
                {
                    ok = true,
                    device = string.IsNullOrWhiteSpace(device) ? "current" : device,
                    file = full,
                    bytes = png.Length
                });
            }
            catch (Exception ex)
            {
                return Fail(500, "не удалось сохранить снимок: " + ex.Message);
            }
        }

        if (path.Equals("/api/preview", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var setDevice = PreviewBridge.SetDevice;
            if (setDevice is null)
            {
                return Fail(503, "окно программы не открыто");
            }

            var device = query.TryGetValue("device", out var proposed) ? proposed : "tablet";
            return await setDevice(device)
                ? Json(200, new { ok = true, device })
                : Fail(400, "device: phone или tablet");
        }
        if (path.Equals("/api/widgets", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new
                {
                    ok = true,
                    count = _host.Library.Count,
                    widgets = _host.Library.DescribeAll()
                })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/widget/schema", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET" ? Json(200, Schema()) : Fail(405, "Нужен GET");
        }

        // Мастерская записывает подобранные размеры в паспорт: sizes + minSize.
        if (path.Equals("/api/widget/size", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var widgetPath = query.TryGetValue("path", out var pathValue) ? pathValue : string.Empty;
            if (widgetPath.Length == 0 || widgetPath.Contains("..", StringComparison.Ordinal))
            {
                return Fail(400, "нужен корректный path виджета");
            }

            var folder = Path.Combine(
                _host.Paths.WidgetsDir,
                widgetPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
            var file = Path.Combine(folder, "widget.json");
            if (!File.Exists(file))
            {
                return Fail(404, "виджет не найден: " + widgetPath);
            }

            try
            {
                if (JsonNode.Parse(body) is not JsonObject payload)
                {
                    return Fail(400,
                        "тело: {\"tablet\":{w,h}, \"phone\":{w,h}, \"minSize\":{w,h}, \"phoneRows\":N, \"status\":\"ready\"}");
                }

                var document = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                    ?? throw new InvalidOperationException("widget.json — не объект");

                WidgetStandard.Normalize(document, widgetPath, folder);

                // sizes приходит как { tablet, phone }; старые ключи тоже принимаем.
                var tabletNode = payload["tablet"] as JsonObject;
                var phoneNode = payload["phone"] as JsonObject;
                if (tabletNode is not null || phoneNode is not null)
                {
                    var previous = document["sizes"] as JsonObject;
                    document["sizes"] = new JsonObject
                    {
                        ["tablet"] = tabletNode?.DeepClone() ?? previous?["tablet"]?.DeepClone(),
                        ["phone"] = phoneNode?.DeepClone() ?? previous?["phone"]?.DeepClone()
                    };
                    document["sizesVersion"] = 2;
                }
                else
                {
                    document["sizes"] = payload.DeepClone();
                    document["sizesVersion"] = 2;
                }

                if (payload["minSize"] is JsonObject min)
                {
                    document["minSize"] = new JsonObject
                    {
                        ["w"] = min["w"]?.GetValue<int>() ?? 1,
                        ["h"] = min["h"]?.GetValue<int>() ?? 1
                    };
                }

                if (payload["phoneRows"] is JsonValue rows && rows.TryGetValue<int>(out var rowCount))
                {
                    document["phoneRows"] = rowCount;
                }

                var status = payload["status"]?.GetValue<string>() ?? string.Empty;
                if (status.Length > 0 && status != "approved")
                {
                    document["status"] = status == "ready" ? "verified" : status;
                }

                // Смысловые параметры и оформление — из инспектора Мастерской.
                if (payload["params"] is JsonObject incoming)
                {
                    if (document["params"] is not JsonObject target)
                    {
                        target = new JsonObject();
                        document["params"] = target;
                    }

                    foreach (var pair in incoming)
                    {
                        target[pair.Key] = pair.Value?.DeepClone();
                    }
                }

                if (payload["standard"] is JsonValue standardValue
                    && standardValue.TryGetValue<string>(out var standard)
                    && standard.Length > 0)
                {
                    document["standard"] = standard;
                }

                WidgetStandard.CleanForDisk(document);

                File.WriteAllText(
                    file,
                    document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                    WidgetPaths.Utf8NoBom);

                _host.Library.Invalidate(widgetPath);

                return Json(200, new
                {
                    ok = true,
                    file,
                    sizes = document["sizes"],
                    minSize = document["minSize"],
                    phoneRows = document["phoneRows"],
                    status = document["status"],
                    standard = document["standard"],
                    parameters = document["params"]
                });
            }
            catch (Exception ex)
            {
                return Fail(500, "размеры не записались: " + ex.Message);
            }
        }

        // Приёмка виджета человеком: status=approved + отпечаток вёрстки.
        if (path.Equals("/api/widget/approve", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var approvePath = query.TryGetValue("path", out var approveValue) ? approveValue : string.Empty;
            if (approvePath.Length == 0 || approvePath.Contains("..", StringComparison.Ordinal))
            {
                return Fail(400, "нужен корректный path виджета");
            }

            var approveFolder = Path.Combine(
                _host.Paths.WidgetsDir,
                approvePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
            var approveFile = Path.Combine(approveFolder, "widget.json");
            if (!File.Exists(approveFile))
            {
                return Fail(404, "виджет не найден: " + approvePath);
            }

            try
            {
                var auditOk = true;
                if (!string.IsNullOrWhiteSpace(body)
                    && JsonNode.Parse(body) is JsonObject payload
                    && payload["auditOk"] is JsonValue auditValue
                    && auditValue.TryGetValue<bool>(out var passed))
                {
                    auditOk = passed;
                }

                if (!auditOk)
                {
                    return Fail(400, "авто-проверка не пройдена — утверждать нельзя");
                }

                var document = JsonNode.Parse(File.ReadAllText(approveFile)) as JsonObject
                    ?? throw new InvalidOperationException("widget.json — не объект");

                WidgetStandard.Normalize(document, approvePath, approveFolder);
                document["standard"] = WidgetStandard.Current;
                document["status"] = "approved";
                document["approvedHash"] = WidgetStandard.Hash(approveFolder, document);
                document["approvedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                WidgetStandard.CleanForDisk(document);

                File.WriteAllText(
                    approveFile,
                    document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                    WidgetPaths.Utf8NoBom);

                _host.Library.Invalidate(approvePath);

                return Json(200, new
                {
                    ok = true,
                    status = "approved",
                    standard = document["standard"],
                    approvedHash = document["approvedHash"],
                    approvedAt = document["approvedAt"]
                });
            }
            catch (Exception ex)
            {
                return Fail(500, "утверждение не записалось: " + ex.Message);
            }
        }

        if (path.Equals("/api/widget", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var widgetPath = query.TryGetValue("path", out var value) ? value : string.Empty;
            var document = _host.Library.LoadWidget(widgetPath);
            if (document is null)
            {
                return Fail(404, "виджет не найден: " + widgetPath);
            }

            return new Response(
                200,
                "application/json; charset=utf-8",
                Encoding.UTF8.GetBytes(document.Root?.ToJsonString(JsonOptions) ?? document.PrettyJson));
        }

        if (path.Equals("/api/panels", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? Json(200, new { ok = true, panels = _host.Panels.List() })
                : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/panel/active", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            var active = _host.Panels.Active();
            return active is null
                ? Json(200, new { ok = true, active = false })
                : Json(200, new { ok = true, active = true, panel = active });
        }

        // Сцена: страницы, блоки и их клетки. Дизайнер читает через GET, пишет через POST.
        if (path.Equals("/api/scene", StringComparison.OrdinalIgnoreCase))
        {
            return Scene(method, query, body);
        }

        if (path.Equals("/api/panel/activate", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var id = query.TryGetValue("id", out var value) ? value : string.Empty;
            return _host.Panels.Activate(id)
                ? Json(200, new { ok = true, id, active = true })
                : Fail(404, "панель не найдена: " + id);
        }

        if (path.Equals("/api/panel", StringComparison.OrdinalIgnoreCase))
        {
            return Panel(method, query, body);
        }

        if (path.Equals("/api/state", StringComparison.OrdinalIgnoreCase))
        {
            if (method == "GET")
            {
                var snapshot = _host.State.Snapshot();
                return Json(200, new
                {
                    ok = true,
                    version = snapshot.Version,
                    updated = snapshot.Updated,
                    values = snapshot.Values
                });
            }

            if (method == "POST")
            {
                var parsed = ParseBody(body);
                if (parsed.Error.Length > 0)
                {
                    return Fail(400, parsed.Error);
                }

                var values = parsed.Value!["values"] as JsonObject ?? parsed.Value!;
                var snapshot = _host.State.Set(values);
                return Json(200, new
                {
                    ok = true,
                    version = snapshot.Version,
                    updated = snapshot.Updated,
                    values = snapshot.Values
                });
            }

            return Fail(405, "Нужен GET или POST");
        }

        if (path.Equals("/api/state/reset", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "POST")
            {
                return Fail(405, "Нужен POST");
            }

            var snapshot = _host.State.Reset();
            return Json(200, new
            {
                ok = true,
                version = snapshot.Version,
                updated = snapshot.Updated,
                values = snapshot.Values
            });
        }

        if (path.Equals("/api/command", StringComparison.OrdinalIgnoreCase))
        {
            return method == "POST"
                ? await CommandAsync(body)
                : Fail(405, "Нужен POST");
        }

        if (path.Equals("/api/event", StringComparison.OrdinalIgnoreCase))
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

            var root = parsed.Value!;
            var widget = GetString(root, "widget");
            var name = GetString(root, "event");
            if (name.Length == 0)
            {
                name = GetString(root, "name");
            }

            var id = _host.Events.Add("event", widget, name, root["payload"]);
            return Json(200, new { ok = true, id });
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

            return Json(200, new
            {
                ok = true,
                last = _host.Events.LastId,
                events = _host.Events.Since(since)
            });
        }

        if (path.Equals("/api/license", StringComparison.OrdinalIgnoreCase))
        {
            return License(method, query, body);
        }

        if (path.StartsWith("/panel-editor/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/panel-editor", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? PanelEditorFile(path)
                : Fail(405, "Нужен GET");
        }

        if (path.StartsWith("/kits/", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET" ? KitFile(path[6..]) : Fail(405, "Нужен GET");
        }

        // ── HTML-страницы программ и цифрового чертежа (WebView2) ──────────
        if (path.Equals("/api/programs/state", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET" ? ProgramsState() : Fail(405, "Нужен GET");
        }

        if (path.Equals("/api/programs/approve", StringComparison.OrdinalIgnoreCase))
        {
            return method == "POST" ? ProgramsApprove(body) : Fail(405, "Нужен POST");
        }

        if (path.Equals("/api/programs/save", StringComparison.OrdinalIgnoreCase))
        {
            return method == "POST" ? ProgramsSave(body) : Fail(405, "Нужен POST");
        }

        if (path.Equals("/api/programs/cancel", StringComparison.OrdinalIgnoreCase))
        {
            return method == "POST" ? ProgramsCancel(body) : Fail(405, "Нужен POST");
        }

        if (path.Equals("/api/ir-blocks/layout", StringComparison.OrdinalIgnoreCase))
        {
            return method is "GET" or "POST"
                ? IrBlocksLayout(method, query, body)
                : Fail(405, "Нужен GET или POST");
        }
        if (path.Equals("/api/ir-blocks/data.js", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET" ? IrBlocksData(query) : Fail(405, "Нужен GET");
        }

        if (path.StartsWith("/programs/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/programs", StringComparison.OrdinalIgnoreCase))
        {
            return method == "GET"
                ? AssetFile("programs", path, "/programs/", "programs.html")
                : Fail(405, "Нужен GET");
        }

        if (path.StartsWith("/ir-blocks/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/ir-blocks", StringComparison.OrdinalIgnoreCase))
        {
            if (method != "GET")
            {
                return Fail(405, "Нужен GET");
            }

            // Страница чертежа сохраняет раскладку POST-ом: выдаём ей локальный токен cookie.
            var asset = AssetFile("ir-blocks", path, "/ir-blocks/", "index.html");
            return asset with { Cookie = ApiToken.SetCookie };
        }

        return Fail(404, "неизвестный путь: " + path);
    }

    /// <summary>
    /// Сцена панели в формате v2: страница — блоки с клетками. Старые строки (rows)
    /// переводятся на месте: ширина блока = 6 / число виджетов в строке.
    /// </summary>
    private Response Scene(
        string method,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        var id = query.TryGetValue("id", out var value) ? value : string.Empty;
        if (id.Length == 0)
        {
            id = _host.Panels.ActiveId();
        }

        var panel = id.Length == 0 ? null : _host.Panels.Get(id);
        if (panel is null)
        {
            return Fail(404, "панель не найдена: " + id);
        }

        if (method == "GET")
        {
            return Json(200, SceneJson(panel));
        }

        if (method != "POST")
        {
            return Fail(405, "Нужен GET или POST");
        }

        var parsed = ParseBody(body);
        if (parsed.Error.Length > 0)
        {
            return Fail(400, parsed.Error);
        }

        if (parsed.Value!["pages"] is not JsonArray pages)
        {
            return Fail(400, "тело: {\"pages\":[{id,title,blocks:[{path,w,h}]}]}");
        }

        var scene = panel["scene"] as JsonObject ?? new JsonObject();
        var stored = new JsonArray();
        foreach (var node in pages)
        {
            if (node is not JsonObject page)
            {
                continue;
            }

            var blocks = new JsonArray();
            if (page["blocks"] is JsonArray source)
            {
                foreach (var blockNode in source)
                {
                    if (blockNode is not JsonObject block)
                    {
                        continue;
                    }

                    var path = block["path"]?.GetValue<string>() ?? string.Empty;
                    if (path.Length == 0)
                    {
                        continue;
                    }

                    var tw = Clamp(ReadInt(block["tw"], 0), 0, 12);
                    var storedBlock = new JsonObject
                    {
                        ["path"] = path,
                        ["params"] = block["params"]?.DeepClone(),
                        ["bindings"] = block["bindings"]?.DeepClone(),
                        ["w"] = Clamp(ReadInt(block["w"], 6), 1, 6),
                        ["h"] = Clamp(ReadInt(block["h"], 2), 1, 24)
                    };
                    if (tw > 0)
                    {
                        // Ширина планшета своя: паспорт может мерить её иначе, чем 2× телефон.
                        storedBlock["tw"] = tw;
                    }

                    var th = Clamp(ReadInt(block["th"], 0), 0, 24);
                    if (th > 0)
                    {
                        // Высота планшета независима от высоты телефона.
                        storedBlock["th"] = th;
                    }

                    blocks.Add(storedBlock);
                }
            }

            stored.Add(new JsonObject
            {
                ["id"] = page["id"]?.GetValue<string>() ?? "page",
                ["title"] = page["title"]?.GetValue<string>() ?? string.Empty,
                ["blocks"] = blocks
            });
        }

        scene["version"] = 2;
        scene["pages"] = stored;
        scene.Remove("rows");
        panel["scene"] = scene;

        var result = _host.Panels.Save(panel);
        return result.Ok
            ? Json(200, SceneJson(panel))
            : Fail(400, result.Error);
    }

    /// <summary>Панель → сцена v2 с паспортами виджетов (размеры, статус, предел).</summary>
    private JsonObject SceneJson(JsonObject panel)
    {
        var id = panel["id"]?.GetValue<string>() ?? string.Empty;
        var scene = panel["scene"] as JsonObject ?? new JsonObject();
        var pages = new JsonArray();

        if (scene["pages"] is JsonArray source)
        {
            foreach (var node in source)
            {
                if (node is JsonObject page)
                {
                    pages.Add(ScenePage(page, id));
                }
            }
        }
        else if (scene["rows"] is JsonArray rows)
        {
            // Старая сцена без страниц: одна страница, строки становятся блоками.
            pages.Add(ScenePage(new JsonObject
            {
                ["id"] = "status",
                ["title"] = "Состояние",
                ["rows"] = rows.DeepClone()
            }, id));
        }
        else if (scene["items"] is JsonArray items)
        {
            var flat = new JsonArray();
            AddBlocksFromItems(flat, items);
            pages.Add(new JsonObject
            {
                ["id"] = "status",
                ["title"] = "Состояние",
                ["blocks"] = flat
            });
        }

        return new JsonObject
        {
            ["ok"] = true,
            ["id"] = id,
            ["title"] = panel["title"]?.GetValue<string>() ?? id,
            ["version"] = 2,
            ["menu"] = scene["menu"]?.DeepClone(),
            ["pages"] = pages
        };
    }

    private JsonObject ScenePage(JsonObject page, string panelId)
    {
        var blocks = new JsonArray();

        if (page["blocks"] is JsonArray stored)
        {
            foreach (var node in stored)
            {
                if (node is JsonObject block)
                {
                    blocks.Add(DescribeBlock(block, panelId));
                }
            }
        }
        else if (page["rows"] is JsonArray rows)
        {
            foreach (var node in rows)
            {
                if (node is JsonObject row && row["items"] is JsonArray items)
                {
                    AddBlocksFromItems(blocks, items);
                }
            }
        }

        return new JsonObject
        {
            ["id"] = page["id"]?.GetValue<string>() ?? "page",
            ["title"] = page["title"]?.GetValue<string>() ?? string.Empty,
            ["blocks"] = blocks
        };
    }

    /// <summary>Строка старой сцены → блоки: ширина делит 6 колонок телефона.</summary>
    private void AddBlocksFromItems(JsonArray target, JsonArray items)
    {
        var count = Math.Max(1, items.Count);
        var width = Math.Max(1, (int)Math.Round(6.0 / count));

        foreach (var node in items)
        {
            if (node is not JsonObject item)
            {
                continue;
            }

            var block = new JsonObject
            {
                ["path"] = item["path"]?.GetValue<string>() ?? string.Empty,
                ["params"] = item["params"]?.DeepClone(),
                ["bindings"] = item["bindings"]?.DeepClone(),
                ["w"] = width
            };
            target.Add(DescribeBlock(block, string.Empty));
        }
    }

    private JsonObject DescribeBlock(JsonObject block, string panelId)
    {
        _ = panelId;
        var path = block["path"]?.GetValue<string>() ?? string.Empty;
        var document = path.Length == 0 ? null : _host.Library.LoadWidget(path);
        var root = document?.Root;
        var sizes = root?["sizes"] as JsonObject;
        var phone = sizes?["phone"] as JsonObject;
        var tablet = sizes?["tablet"] as JsonObject;

        var phoneW = Clamp(ReadInt(phone?["w"], 6), 1, 6);
        var phoneH = Clamp(ReadInt(phone?["h"], 2), 1, 24);
        var tabletW = Clamp(ReadInt(tablet?["w"], 0), 0, 12);
        var tabletH = Clamp(ReadInt(tablet?["h"], 0), 0, 24);
        var width = Clamp(ReadInt(block["w"], phoneW), 1, 6);
        var height = Clamp(ReadInt(block["h"], phoneH), 1, 24);
        var wide = Clamp(ReadInt(block["tw"], tabletW > 0 ? tabletW : width * 2), 1, 12);
        var tall = Clamp(ReadInt(block["th"], tabletH > 0 ? tabletH : height), 1, 24);

        return new JsonObject
        {
            ["path"] = path,
            ["id"] = document?.Id ?? string.Empty,
            ["name"] = document?.Name ?? path,
            ["category"] = document?.Category ?? string.Empty,
            ["params"] = block["params"]?.DeepClone(),
            ["bindings"] = block["bindings"]?.DeepClone(),
            ["w"] = width,
            ["tw"] = wide,
            ["h"] = height,
            ["th"] = tall,
            ["geometry"] = new JsonObject
            {
                ["phone"] = new JsonObject { ["w"] = width, ["h"] = height },
                ["tablet"] = new JsonObject { ["w"] = wide, ["h"] = tall }
            },
            ["status"] = root?["status"]?.GetValue<string>() ?? "draft",
            ["phoneRows"] = root?["phoneRows"]?.GetValue<int>() ?? 1,
            ["minSize"] = root?["minSize"]?.DeepClone(),
            ["sizes"] = new JsonObject
            {
                ["tablet"] = new JsonObject
                {
                    ["w"] = Clamp(ReadInt(tablet?["w"], width * 2), 1, 12),
                    ["h"] = Clamp(ReadInt(tablet?["h"], height), 1, 24)
                },
                ["phone"] = new JsonObject { ["w"] = phoneW, ["h"] = phoneH }
            },
            ["missing"] = document is null
        };
    }

    private static int ReadInt(JsonNode? node, int fallback)
    {
        if (node is null)
        {
            return fallback;
        }

        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            // значение пришло дробью или строкой — читаем мягко
        }

        try
        {
            return (int)Math.Round(node.GetValue<double>());
        }
        catch
        {
            // не число
        }

        return int.TryParse(node.ToString(), out var parsed) ? parsed : fallback;
    }

    private static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

    private Response Panel(
        string method,
        IReadOnlyDictionary<string, string> query,
        string body)
    {
        var id = query.TryGetValue("id", out var value) ? value : string.Empty;

        if (method == "GET")
        {
            var panel = _host.Panels.Get(id);
            return panel is null ? Fail(404, "панель не найдена: " + id) : Json(200, panel);
        }

        if (method == "POST")
        {
            var parsed = ParseBody(body);
            if (parsed.Error.Length > 0)
            {
                return Fail(400, parsed.Error);
            }

            var result = _host.Panels.Save(parsed.Value!);
            return result.Ok
                ? Json(200, new { ok = true, id = result.Id })
                : Fail(400, result.Error);
        }

        if (method == "DELETE")
        {
            return _host.Panels.Delete(id)
                ? Json(200, new { ok = true, id })
                : Fail(404, "панель не найдена: " + id);
        }

        return Fail(405, "Нужен GET, POST или DELETE");
    }

    private async Task<Response> CommandAsync(string body)
    {
        var parsed = ParseBody(body);
        if (parsed.Error.Length > 0)
        {
            return Fail(400, parsed.Error);
        }

        var root = parsed.Value!;
        var command = GetString(root, "command");
        if (command.Length == 0)
        {
            command = GetString(root, "action");
        }

        if (command.Length == 0)
        {
            return Fail(400, "нужно поле command или action");
        }

        var widget = GetString(root, "widget");
        var payload = root["params"] ?? root["payload"];
        var id = _host.Events.Add("command", widget, command, payload);

        var forwarded = false;
        var forwardStatus = 0;
        var forwardError = string.Empty;
        if (_host.Config.ForwardCommands && !string.IsNullOrWhiteSpace(_host.Config.CoreApi))
        {
            var forwardedResult = await ForwardAsync(root);
            forwarded = forwardedResult.Ok;
            forwardStatus = forwardedResult.Status;
            forwardError = forwardedResult.Error;
        }

        return Json(200, new
        {
            ok = true,
            id,
            command,
            widget,
            forwarded,
            forwardStatus,
            forwardError
        });
    }

    private async Task<(bool Ok, int Status, string Error)> ForwardAsync(JsonObject command)
    {
        try
        {
            var baseUrl = _host.Config.CoreApi.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? _host.Config.CoreApi
                : "http://" + _host.Config.CoreApi;
            var url = baseUrl.TrimEnd('/') + "/" + _host.Config.CoreCommandPath.TrimStart('/');
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1200) };
            using var content = new StringContent(
                command.ToJsonString(JsonOptions), Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(url, content, _cts.Token);
            return (response.IsSuccessStatusCode, (int)response.StatusCode,
                response.IsSuccessStatusCode ? string.Empty : "HTTP " + (int)response.StatusCode);
        }
        catch (Exception ex)
        {
            return (false, 0, ex.Message);
        }
    }

    private Response License(string method, IReadOnlyDictionary<string, string> query, string body)
    {
        if (method == "GET")
        {
            var declared = new JsonArray();
            foreach (var entry in _host.Library.All)
            {
                var document = _host.Library.LoadWidget(entry.Path);
                if (document is null)
                {
                    continue;
                }

                declared.Add(new JsonObject
                {
                    ["widget"] = document.Id,
                    ["path"] = document.Path,
                    ["license"] = document.License,
                    ["version"] = document.Version
                });
            }

            return Json(200, new
            {
                ok = true,
                activated = _host.Licenses.All(),
                declared
            });
        }

        if (method == "POST")
        {
            var parsed = ParseBody(body);
            if (parsed.Error.Length > 0)
            {
                return Fail(400, parsed.Error);
            }

            var root = parsed.Value!;
            var widget = GetString(root, "widget");
            if (!WidgetIdPattern.IsMatch(widget))
            {
                return Fail(400, "widget: нужен id виджета");
            }

            var license = GetString(root, "license");
            var key = GetString(root, "key");
            _host.Licenses.Set(widget, license, key);
            return Json(200, new { ok = true, widget, license });
        }

        if (method == "DELETE")
        {
            var widget = query.TryGetValue("widget", out var value) ? value : string.Empty;
            return _host.Licenses.Delete(widget)
                ? Json(200, new { ok = true, widget })
                : Fail(404, "лицензия не найдена: " + widget);
        }

        return Fail(405, "Нужен GET, POST или DELETE");
    }

    private Response KitFile(string relative)
    {
        var normalized = WidgetLibrary.Normalize(relative);
        if (normalized.Length == 0
            || normalized.Contains("..", StringComparison.Ordinal)
            || normalized.Contains(':', StringComparison.Ordinal)
            || Path.IsPathRooted(normalized))
        {
            return Fail(404, "нет файла");
        }

        var root = Path.GetFullPath(_host.Paths.WidgetsDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(
            Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return Fail(404, "нет файла: " + relative);
        }

        try
        {
            var contentType = ContentTypes.TryGetValue(Path.GetExtension(candidate), out var type)
                ? type
                : "application/octet-stream";
            var bytes = File.ReadAllBytes(candidate);
            if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                && (normalized.Equals("widget.html", StringComparison.OrdinalIgnoreCase)
                    || normalized.EndsWith("/widget.html", StringComparison.OrdinalIgnoreCase)))
            {
                bytes = InjectWidgetRuntime(bytes);
            }

            var response = new Response(200, contentType, bytes);
            return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                ? response with { Cookie = ApiToken.SetCookie }
                : response;
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    /// <summary>Добавляет мост state/command в страницу кита, не меняя сами киты.</summary>
    private static byte[] InjectWidgetRuntime(byte[] bytes)
    {
        var html = Encoding.UTF8.GetString(bytes);
        if (html.Contains("/widget-runtime.js", StringComparison.OrdinalIgnoreCase))
        {
            return bytes;
        }

        // Схема цвета — до первой отрисовки. Иначе кадр красится белым холстом,
        // и в углах карточки на миг появляются белые треугольники (до загрузки theme.css).
        const string schemeTag =
            "<script>(function(){try{var t=localStorage.getItem('sia-theme');" +
            "document.documentElement.style.colorScheme=(t==='light'?'light':'dark');}catch(e){}})();</script>";
        var headAt = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        html = headAt >= 0 ? html.Insert(headAt, schemeTag) : schemeTag + html;

        const string tag = "<script src=\"/widget-runtime.js\"></script>";
        var at = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        html = at >= 0 ? html.Insert(at, tag) : html + tag;
        return Encoding.UTF8.GetBytes(html);
    }

    /// <summary>Статика редактора панели: web\panel-editor\** (без инъекций runtime).</summary>
    private Response PanelEditorFile(string path)
    {
        var prefixLength = "/panel-editor/".Length;
        var relative = path.Length > prefixLength ? path[prefixLength..] : "panel-editor.html";
        if (relative.Length == 0)
        {
            relative = "panel-editor.html";
        }

        relative = Uri.UnescapeDataString(relative).Replace('\\', '/');
        if (relative.Contains("..", StringComparison.Ordinal)
            || relative.Contains(':', StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
        {
            return Fail(404, "нет файла");
        }

        // Виджеты стандарта живут отдельно: <программа>\Standards\Widgets.
        // Редактор просит widgets/<id>/..., отдаём из эталонной папки.
        var root = relative.StartsWith("widgets/", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Standards", "Widgets"))
            : Path.GetFullPath(Path.Combine(_host.Paths.WebDir, "panel-editor"));
        if (relative.StartsWith("widgets/", StringComparison.OrdinalIgnoreCase))
        {
            relative = relative["widgets/".Length..];
        }

        root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(
            Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return Fail(404, "нет файла: " + relative);
        }

        try
        {
            var contentType = ContentTypes.TryGetValue(Path.GetExtension(candidate), out var type)
                ? type
                : "application/octet-stream";
            var bytes = File.ReadAllBytes(candidate);
            if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                bytes = InjectLocalization(bytes);
            }
            var response = new Response(200, contentType, bytes);
            return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                ? response with { Cookie = ApiToken.SetCookie }
                : response;
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    // ─────────── HTML-страницы «Программы» и «Цифровой чертёж» ───────────
    //
    // Обе страницы живут в WebView2 и берут данные из JSON через эти маршруты.
    // Все GET — без токена (страница получает cookie при загрузке HTML), любые
    // POST — только с локальным токеном (общая проверка в DispatchAsync выше).

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static Response JsonWeb(int status, object payload) =>
        new(status, "application/json; charset=utf-8",
            JsonSerializer.SerializeToUtf8Bytes(payload, WebJsonOptions));

    /// <summary>Статика web/&lt;folder&gt;/**: те же правила, что у panel-editor, но без спецпапки widgets.</summary>
    private Response AssetFile(string folder, string path, string prefix, string defaultFile)
    {
        var relative = path.Length > prefix.Length ? path[prefix.Length..] : defaultFile;
        if (relative.Length == 0)
        {
            relative = defaultFile;
        }

        relative = Uri.UnescapeDataString(relative).Replace('\\', '/');
        if (relative.Contains("..", StringComparison.Ordinal)
            || relative.Contains(':', StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
        {
            return Fail(404, "нет файла");
        }

        var root = Path.GetFullPath(Path.Combine(_host.Paths.WebDir, folder));
        root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(
            Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return Fail(404, "нет файла: " + relative);
        }

        try
        {
            var contentType = ContentTypes.TryGetValue(Path.GetExtension(candidate), out var type)
                ? type
                : "application/octet-stream";
            var bytes = File.ReadAllBytes(candidate);
            if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                bytes = InjectLocalization(bytes);
            }
            var response = new Response(200, contentType, bytes);
            return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                ? response with { Cookie = ApiToken.SetCookie }
                : response;
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    private Response ProgramsState()
    {
        try
        {
            return JsonWeb(200, ProgramsStatePayload());
        }
        catch (Exception ex)
        {
            return Fail(400, ex.Message);
        }
    }

    private object ProgramsStatePayload()
    {
        var service = new ProgramsDemoService();
        var projectId = App.Passports?.ProjectId ?? string.Empty;
        if (projectId.Length == 0)
        {
            throw new InvalidOperationException("проект не открыт: откройте проект в студии");
        }

        var kind = service.ResolveProjectKind();
        var templates = service.LoadAll()
            .Select(template => new
            {
                id = template.Id,
                version = template.Version,
                name = template.Name,
                level = template.Level,
                description = template.Description,
                bullets = template.Bullets,
                devices = template.Devices,
                devicesLabel = template.DevicesLabel,
                mode = template.Mode,
                queue = template.Queue,
                sourceFile = template.SourceFile,
                match = ProgramsDemoService.IsForProject(template, kind),
                fields = template.Fields,
                purgeProfiles = template.PurgeProfiles,
                settings = template.Settings,
                steps = template.Steps,
                programs = template.Programs,
                groups = template.Groups,
                queueExample = template.QueueExample
            })
            .ToArray();

        var choice = service.LoadChoice();
        var artifact = service.LoadArtifact();
        return new
        {
            ok = true,
            projectId,
            title = service.ResolveProjectTitle(),
            kind,
            kindLabel = kind.Length > 0 ? ProgramsDemoLabel.Device(kind) : "не определён",
            choiceFile = service.ChoiceFile(),
            templateId = choice.TemplateId,
            templateVersion = choice.TemplateVersion,
            approved = choice.Approved,
            status = artifact?["status"]?.GetValue<string>() ?? string.Empty,
            artifact,
            templates
        };
    }

    private Response ProgramsApprove(string body)
    {
        var parsed = ParseBody(body);
        if (parsed.Value is null)
        {
            return Fail(400, parsed.Error);
        }

        try
        {
            var templateId = GetString(parsed.Value, "templateId");
            var service = new ProgramsDemoService();
            var template = service.LoadAll().FirstOrDefault(item =>
                string.Equals(item.Id, templateId, StringComparison.OrdinalIgnoreCase));
            if (template is null)
            {
                return Fail(404, "шаблон не найден: " + templateId);
            }

            if (!service.SaveApproved(template))
            {
                return Fail(500, "не удалось записать programs.json");
            }

            return JsonWeb(200, ProgramsStatePayload());
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    private Response ProgramsSave(string body)
    {
        var parsed = ParseBody(body);
        if (parsed.Value is null)
        {
            return Fail(400, parsed.Error);
        }

        if (parsed.Value["artifact"] is not JsonObject artifact)
        {
            return Fail(400, "тело: {\"artifact\":{...},\"action\":\"save|approve\"}");
        }

        if (artifact["programs"] is not JsonArray { Count: > 0 })
        {
            return Fail(400, "нельзя сохранить набор без программ");
        }

        if (artifact["fields"] is not JsonArray { Count: > 0 })
        {
            return Fail(400, "нельзя сохранить набор без полей программы");
        }

        try
        {
            var service = new ProgramsDemoService();
            var approve = string.Equals(GetString(parsed.Value, "action"), "approve", StringComparison.OrdinalIgnoreCase);
            var saved = approve ? service.ApproveArtifact(artifact) : service.SaveEdited(artifact);
            if (!saved)
            {
                return Fail(500, "не удалось записать programs.json");
            }

            return JsonWeb(200, ProgramsStatePayload());
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    private Response ProgramsCancel(string body)
    {
        try
        {
            var parsed = ParseBody(body);
            var service = new ProgramsDemoService();
            var templateId = parsed.Value is null ? string.Empty : GetString(parsed.Value, "templateId");
            if (templateId.Length == 0)
            {
                templateId = service.LoadChoice().TemplateId;
            }

            if (templateId.Length == 0 || !service.CancelApproved(templateId))
            {
                return Fail(400, "нечего отменять: выбор шаблона не найден");
            }

            return JsonWeb(200, ProgramsStatePayload());
        }
        catch (Exception ex)
        {
            return Fail(500, ex.Message);
        }
    }

    /// <summary>
    /// Раскладка блоков «Цифрового чертежа» — отдельный файл проекта (drawing.layout.json),
    /// чтобы перетаскивание не трогало логику project.ir.json.
    /// </summary>
    private Response IrBlocksLayout(string method, IReadOnlyDictionary<string, string> query, string body)
    {
        var caseId = query.TryGetValue("case", out var requested) ? requested.Trim() : string.Empty;
        if (caseId.Length == 0)
        {
            caseId = App.Passports?.ProjectId ?? string.Empty;
        }

        if (caseId.Length == 0)
        {
            caseId = "autoclave";
        }

        string directory;
        try
        {
            directory = ProjectRegistry.EnsureProject(caseId);
        }
        catch (Exception ex)
        {
            return Fail(404, ex.Message);
        }

        var path = Path.Combine(directory, "drawing.layout.json");
        if (method == "GET")
        {
            if (!File.Exists(path))
            {
                return Json(200, new { format = "siaplc/drawing-layout/1", nodes = new JsonObject() });
            }

            try
            {
                return new Response(200, "application/json; charset=utf-8",
                    Encoding.UTF8.GetBytes(File.ReadAllText(path, Encoding.UTF8)));
            }
            catch (Exception ex)
            {
                return Fail(500, "drawing.layout.json не прочитан: " + ex.Message);
            }
        }

        JsonObject? parsed;
        try
        {
            parsed = JsonNode.Parse(body.Length == 0 ? "{}" : body) as JsonObject;
        }
        catch (Exception ex)
        {
            return Fail(400, "раскладка не JSON: " + ex.Message);
        }

        if (parsed is null)
        {
            return Fail(400, "нужен JSON-объект раскладки");
        }

        var nodes = new JsonObject();
        if (parsed["nodes"] is JsonObject source)
        {
            foreach (var pair in source)
            {
                if (pair.Value is not JsonObject position)
                {
                    continue;
                }

                var x = position["x"] is JsonValue xv && xv.TryGetValue<double>(out var xd) ? xd : double.NaN;
                var y = position["y"] is JsonValue yv && yv.TryGetValue<double>(out var yd) ? yd : double.NaN;
                if (double.IsNaN(x) || double.IsNaN(y) || Math.Abs(x) > 100000 || Math.Abs(y) > 100000)
                {
                    continue;
                }

                nodes[pair.Key] = new JsonObject { ["x"] = Math.Round(x, 1), ["y"] = Math.Round(y, 1) };
            }
        }

        var saved = new JsonObject
        {
            ["format"] = "siaplc/drawing-layout/1",
            ["project"] = caseId,
            ["savedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            ["nodes"] = nodes
        };

        try
        {
            File.WriteAllText(path, saved.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            return Fail(500, "раскладка не сохранена: " + ex.Message);
        }

        return Json(200, new { ok = true, nodes = nodes.Count, file = "drawing.layout.json" });
    }
    private Response IrBlocksData(IReadOnlyDictionary<string, string> query)
    {
        var caseId = query.TryGetValue("case", out var requested) ? requested.Trim() : string.Empty;
        if (caseId.Length == 0)
        {
            caseId = App.Passports?.ProjectId ?? string.Empty;
        }

        if (caseId.Length == 0)
        {
            caseId = "autoclave";
        }

        string directory;
        try
        {
            directory = ProjectRegistry.EnsureProject(caseId);
        }
        catch (Exception ex)
        {
            return Fail(404, ex.Message);
        }

        var irPath = Path.Combine(directory, "project.ir.json");
        if (!File.Exists(irPath))
        {
            return Fail(404, "нет project.ir.json у проекта " + caseId);
        }

        JsonObject? ir;
        try
        {
            ir = JsonNode.Parse(File.ReadAllText(irPath)) as JsonObject;
        }
        catch (Exception ex)
        {
            return Fail(500, "project.ir.json не разобран: " + ex.Message);
        }

        if (ir is null)
        {
            return Fail(500, "project.ir.json не JSON-объект");
        }

        var title = caseId;
        try
        {
            var requirements = Path.Combine(directory, "requirements.json");
            if (File.Exists(requirements)
                && JsonNode.Parse(File.ReadAllText(requirements)) is JsonObject root
                && root["title"] is JsonValue titleValue
                && titleValue.TryGetValue<string>(out var titleText)
                && titleText.Trim().Length > 0)
            {
                title = titleText.Trim();
            }
        }
        catch
        {
            // название не критично
        }

        var passports = new JsonObject();
        foreach (var passport in App.Passports.Catalog.Hardware.Values
                     .Concat(App.Passports.Catalog.Logic.Values))
        {
            passports[passport.Id] = new JsonObject
            {
                ["name"] = passport.Name,
                ["kind"] = passport.Kind,
                ["category"] = passport.Category,
                ["scope"] = passport.Scope,
                ["human"] = passport.Human is null
                    ? null
                    : new JsonObject
                    {
                        ["icon"] = passport.Human.Icon,
                        ["problem"] = passport.Human.Problem,
                        ["how"] = passport.Human.How,
                        ["tip"] = passport.Human.Tip
                    },
                ["inputs"] = new JsonArray(passport.Inputs
                    .Select(port => (JsonNode)new JsonObject { ["id"] = port.Id, ["type"] = port.Type })
                    .ToArray()),
                ["outputs"] = new JsonArray(passport.Outputs
                    .Select(port => (JsonNode)new JsonObject { ["id"] = port.Id, ["type"] = port.Type })
                    .ToArray()),
                ["terminals"] = new JsonArray(passport.Terminals
                    .Select(terminal => (JsonNode)new JsonObject
                    {
                        ["id"] = terminal.Id,
                        ["kind"] = terminal.Kind
                    })
                    .ToArray())
            };
        }

        // Живые источники проекта для подвкладки «Программы и защиты»:
        // шаблоны TemplateBuilder и реальный panel.json, а не удалённые секции IR.
        var livePrograms = ExternalJsonService.ReadJson(caseId, "programs.json");
        var liveSettings = ExternalJsonService.ReadJson(caseId, "device-settings.json");
        JsonObject? livePanel = null;
        var panelPath = Path.Combine(directory, "panel.json");
        if (File.Exists(panelPath))
        {
            try
            {
                livePanel = JsonNode.Parse(File.ReadAllText(panelPath, Encoding.UTF8)) as JsonObject;
            }
            catch
            {
                livePanel = null;
            }
        }

        var live = new JsonObject
        {
            ["programs"] = livePrograms,
            ["deviceSettings"] = liveSettings,
            ["panel"] = livePanel
        };

        var payload = new
        {
            ir,
            live,
            passports,
            meta = new
            {
                title,
                caseId,
                studioVersion = typeof(WidgetBoxServer).Assembly.GetName().Version?.ToString() ?? "0",
                generatedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm"),
                counts = new
                {
                    hardware = (ir["hardware"] as JsonArray)?.Count ?? 0,
                    logic = (ir["logic"] as JsonArray)?.Count ?? 0,
                    wires = (ir["wires"] as JsonArray)?.Count ?? 0,
                    assembly = (ir["assembly"]?["connections"] as JsonArray)?.Count ?? 0,
                    presets = (livePrograms?["programs"] as JsonArray)?.Count
                        ?? (ir["presets"]?["items"] as JsonArray)?.Count ?? 0
                }
            }
        };

        var json = JsonSerializer.Serialize(payload, WebJsonOptions);
        return new Response(
            200,
            "application/javascript; charset=utf-8",
            Encoding.UTF8.GetBytes("const DATA = " + json + ";\n"));
    }

    private Response WebFile(string name)
    {
        var file = Path.Combine(_host.Paths.WebDir, name);
        if (!File.Exists(file))
        {
            return Fail(404, "нет файла web/" + name);
        }

        var contentType = ContentTypes.TryGetValue(Path.GetExtension(name), out var type)
            ? type
            : "application/octet-stream";
        var bytes = File.ReadAllBytes(file);
        if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            bytes = InjectLocalization(bytes);
        }
        var response = new Response(200, contentType, bytes);
        return contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
            ? response with { Cookie = ApiToken.SetCookie }
            : response;
    }

    /// <summary>Подключить web-локализацию AiStudio ко всем HTML-страницам без правки каждой.</summary>
    private static byte[] InjectLocalization(byte[] bytes)
    {
        var html = Encoding.UTF8.GetString(bytes);
        if (html.Contains("/i18n.js", StringComparison.OrdinalIgnoreCase))
        {
            return bytes;
        }

        const string tags = "<script src=\"/lang/current.js\"></script>\n<script src=\"/i18n.js\"></script>\n";
        var headAt = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        html = headAt >= 0 ? html.Insert(headAt, tags) : tags + html;
        return Encoding.UTF8.GetBytes(html);
    }

    /// <summary>Прокси к внутреннему HMI/hardware-серверу на loopback.</summary>
    private static async Task<Response> ProxyAsync(string method, string url, string body, bool setCookie)
    {
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (body.Length > 0 && method is not "GET" and not "HEAD")
            {
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }

            var timeout = url.Contains("/api/hardware/flash", StringComparison.OrdinalIgnoreCase)
                ? TimeSpan.FromMinutes(15)
                : url.Contains("/api/hardware/monitor", StringComparison.OrdinalIgnoreCase)
                  || url.Contains("/api/hardware/probe", StringComparison.OrdinalIgnoreCase)
                    ? TimeSpan.FromMinutes(3)
                    : TimeSpan.FromSeconds(30);
            using var timeoutSource = new CancellationTokenSource(timeout);
            using var answer = await ProxyClient.SendAsync(request, timeoutSource.Token);
            var bytes = await answer.Content.ReadAsByteArrayAsync();
            var contentType = answer.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var response = new Response((int)answer.StatusCode, contentType, bytes);

            return setCookie && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
                ? response with { Cookie = ApiToken.SetCookie }
                : response;
        }
        catch (Exception ex)
        {
            return Fail(502, "внутренний API: " + ex.Message);
        }
    }

    private static JsonObject Schema() => new()
    {
        ["ok"] = true,
        ["schemaVersion"] = 2,
        ["description"] = "widget.json: каталожная шапка + контракт runtime",
        ["fields"] = new JsonObject
        {
            ["id"] = "string, уникальный ключ виджета",
            ["name"] = "string, человеческое имя",
            ["category"] = "string, категория каталога",
            ["group"] = "string, группа внутри категории",
            ["purpose"] = "string, назначение",
            ["how"] = "string, как работает",
            ["hint"] = "string, как попросить ИИ",
            ["version"] = "string, версия контракта (по умолчанию 1.0)",
            ["license"] = "string, MIT / free / commercial",
            ["params"] = "object|array, входные параметры",
            ["bindings"] = "array, {tag, direction: read|write, type, default}",
            ["events"] = "array, {name, payload}",
            ["demo"] = "object, данные для предпросмотра"
        }
    };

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

    private static string Version() =>
        typeof(WidgetBoxServer).Assembly.GetName().Version?.ToString() ?? "1.0.0";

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

    private static JsonObject EmptyHmiState() => new()
    {
        ["ok"] = true,
        ["source"] = "предпросмотр · нет HMI-симулятора",
        ["values"] = new JsonObject(),
        ["settings"] = new JsonObject(),
        ["bench"] = new JsonObject(),
        ["presets"] = new JsonArray(),
        ["log"] = new JsonArray(),
        ["canStop"] = false,
        ["fault"] = false,
        ["stageText"] = string.Empty,
        ["progress"] = 0,
        ["hint"] = "предпросмотр"
    };

    /// <summary>
    /// Проект по умолчанию для чтения без ?case= (прямой заход в редактор):
    /// последний изменённый panel.json. Используется только для GET/предпросмотра,
    /// чтобы не угадывать проект при сохранении.
    /// </summary>
    private static string ResolveDefaultCase()
    {
        try
        {
            string best = string.Empty;
            var bestStamp = DateTime.MinValue;
            foreach (var project in ProjectRegistry.List())
            {
                var panelFile = Path.Combine(project.Directory, "panel.json");
                var stamp = File.Exists(panelFile) ? File.GetLastWriteTime(panelFile) : DateTime.MinValue;
                if (best.Length == 0 || stamp > bestStamp)
                {
                    best = project.Id;
                    bestStamp = stamp;
                }
            }
            return best;
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class EditorHmiPreview
    {
        public required HmiSimulator Simulator { get; init; }
        public required string Ui { get; init; }
        public DateTime LastTick { get; set; } = DateTime.UtcNow;
    }

    private static readonly object EditorHmiGate = new();
    private static readonly Dictionary<string, EditorHmiPreview> EditorHmi =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ленивый HMI-симулятор для редактора интерфейса: если HMI-вкладка не
    /// открыта, мост пуст и предпросмотр `/hmi/...` раньше получал 503 на
    /// каждый опрос. Здесь один раз генерируем HMI-модель проекта и тикаем
    /// симулятор по запросам, публикуя снимок в тот же мост.
    /// </summary>
    private static JsonObject? EnsureEditorHmiState(string caseId)
    {
        EditorHmiPreview? preview;
        lock (EditorHmiGate)
        {
            if (!EditorHmi.TryGetValue(caseId, out preview))
            {
                var project = ProjectRegistry.Get(caseId);
                if (project is null)
                {
                    return null;
                }

                try
                {
                    var repository = CaseRepository.Load(caseId);
                    var bundle = HmiGenerator.Generate(repository);
                    var simulator = new HmiSimulator(bundle.Model);
                    HmiPreviewBridge.RegisterCommand(caseId, simulator.Command);
                    preview = new EditorHmiPreview
                    {
                        Simulator = simulator,
                        Ui = bundle.OperatorJson ?? string.Empty
                    };
                    EditorHmi[caseId] = preview;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"editor-hmi[{caseId}]: {ex.Message}");
                    return null;
                }
            }

            var elapsed = (DateTime.UtcNow - preview.LastTick).TotalSeconds;
            if (elapsed > 0 && elapsed < 10)
            {
                preview.Simulator.Tick(elapsed);
            }
            preview.LastTick = DateTime.UtcNow;
        }

        if (JsonSerializer.SerializeToNode(preview.Simulator.Snapshot()) is not JsonObject snapshot)
        {
            return null;
        }

        HmiPreviewBridge.Publish(caseId, preview.Ui, snapshot);
        return snapshot;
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
                     "Access-Control-Allow-Headers: Content-Type, X-Sia-Token, X-Sia-Delegation\r\n" +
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
        204 => "No Content",
        302 => "Found",
        400 => "Bad Request",
        404 => "Not Found",
        405 => "Method Not Allowed",
        500 => "Internal Server Error",
        _ => "Error"
    };

    public string KitUrl(string path)
    {
        var encoded = string.Join(
            "/",
            WidgetLibrary.Normalize(path).Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.EscapeDataString));
        return Started ? $"{BaseUrl}/kits/{encoded}/widget.html" : string.Empty;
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

    private sealed record Response(int Status, string ContentType, byte[] Body)
    {
        public string? Cookie { get; init; }

        public string? Location { get; init; }
    }
}
