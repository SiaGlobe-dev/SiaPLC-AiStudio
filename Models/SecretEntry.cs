/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Одна запись секретов студии: пароль, логин, ключ устройства.
/// Значение показывается только по явной просьбе; в API программы не попадает.
/// </summary>
public sealed class SecretEntry
{
    public string Id { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    /// <summary>Пароль или ключ: поле маскируется, пока пользователь не попросил показать.</summary>
    public bool IsSecret { get; init; }

    public string Value { get; init; } = string.Empty;
}
