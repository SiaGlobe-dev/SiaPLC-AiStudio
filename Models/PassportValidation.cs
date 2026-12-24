/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Итог проверки IR по каталогу паспортов.
/// Errors блокируют генерацию, Warnings — показываются, но не мешают.
/// </summary>
public sealed class PassportValidation
{
    public static readonly PassportValidation OkValidation =
        new(Array.Empty<string>(), Array.Empty<string>());

    public PassportValidation(IReadOnlyList<string> errors, IReadOnlyList<string> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool Ok => Errors.Count == 0;

    public string Text => Ok
        ? Warnings.Count == 0
            ? "Все паспорта IR есть в каталоге"
            : "Предупреждения: " + string.Join("; ", Warnings)
        : "Нет паспорта: " + string.Join("; ", Errors);
}
