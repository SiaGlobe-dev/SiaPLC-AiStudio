/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Services;

/// <summary>Выбор папки в системном диалоге. UI-код знает только интерфейс.</summary>
public interface IFolderPickerService
{
    /// <summary>Вернуть выбранный путь или null, если пользователь отменил.</summary>
    Task<string?> PickFolderAsync(string title, string? startPath = null);
}
