/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Выбранные пользователем пути: где лежат стандарты (паспорта, виджеты)
/// и где студия хранит секреты. Пустое значение — путь не выбран.
/// Модель — данные без формата и без UI.
/// </summary>
public sealed class StudioPaths
{
    public static readonly StudioPaths Empty = new();

    public string PassportsDirectory { get; init; } = string.Empty;

    public string WidgetsDirectory { get; init; } = string.Empty;

    public string SecretsPath { get; init; } = string.Empty;

    /// <summary>Папка проектов семейства (Projects), внутри — папки проектов по id.</summary>
    public string ProjectsDirectory { get; init; } = string.Empty;

    public bool IsEmpty =>
        PassportsDirectory.Length == 0
        && WidgetsDirectory.Length == 0
        && SecretsPath.Length == 0
        && ProjectsDirectory.Length == 0;

    public override string ToString() =>
        "паспорта: " + (PassportsDirectory.Length == 0 ? "—" : PassportsDirectory)
        + "; виджеты: " + (WidgetsDirectory.Length == 0 ? "—" : WidgetsDirectory)
        + "; секреты: " + (SecretsPath.Length == 0 ? "—" : SecretsPath)
        + "; проекты: " + (ProjectsDirectory.Length == 0 ? "—" : ProjectsDirectory);
}
