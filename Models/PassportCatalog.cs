/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Каталог паспортов: типы оборудования и логики, которые объявлены в стандарте.
/// Пустой каталог — стандарт ещё не выбран или не прочитан.
/// </summary>
public sealed class PassportCatalog
{
    public static readonly PassportCatalog Empty = new();

    public PassportCatalog(
        IReadOnlyDictionary<string, Passport>? hardware = null,
        IReadOnlyDictionary<string, Passport>? logic = null)
    {
        Hardware = hardware ?? new Dictionary<string, Passport>(StringComparer.OrdinalIgnoreCase);
        Logic = logic ?? new Dictionary<string, Passport>(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyDictionary<string, Passport> Hardware { get; }

    public IReadOnlyDictionary<string, Passport> Logic { get; }

    public bool IsEmpty => Hardware.Count == 0 && Logic.Count == 0;

    public int Count => Hardware.Count + Logic.Count;

    public bool IsHardwareSupported(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Hardware.ContainsKey(id);

    public bool IsLogicSupported(string? id) =>
        !string.IsNullOrWhiteSpace(id) && Logic.ContainsKey(id);
}
