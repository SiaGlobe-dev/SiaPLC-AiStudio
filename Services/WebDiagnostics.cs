/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Счётчик ошибок JS из WebView2 (редактор интерфейса, HMI-предпросмотр).
/// Нужен и людям, и проверке: GET /api/web/js-errors отдаёт {count,last},
/// поэтому «тихие» ошибки страницы видны без открытия DevTools.
/// </summary>
public static class WebDiagnostics
{
    private static readonly object Gate = new();
    private static int _count;
    private static string _last = string.Empty;

    public static void Report(string where, string message)
    {
        lock (Gate)
        {
            _count++;
            _last = string.IsNullOrWhiteSpace(where) ? message : where + ": " + message;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            _count = 0;
            _last = string.Empty;
        }
    }

    public static object Snapshot()
    {
        lock (Gate)
        {
            return new { count = _count, last = _last };
        }
    }
}
