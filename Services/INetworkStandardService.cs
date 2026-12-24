/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Services;

/// <summary>Стандарт сети: какие значения студия вшивает в прошивку при генерации.</summary>
public interface INetworkStandardService
{
    /// <summary>Файл стандарта рядом с программой: Standards\Network.json.</summary>
    string FilePath { get; }

    /// <summary>true — веб-панель требует логин и пароль (по умолчанию); false — только для стенда.</summary>
    bool WebAuth { get; }

    /// <summary>Причина последнего отказа записи.</summary>
    string LastError { get; }

    /// <summary>Записать флаг в стандарт сети; прошивка получит его при следующей генерации.</summary>
    bool SetWebAuth(bool enabled);
}
