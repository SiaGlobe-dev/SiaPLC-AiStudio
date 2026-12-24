/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Services;

/// <summary>Подтверждение действия у человека. ViewModel не создаёт окна сам.</summary>
public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string title, string message);
}
