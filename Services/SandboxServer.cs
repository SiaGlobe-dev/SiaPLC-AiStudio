/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio-TemplateBuilder (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Локальный HTTP-API стенда на 127.0.0.1: &lt;port&gt;. Чтение — открыто,
/// изменение — только с локальным токеном (api.token), как в остальных программах контура.
/// </summary>
public sealed class SandboxServer : IDisposable
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly int _port;
    private readonly TemplateRepository _templates;

    public SandboxServer(int port, TemplateRepository templates)
    {
        _port = port;
        _templates = templates;
    }

    public string BaseUrl => $"http://127.0.0.1:{_port}";

    public bool Started { get; private set; }

    public string Error { get; private set; } = string.Empty;

    public int Requests { get; private set; }

    /// <summary>Просьба показать окно (вторая копия, ярлык). Ставит главное окно.</summary>
    public Action? ShowWindowRequested { get; set; }

    public void Start()
    {
        try
        {
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            Started = true;
            _ = Task.Run(LoopAsync);
        }
        catch (Exception ex)
        {
            Started = false;
            Error = ex.Message;
        }
    }

    public void Dispose()
    {
        try
        {
            _cts.Cancel();
            _listener.Stop();
            _listener.Close();
        }
        catch
        {
            // слушатель уже остановлен
        }

        _cts.Dispose();
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            Requests++;
            var path = context.Request.Url?.AbsolutePath ?? "/";
            if (path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                await ApiAsync(context);
                return;
            }

            await StaticAsync(context);
        }
        catch (Exception ex)
        {
SiaPLC.AiStudio.Program.Log("http: " + ex.Message);
            try
            {
                WriteJson(context, 500, new JsonObject { ["ok"] = false, ["error"] = ex.Message });
            }
            catch
            {
                // ответ уже отправлен
            }
        }
    }

    private async Task StaticAsync(HttpListenerContext context)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";
        var relative = path.TrimStart('/');
        if (relative.Length == 0)
        {
            relative = "web/index.html";
        }
        else if (!relative.StartsWith("web/", StringComparison.OrdinalIgnoreCase))
        {
            WriteText(context, 404, "text/plain; charset=utf-8", "not found");
            return;
        }

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "web", "json-editors"));
        var full = Path.GetFullPath(Path.Combine(root, relative["web/".Length..].Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
        {
            WriteText(context, 404, "text/plain; charset=utf-8", "not found");
            return;
        }

        var bytes = await File.ReadAllBytesAsync(full);
        var response = context.Response;
        response.StatusCode = 200;
        response.ContentType = ContentType(full);
        response.ContentLength64 = bytes.Length;
        if (string.Equals(Path.GetFileName(full), "index.html", StringComparison.OrdinalIgnoreCase))
        {
            response.Headers.Add("Set-Cookie", ApiToken.SetCookie);
        }

        await response.OutputStream.WriteAsync(bytes);
        response.Close();
    }

    private async Task ApiAsync(HttpListenerContext context)
    {
        var method = context.Request.HttpMethod;
        var path = (context.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
        var query = ParseQuery(context.Request.Url?.Query ?? string.Empty);

        if (path == "/api/version")
        {
            WriteJson(context, 200, new JsonObject
            {
                ["ok"] = true,
["app"] = "SiaPLC-AiStudio",
                ["version"] = AppVersion(),
                ["port"] = _port,
                ["templates"] = _templates.List().Count
            });
            return;
        }

        if (path == "/api/health")
        {
            WriteJson(context, 200, new JsonObject
            {
                ["ok"] = true,
                ["started"] = Started,
                ["requests"] = Requests,
                ["templatesDir"] = _templates.TemplatesDir,
                ["activeProject"] = _templates.ActiveProject?.Id ?? string.Empty,
                ["activeDir"] = _templates.ActiveProject is { } active
                    ? Path.GetDirectoryName(_templates.PathOf(active.ProgramsFile.Length > 0
                        ? active.ProgramsFile
                        : active.SettingsFile)) ?? string.Empty
                    : string.Empty
            });
            return;
        }

        if (path == "/api/projects" && method == "GET")
        {
            var projects = new JsonArray();
            foreach (var item in _templates.ListProjects())
            {
                projects.Add(new JsonObject
                {
                    ["id"] = item.Id,
                    ["title"] = item.Title,
                    ["settingsFile"] = item.SettingsFile,
                    ["programsFile"] = item.ProgramsFile,
                    ["hasSettings"] = item.HasSettings,
                    ["hasPrograms"] = item.HasPrograms,
                    ["settingsPath"] = item.HasSettings
                        ? _templates.PathOf(item.SettingsFile)
                        : string.Empty,
                    ["programsPath"] = item.HasPrograms
                        ? _templates.PathOf(item.ProgramsFile)
                        : string.Empty
                });
            }

            WriteJson(context, 200, new JsonObject
            {
                ["ok"] = true,
                ["dir"] = Path.Combine(_templates.TemplatesDir, "projects"),
                ["projects"] = projects
            });
            return;
        }

        if (path == "/api/templates" && method == "GET")
        {
            var list = new JsonArray();
            foreach (var item in _templates.List())
            {
                list.Add(new JsonObject
                {
                    ["file"] = item.File,
                    ["path"] = item.Path,
                    ["id"] = item.Id,
                    ["version"] = item.Version,
                    ["name"] = item.Name,
                    ["level"] = item.Level,
                    ["mode"] = item.Mode,
                    ["queue"] = item.Queue,
                    ["size"] = item.Size,
                    ["devices"] = new JsonArray(item.Devices.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray())
                });
            }

            WriteJson(context, 200, new JsonObject
            {
                ["ok"] = true,
                ["dir"] = _templates.TemplatesDir,
                ["templates"] = list
            });
            return;
        }

        if (path == "/api/template" && method == "GET")
        {
            var file = query.GetValueOrDefault("file", string.Empty);
            var text = _templates.ReadRaw(file);
            WriteText(context, 200, "application/json; charset=utf-8", text);
            return;
        }

        if (path == "/api/state" && method == "GET")
        {
            var section = query.GetValueOrDefault("section", "groups");
            var file = query.GetValueOrDefault("file", FirstTemplate());
            WriteJson(context, 200, _templates.BuildState(section, file));
            return;
        }

        if (path == "/api/window")
        {
            var shown = ShowWindowRequested is not null;
            ShowWindowRequested?.Invoke();
            WriteJson(context, 200, new JsonObject { ["ok"] = true, ["shown"] = shown });
            return;
        }

        if (method is "POST" or "PUT" or "PATCH" or "DELETE")
        {
            if (!TokenOk(context, query))
            {
                WriteJson(context, 403, new JsonObject { ["ok"] = false, ["error"] = "нет локального токена (api.token)" });
                return;
            }

            if (path == "/api/settings")
            {
                var body = await ReadJsonAsync(context);
                var file = Text(body?["file"]);
                var values = body?["values"] as JsonObject ?? throw new InvalidOperationException("нет values");
                var node = _templates.SaveSettings(file, values);
SiaPLC.AiStudio.Program.Log("настройки шаблона сохранены: " + file);
                WriteJson(context, 200, new JsonObject { ["ok"] = true, ["file"] = file, ["settings"] = node["settings"]?.DeepClone() });
                return;
            }

            if (path == "/api/programs/save")
            {
                var body = await ReadJsonAsync(context);
                var file = Text(body?["file"]);
                var programs = body?["programs"] as JsonArray;
                var groups = body?["groups"] as JsonArray;
                var queue = body?["queue"] as JsonArray;

                try
                {
                    var node = _templates.SavePrograms(file, programs, groups, queue);
SiaPLC.AiStudio.Program.Log("программы проекта сохранены: " + file);
                    WriteJson(context, 200, new JsonObject
                    {
                        ["ok"] = true,
                        ["file"] = file,
                        ["programs"] = node["programs"]?.DeepClone(),
                        ["groups"] = node["groups"]?.DeepClone(),
                        ["queue"] = node["queue"]?.DeepClone()
                    });
                }
                catch (InvalidOperationException ex)
                {
                    WriteJson(context, 400, new JsonObject { ["ok"] = false, ["error"] = ex.Message });
                }

                return;
            }

            if (path == "/api/programs/approval")
            {
                var body = await ReadJsonAsync(context);
                var file = Text(body?["file"]);
                var status = Text(body?["status"]);
                var by = Text(body?["by"]);

                try
                {
                    var node = _templates.SaveApproval(file, status, by);
SiaPLC.AiStudio.Program.Log("программы: утверждение «" + status + "» → " + file);
                    WriteJson(context, 200, new JsonObject
                    {
                        ["ok"] = true,
                        ["file"] = file,
                        ["approval"] = node["approval"]?.DeepClone(),
["contentHash"] = SiaPLC.AiStudio.Services.TemplateRepository.ContentHash(node)
                    });
                }
                catch (InvalidOperationException ex)
                {
                    WriteJson(context, 400, new JsonObject { ["ok"] = false, ["error"] = ex.Message });
                }

                return;
            }

            if (path == "/api/template/save")
            {
                var body = await ReadJsonAsync(context);
                var file = Text(body?["file"]);
                var json = Text(body?["json"]);
                _templates.SaveRaw(file, json);
SiaPLC.AiStudio.Program.Log("шаблон сохранён: " + file);
                WriteJson(context, 200, new JsonObject { ["ok"] = true, ["file"] = file });
                return;
            }
        }

        WriteJson(context, 404, new JsonObject { ["ok"] = false, ["error"] = "нет маршрута: " + path });
    }

    private string FirstTemplate()
    {
        var list = _templates.List();
        return list.Count > 0 ? list[0].File : string.Empty;
    }

    private static bool TokenOk(HttpListenerContext context, Dictionary<string, string> query)
    {
        var token = context.Request.Headers["X-Sia-Token"];
        if (string.IsNullOrWhiteSpace(token))
        {
            token = query.GetValueOrDefault("token", string.Empty);
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            token = ApiToken.FromCookie(context.Request.Headers["Cookie"]);
        }

        return ApiToken.Matches(token);
    }

    private static async Task<JsonObject?> ReadJsonAsync(HttpListenerContext context)
    {
        using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        return JsonNode.Parse(text) as JsonObject;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            var value = pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : string.Empty;
            result[key] = value;
        }

        return result;
    }

    private static void WriteJson(HttpListenerContext context, int status, JsonNode node) =>
        WriteText(context, status, "application/json; charset=utf-8", node.ToJsonString());

    private static void WriteText(HttpListenerContext context, int status, string contentType, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var response = context.Response;
        response.StatusCode = status;
        response.ContentType = contentType;
        response.ContentLength64 = bytes.Length;
        response.Headers.Add("Cache-Control", "no-store");
        response.OutputStream.Write(bytes);
        response.Close();
    }

    private static string ContentType(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        return extension switch
        {
            ".html" or ".htm" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".png" => "image/png",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
    }

    private static string AppVersion()
    {
        try
        {
            return typeof(SandboxServer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        }
        catch
        {
            return "0.1.0";
        }
    }

    private static string Text(JsonNode? node)
    {
        try
        {
            return node is null ? string.Empty : node.GetValue<string>();
        }
        catch
        {
            return string.Empty;
        }
    }
}
