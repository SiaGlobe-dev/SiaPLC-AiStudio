/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Codegen;

/// <summary>
/// Профиль кодогенерации, который выбирается по декларативным данным проекта:
/// codegenKey паспорта оборудования/логики. Движок не должен знать id устройства.
/// </summary>
public interface IProjectCodegenProfile
{
    /// <summary>Ключ профиля, совпадает с codegenKey подходящего паспорта.</summary>
    string Key { get; }

    /// <summary>Подходит ли профиль чертежу по его паспортам.</summary>
    bool Matches(JsonNode? ir, PassportCatalog catalog);

    /// <summary>Сгенерировать проект.</summary>
    GeneratedProject Generate(
        CaseRepository repository,
        IPassportCatalogService passports,
        string? outputDirectory = null);
}
