/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace SiaPLC.AiStudio.Views;

/// <summary>
/// Хост WebView2 для Avalonia через NativeControlHost: создаёт дочерний HWND,
/// отдаёт его CoreWebView2Controller и сам масштабирует страницу. Паттерн —
/// Views\WebView2Panel.cs из SiaPLC.AiStudio.
/// </summary>
public sealed class WebView2Panel : NativeControlHost
{
    public static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<WebView2Panel, string?>(nameof(Source));

    public static readonly StyledProperty<double> ZoomFactorProperty =
        AvaloniaProperty.Register<WebView2Panel, double>(nameof(ZoomFactor), 1.0);

    /// <summary>Имя подпапки профиля WebView2 (у каждого экземпляра панели — свой).</summary>
    public string? UserDataName { get; set; }

    /// <summary>
    /// Скрипт, который WebView2 выполняет в каждом кадре ДО скриптов страницы.
    /// Так ловятся ошибки JS на загрузке виджета (см. Inspector\JsErrorProbe.cs).
    /// </summary>
    public string? BootstrapScript { get; set; }

    /// <summary>Сколько ошибок JS пришло из страниц (для API/журнала).</summary>
    public int JsErrorCount { get; private set; }

    /// <summary>Последняя ошибка JS из страницы.</summary>
    public string LastJsError { get; private set; } = string.Empty;

    /// <summary>Страница (включая iframe-виджеты) сообщила об ошибке JS.</summary>
    public event EventHandler<string>? JsError;

    /// <summary>Сбросить счётчик и последнюю ошибку перед перезагрузкой страницы.</summary>
    public void ResetJsErrors()
    {
        JsErrorCount = 0;
        LastJsError = string.Empty;
    }

    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private const int WsBorder = 0x00800000;

    private IntPtr _hwnd;
    private CoreWebView2Controller? _controller;
    private int _generation;
    private bool _destroyed;

    public WebView2Panel()
    {
        ClipToBounds = true;
        SizeChanged += (_, _) => UpdateBounds();
    }

    public event EventHandler? Ready;

    public event EventHandler<string>? Failed;

    public event EventHandler<string>? ViewportMeasured;

    /// Страница прислала выбор виджета (chrome.webview.postMessage type = widget-pick).
    public event EventHandler<string>? WidgetPicked;

    public string? LastError { get; private set; }

    public bool IsReady => _controller is not null;

    /// <summary>Выполнить скрипт в готовой странице (например, переключить язык без перезагрузки).</summary>
    public Task ExecuteScriptAsync(string script)
    {
        var core = _controller?.CoreWebView2;
        return core is null ? Task.CompletedTask : core.ExecuteScriptAsync(script);
    }

