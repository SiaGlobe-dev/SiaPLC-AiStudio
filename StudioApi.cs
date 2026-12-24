/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio;

/// <summary>
/// Один внешний адрес Studio: 48820. HMI и hardware-серверы слушают
/// случайные loopback-порты, а наружу выходят только через этот шлюз.
/// </summary>
public static class StudioApi
{
    public static int Port { get; set; } = 48820;

    public static bool Started { get; set; }

    public static int HmiPort { get; set; }

    public static int HardwarePort { get; set; }

    /// Активная панель виджетов: HMI показывает её вместо старого операторского экрана.
    public static string ActivePanelId { get; set; } = string.Empty;

    public static string BaseUrl => $"http://127.0.0.1:{Port}";

    public static string Url(string path) => BaseUrl + path;
}
