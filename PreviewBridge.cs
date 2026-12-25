/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio;

/// <summary>
/// Мост между HTTP-API (порт 48820) и окном программы: снимок предпросмотра,
/// геометрия окна и выбор устройства «Телефон / Планшет».
/// Заполняется окном при старте. Пока окна нет — методы API отвечают 503,
/// поэтому сервис можно поднимать и без интерфейса.
/// </summary>
public static class PreviewBridge
{
    /// <summary>Снимок видимой области предпросмотра в PNG. Аргумент — устройство или null.</summary>
    public static Func<string?, Task<byte[]>>? Capture { get; set; }

    /// <summary>Геометрия предпросмотра в JSON.</summary>
    public static Func<Task<string>>? GeometryJson { get; set; }

    /// <summary>Переключить устройство: phone / tablet. false — имя не распознано.</summary>
    public static Func<string, Task<bool>>? SetDevice { get; set; }

    /// <summary>Витринный кадр главного окна Studio: query → JSON ответа.</summary>
    public static Func<IReadOnlyDictionary<string, string>, string>? ShowcaseShot { get; set; }

    public static bool Ready => Capture is not null && GeometryJson is not null && SetDevice is not null;

    public static void Clear()
    {
        Capture = null;
        GeometryJson = null;
        SetDevice = null;
        ShowcaseShot = null;
    }
}
