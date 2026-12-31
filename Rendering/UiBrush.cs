/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio.Rendering;

/// <summary>
/// Единый источник цветов для окон и панелей, которые строятся кодом:
/// активная тема SiaGlobe.UI.Kit и её цветовые пресеты (web/color-presets/*.json).
/// Так диалоги и предпросмотр одинаково читаемы в светлой и тёмной теме.
/// </summary>
public static class UiBrush
{
    public static bool IsDark => Application.Current?.RequestedThemeVariant == ThemeVariant.Dark;

    public static IBrush Bg => Br("ThBgBrush");

    public static IBrush Surface => Br("ThPanelBrush");

    public static IBrush Border => Br("ThLineBrush");

    public static IBrush Text => Br("ThTextBrush");

    public static IBrush Muted => Br("ThMutedBrush");

    public static IBrush Accent => Br("ThAccentBrush");

    public static IBrush OnAccent => Br("ThAccentTextBrush");

    public static IBrush Secondary => Br("ThPanelAltBrush");

    /// <summary>Кисть по имени роли формы: старый текст XAML/кода продолжает работать.</summary>
    public static IBrush Res(string key, string fallback = "#7C8AA0") => key switch
    {
        "SurfaceBackground" or "ChromeBackground" or "CardBg" => Br("ThPanelBrush"),
        "StatusBackground" or "SecondaryBackground" or "ChipBackground" or "ToolHover" or "ToolboxHover" or "ToolPressed" => Br("ThPanelAltBrush"),
        "AppBackground" or "CanvasBackdrop" => Br("ThBgBrush"),
        "BorderBrushSoft" or "DividerBrush" or "CardBorder" or "InputBorder" => Br("ThLineBrush"),
        "TextPrimary" or "TextSecondary" or "InputForeground" => Br("ThTextBrush"),
        "TextMuted" => Br("ThMutedBrush"),
        "AccentBrush" or "SelectionBrush" => Br("ThAccentBrush"),
        "AccentHoverBrush" => Br("ThAccentHoverBrush"),
        "OnAccentBrush" => Br("ThAccentTextBrush"),
        "SuccessForeground" => Br("ThGreenBrush"),
        "DangerForeground" => Br("ThAlarmBrush"),
        "WarningForeground" => Br("ThWarnBrush"),
        _ => new SolidColorBrush(Color.TryParse(fallback, out var parsed) ? parsed : Colors.Gray)
    };

    /// <summary>
    /// Диалог, построенный кодом: своя тема и фон из палитры кита.
    /// Не зависит от того, какую тему приложения выставил другой код.
    /// </summary>
    public static void Apply(Window window)
    {
        ThemeManager.ApplyWindow(window);
    }

    private static IBrush Br(string key) => ThemeManager.Br(key);

    public static Color ContrastFor(Color background)
    {
        var luminance = (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B) / 255.0;
        return luminance > 0.56 ? Color.Parse("#0B1220") : Colors.White;
    }
}
