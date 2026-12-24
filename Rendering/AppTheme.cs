/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SiaPLC.AiStudio.Rendering;

/// <summary>Семантические кисти SiaPLC-AiStudio для карточек, статусов и кнопок.</summary>
public static class AppTheme
{
    public static readonly IBrush SuccessBrush = new SolidColorBrush(Color.Parse("#2E9E5B"));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#DE8700"));
    public static readonly IBrush DangerBrush = new SolidColorBrush(Color.Parse("#D9483B"));
    public static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#0050FA"));

    /// <summary>
    /// Второстепенный текст: берём из ресурсов текущей темы, чтобы на тёмном фоне
    /// он не превращался в чёрный и не пропадал. Нет ресурса — серый по умолчанию.
    /// </summary>
    public static IBrush MutedBrush => Resolve("TextMuted", "#7C8AA0");

    /// <summary>Акцент: из палитры пресета (в тёмной теме он светлее).</summary>
    public static IBrush AccentBrush => Resolve("AccentBrush", "#0050FA");

    private static IBrush Resolve(string key, string fallback)
    {
        if (Application.Current is { } app
            && app.TryFindResource(key, out var value)
            && value is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Color.Parse(fallback));
    }
}
