/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Каталог паспортов: стандарт из выбранной папки Standards\Passports
/// плюс прикладные паспорта текущего проекта из Projects\&lt;id&gt;\Passports.
/// </summary>
public interface IPassportCatalogService
{
    /// <summary>Прочитанный каталог (стандарт + проект).</summary>
    PassportCatalog Catalog { get; }

    /// <summary>Папка стандарта паспортов; пусто — пользователь ещё не выбрал.</summary>
    string Directory { get; }

    /// <summary>Папка паспортов проекта; пусто — проект не выбран или папки нет.</summary>
    string ProjectDirectory { get; }

    /// <summary>Id проекта, чьи паспорта догружены последними.</summary>
    string ProjectId { get; }

    bool IsConfigured { get; }

    /// <summary>Проблемы каталога: битые файлы, несовпадение kind/scope/имени, нет драйвера.</summary>
    IReadOnlyList<string> Problems { get; }

    /// <summary>Причина невозможности прочитать каталог (нет папки и т.п.).</summary>
    string LastError { get; }

    /// <summary>Перечитать каталог. projectId — чьи паспорта проекта догружать (autoclave…).</summary>
    void Reload(string? projectId = null);
}
