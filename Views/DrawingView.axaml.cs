/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia.Controls;

namespace SiaPLC.AiStudio.Views;

/// <summary>
/// «Цифровой чертёж»: блоки, сигналы, монтаж и программы проекта одной схемой.
/// Реализация — HTML/CSS/JS в WebView2 (web/ir-blocks), данные — project.ir.json
/// через локальный сервер студии. Страница только читает данные.
/// </summary>
public partial class DrawingView : UserControl
{
    private readonly WebPageHost _page;

    public DrawingView()
    {
        InitializeComponent();
        _page = new WebPageHost(Host, "ir-blocks", "цифровой-чертёж", PageUrl);
    }

    /// <summary>Открыть/перечитать схему (вкладка выбрана или сменился проект).</summary>
    public void Reload() => _page.Reload();

    private static string PageUrl()
    {
        var caseId = App.Passports?.ProjectId ?? string.Empty;
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return string.Empty;
        }

        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "0";
        return StudioApi.Url("/ir-blocks/?case=" + Uri.EscapeDataString(caseId) + "&v=" + version);
    }
}