    /// <summary>Текущий адрес страницы (для диагностики через API).</summary>
    public string? CurrentUrl
    {
        get
        {
            try
            {
                return _controller?.CoreWebView2?.Source;
            }
            catch
            {
                return null;
            }
        }
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Масштаб страницы. CSS-вьюпорт iframe-сетки остаётся прежним.</summary>
    public double ZoomFactor
    {
        get => GetValue(ZoomFactorProperty);
        set => SetValue(ZoomFactorProperty, value);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _destroyed = false;
        _generation++;
        var generation = _generation;

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WebView2 доступен только в Windows");
        }

        _hwnd = CreateWindowExW(
            0,
            "STATIC",
            string.Empty,
            WsChild | WsVisible | WsClipChildren | WsClipSiblings | WsBorder,
            0,
            0,
            8,
            8,
            parent.Handle,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            var code = Marshal.GetLastWin32Error();
            LastError = $"CreateWindowExW: {code}";
            throw new InvalidOperationException(LastError);
        }

        _ = InitializeAsync(_hwnd, generation);
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _destroyed = true;
        _generation++;

        var controller = _controller;
        _controller = null;
        try
        {
            controller?.Close();
        }
        catch
        {
            // WebView2 уже мог закрыться сам
        }

        if (control.Handle != IntPtr.Zero)
        {
            DestroyWindow(control.Handle);
        }

        _hwnd = IntPtr.Zero;
        base.DestroyNativeControlCore(control);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        UpdateBounds();
        return result;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SourceProperty)
        {
            Navigate();
        }
        else if (change.Property == ZoomFactorProperty)
        {
            ApplyZoom();
        }
    }

    public void Reload()
    {
        try
        {
            _controller?.CoreWebView2?.Reload();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    /// <summary>
    /// Принудительно подогнать окно WebView2 под текущие Bounds панели.
    /// Нужно после разворота окна и переключения вкладки: страница могла остаться
    /// размером со старое окно (часть интерфейса не помещалась).
    /// </summary>
    public void SyncBounds() => UpdateBounds();
    public void RequestViewportMeasurement() => _ = MeasureViewportAsync();

    /// <summary>
    /// Снимок видимой области WebView2 в PNG (CoreWebView2.CapturePreviewAsync).
    /// Вызывать в потоке UI: контроллер WebView2 к чужим потокам не привязан.
    /// </summary>
    public async Task<byte[]> CapturePreviewPngAsync()
    {
        var core = _controller?.CoreWebView2;
        if (core is null)
        {
            throw new InvalidOperationException(
                "WebView2 не готов: " + (string.IsNullOrWhiteSpace(LastError) ? "нет контроллера" : LastError));
        }

        using var stream = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        return stream.ToArray();
    }

    private async Task InitializeAsync(IntPtr hwnd, int generation)
    {
        try
        {
            // Профили WebView2 — рядом с программой, как у SiaEdit: <exe>.WebView2\<панель>.
            // Именованные подпапки разделяют кеши основной панели и цифрового чертежа.
            var exeName = Path.GetFileName(Environment.ProcessPath ?? "SiaPLC-AiStudio.exe");
            var userData = Path.Combine(
                AppContext.BaseDirectory,
                exeName + ".WebView2",
                string.IsNullOrWhiteSpace(UserDataName) ? "default" : UserDataName!);
            Directory.CreateDirectory(userData);

            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            if (generation != _generation || _destroyed)
            {
                return;
            }

            var controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
            if (generation != _generation || _destroyed)
            {
                controller.Close();
                return;
            }

            _controller = controller;
            controller.BoundsMode = CoreWebView2BoundsMode.UseRasterizationScale;
            controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 7, 11, 20);
            controller.ShouldDetectMonitorScaleChanges = true;
            controller.ZoomFactor = Math.Clamp(ZoomFactor, 0.25, 5.0);
            UpdateBounds();

            var core = controller.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsWebMessageEnabled = true;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NavigationStarting += (_, e) =>
                Program.Log($"webview[{UserDataName}]: навигация → {e.Uri}");
            core.ProcessFailed += (_, e) =>
                Program.Log($"webview[{UserDataName}]: сбой процесса: {e.ProcessFailedKind}");
            core.WebMessageReceived += OnWebMessageReceived;

            // Экспорт чертежа: WebView2 по умолчанию льёт в «Загрузки», а там на этой
            // машине отказ. Кладём файл рядом с программой в папку exports.
            core.DownloadStarting += OnDownloadStarting;

            // Зонд ошибок JS — в каждый кадр, до скриптов страницы.
            if (!string.IsNullOrWhiteSpace(BootstrapScript))
            {
                try
                {
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(BootstrapScript);
                    Program.Log($"webview[{UserDataName}]: зонд ошибок JS установлен");
                }
                catch (Exception ex)
                {
                    Program.Log($"webview[{UserDataName}]: зонд ошибок JS не установлен: {ex.Message}");
                }
            }

            controller.IsVisible = true;
            LastError = null;
            Ready?.Invoke(this, EventArgs.Empty);
            Navigate();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (generation == _generation && !_destroyed)
            {
                Failed?.Invoke(this, ex.Message);
            }
        }
    }

    private void Navigate()
    {
        var source = Source;
        if (string.IsNullOrWhiteSpace(source))
        {
            Program.Log("webview: Navigate пропущен (Source пуст)");
            return;
        }

        try
        {
            var core = _controller?.CoreWebView2;
            if (core is null)
            {
                Program.Log("webview: Navigate пропущен (нет контроллера)");
                return;
            }

            Program.Log($"webview: Navigate core.Source='{core.Source}' → '{source}'");
            if (string.Equals(core.Source, source, StringComparison.OrdinalIgnoreCase))
            {
                // Тот же адрес — страница не перечитает новую спецификацию сама:
                // перезагружаем явно (скан за сканом на одной странице харнесса).
                core.Reload();
            }
            else
            {
                core.Navigate(source);
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Failed?.Invoke(this, ex.Message);
        }
    }

    private void ApplyZoom()
    {
        if (_controller is null)
        {
            return;
        }

        try
        {
            _controller.ZoomFactor = Math.Clamp(ZoomFactor, 0.25, 5.0);
            UpdateBounds();
            _ = MeasureViewportAsync();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    private void UpdateBounds()
    {
        if (_controller is null)
        {
            return;
        }

        try
        {
            // Корень окна масштабируется китом (RenderTransform, например 0.9), а нативное окно
            // WebView2 трансформ не получает: без поправки страница рисовалась крупнее видимой
            // области и обрезалась справа/снизу. Считаем масштаб до окна и уменьшаем вьюпорт.
            var scale = 1.0;
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is not null)
            {
                var transform = this.TransformToVisual(topLevel);
                if (transform is { } matrix && matrix.M11 > 0.1)
                {
                    scale = matrix.M11;
                }
            }

            var width = Math.Max(1, (int)Math.Round(Bounds.Width * scale));
            var height = Math.Max(1, (int)Math.Round(Bounds.Height * scale));
            _controller.Bounds = new System.Drawing.Rectangle(0, 0, width, height);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            // Перезагрузка во время навигации (правка виджета, смена карточки) —
            // это не ошибка: просто следующая страница уже идёт.
            if (e.WebErrorStatus is CoreWebView2WebErrorStatus.ConnectionAborted
                or CoreWebView2WebErrorStatus.OperationCanceled)
            {
                Program.Log($"webview[{UserDataName}]: навигация отменена ({e.WebErrorStatus})");
                return;
            }

            LastError = $"Навигация: {e.WebErrorStatus}";
            Program.Log($"webview[{UserDataName}]: навигация не удалась: {e.WebErrorStatus}");
            Failed?.Invoke(this, LastError);
            return;
        }

        await Task.Delay(180);
        _ = MeasureViewportAsync();
    }

    /// <summary>
    /// Сообщения из страницы. Ошибки JS приходят сюда сразу из зонда
    /// (Inspector\JsErrorProbe.cs) и пишутся в logs\app.log — журнал не ждёт скана.
    /// </summary>
    /// <summary>
    /// Скачивание экспорта: путь по умолчанию в «Загрузки» на этой машине недоступен,
    /// поэтому файл кладём в exports рядом с программой и скрываем диалог.
    /// </summary>
    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            // Понятное место для человека: Общие изображения\SiaPLC-AiStudio.
            // Студию может запускать служба от SYSTEM — личный профиль тогда недоступен,
            // а общая папка «Изображения» видна и пишется в любом случае.
            var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
            if (string.IsNullOrWhiteSpace(publicRoot))
            {
                publicRoot = @"C:\Users\Public";
            }

            var dir = Path.Combine(publicRoot, "Pictures", "SiaPLC-AiStudio");
            Directory.CreateDirectory(dir);
            var name = Path.GetFileName(e.ResultFilePath);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"export-{DateTime.Now:yyyyMMdd-HHmmss}.bin";
            }

            // Кнопка «SVG1» проверяет штатное поведение WebView2: путь не подменяем,
            // файл идёт в «Загрузки» силами самого WebView2.
            if (name.StartsWith("webview-", StringComparison.OrdinalIgnoreCase))
            {
                e.Handled = false;
                Program.Log($"webview[{UserDataName}]: скачивание как в WebView2 → {name}");
                return;
            }

            e.ResultFilePath = Path.Combine(dir, name);
            e.Handled = true;
            Program.Log($"webview[{UserDataName}]: скачивание → {e.ResultFilePath}");

            var operation = e.DownloadOperation;
            if (operation is not null)
            {
                operation.StateChanged += (_, _) =>
                {
                    if (operation.State == CoreWebView2DownloadState.Completed)
                    {
                        PostExportState("export-saved", operation.ResultFilePath, string.Empty);
                    }
                    else if (operation.State == CoreWebView2DownloadState.Interrupted)
                    {
                        PostExportState("export-failed", operation.ResultFilePath, operation.InterruptReason.ToString());
                    }
                };
            }
        }
        catch (Exception ex)
        {
            Program.Log($"webview[{UserDataName}]: скачивание не настроено: {ex.Message}");
        }
    }

    /// <summary>
    /// Снимок текущей HTML+SVG сцены через DevTools: текст карточек, шрифты и форма
    /// блоков — ровно как на экране (без перерисовки в упрощённый SVG).
    /// </summary>
    private async Task CapturePageAsync(string messageJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(messageJson);
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String
                ? n.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = $"digital-drawing-{DateTime.Now:yyyyMMdd-HHmmss}.png";
            }

            double Clip(string key)
            {
                if (root.TryGetProperty("clip", out var clip)
                    && clip.TryGetProperty(key, out var v)
                    && v.ValueKind == System.Text.Json.JsonValueKind.Number)
                {
                    return v.GetDouble();
                }

                return 0;
            }

            var width = Clip("width");
            var height = Clip("height");
            var scale = Clip("scale");
            if (scale <= 0)
            {
                scale = 2;
            }

            var args = FormattableString.Invariant(
                $"{{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":true,\"clip\":{{\"x\":{Clip("x")},\"y\":{Clip("y")},\"width\":{width},\"height\":{height},\"scale\":{scale}}}}}");

            var core = _controller?.CoreWebView2;
            if (core is null)
            {
                PostExportState("export-failed", string.Empty, "WebView2 не готов");
                return;
            }

            Program.Log($"webview[{UserDataName}]: снимок сцены {width:0}×{height:0} scale={scale:0.##} → {name}");
            await core.CallDevToolsProtocolMethodAsync("Page.enable", "{}");
            var response = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", args);
            using var resp = System.Text.Json.JsonDocument.Parse(response);
            var data = resp.RootElement.TryGetProperty("data", out var d) ? d.GetString() : null;
            if (string.IsNullOrWhiteSpace(data))
            {
                PostExportState("export-failed", string.Empty, "пустой снимок");
                return;
            }

            var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
            if (string.IsNullOrWhiteSpace(publicRoot))
            {
                publicRoot = @"C:\Users\Public";
            }

            var dir = Path.Combine(publicRoot, "Pictures", "SiaPLC-AiStudio");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            File.WriteAllBytes(path, Convert.FromBase64String(data));
            Program.Log($"webview[{UserDataName}]: снимок сцены → {path}");
            PostExportState("export-saved", path, string.Empty);
        }
        catch (Exception ex)
        {
            Program.Log($"webview[{UserDataName}]: снимок сцены не удался: {ex.Message}");
            PostExportState("export-failed", string.Empty, ex.Message);
        }
    }

    private static string? ExtractMessagePath(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("path", out var p)
                && p.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return p.GetString();
            }
        }
        catch
        {
            // не JSON — путь не нужен
        }

        return null;
    }

    private void PostExportState(string type, string path, string error)
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { type, path, error });
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    _controller?.CoreWebView2?.PostWebMessageAsJson(json);
                }
                catch
                {
                    // окно уже закрыто
                }
            });
        }
        catch
        {
            // отчёт об экспорте — не критично
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var json = e.WebMessageAsJson;
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            if (json.IndexOf("capture-page", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Program.Log($"webview[{UserDataName}]: запрос снимка сцены");
                _ = CapturePageAsync(json);
                return;
            }

            if (json.IndexOf("open-exports", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try
                {
                    var dir = ExtractMessagePath(json);
                    if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                    {
                        var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
                        if (string.IsNullOrWhiteSpace(publicRoot))
                        {
                            publicRoot = @"C:\Users\Public";
                        }

                        dir = Path.Combine(publicRoot, "Pictures", "SiaPLC-AiStudio");
                    }

                    Directory.CreateDirectory(dir);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{dir}\"",
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    Program.Log($"webview[{UserDataName}]: папка экспорта не открылась: {ex.Message}");
                }

                return;
            }

            if (json.IndexOf("widget-pick", StringComparison.Ordinal) >= 0)
            {
                try
                {
                    using var pickDoc = System.Text.Json.JsonDocument.Parse(json);
                    if (pickDoc.RootElement.TryGetProperty("widgetId", out var picked)
                        && picked.GetString() is { Length: > 0 } pickedId)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => WidgetPicked?.Invoke(this, pickedId));
                    }
                }
                catch
                {
                    // некорректное сообщение игнорируем
                }

                return;
            }

            if (json.IndexOf("js-error", StringComparison.Ordinal) < 0)
            {
                return;
            }

            using var document = System.Text.Json.JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGetProperty("error", out var error)
                || error.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return;
            }

            var type = ReadString(error, "type", "error");
            var text = ReadString(error, "text", string.Empty);
            var source = ReadString(error, "source", string.Empty);
            var stack = ReadString(error, "stack", string.Empty);
            var line = 0;
            if (error.TryGetProperty("line", out var lineNode))
            {
                _ = int.TryParse(lineNode.ToString(), out line);
            }

            JsErrorCount++;
            var where = source.Length == 0 ? string.Empty : " (" + source + ":" + line + ")";
            LastJsError = type + ": " + text + where;
            if (stack.Length > 0)
            {
                LastJsError += " | " + stack.Split('\n')[0];
            }

            // Хвост журнала не заливаем: первые 500 записей — в файл, дальше счётчик.
            if (JsErrorCount <= 500)
            {
                Program.Log($"js[{UserDataName}]: {LastJsError}");
            }

            var reported = LastJsError;
            Dispatcher.UIThread.Post(() => JsError?.Invoke(this, reported));
        }
        catch (Exception ex)
        {
            Program.Log($"webview[{UserDataName}]: сообщение страницы: {ex.Message}");
        }
    }

    private static string ReadString(System.Text.Json.JsonElement element, string name, string fallback) =>
        element.TryGetProperty(name, out var node) && node.ValueKind == System.Text.Json.JsonValueKind.String
            ? node.GetString() ?? fallback
            : fallback;

    private async Task MeasureViewportAsync()
    {
        try
        {
            var core = _controller?.CoreWebView2;
            if (core is null)
            {
                return;
            }

            var raw = await core.ExecuteScriptAsync(
                "JSON.stringify({w:innerWidth,h:innerHeight,dpr:devicePixelRatio})");
            if (string.IsNullOrWhiteSpace(raw) || raw == "null")
            {
                return;
            }

            // ExecuteScriptAsync возвращает JSON-строку: "\"{...}\"".
            var json = raw.Trim();
            if (json.Length >= 2 && json[0] == '"' && json[^1] == '"')
            {
                json = System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? string.Empty;
            }

            using var document = System.Text.Json.JsonDocument.Parse(json);
            var width = document.RootElement.GetProperty("w").GetDouble();
            var height = document.RootElement.GetProperty("h").GetDouble();
            Program.Log($"webview[{UserDataName}]: вьюпорт {width:0}×{height:0}, панель {Bounds.Width:0}×{Bounds.Height:0}, масштаб " + (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1).ToString("0.##"));
            ViewportMeasured?.Invoke(this, $"{width:0}×{height:0}");
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
    }

    private static IntPtr GetModuleHandle(string? name) => GetModuleHandleW(name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        int exStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandleW(string? name);
}
