/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Паспорт оборудования или логики из каталога стандартов.
/// Данные без формата хранения: JSON разбирает сервис.
/// </summary>
public sealed class Passport
{
    public string Id { get; init; } = string.Empty;

    public string Kind { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    /// <summary>
    /// Роль паспорта: standard — универсальный стандарт, project — прикладной паспорт проекта.
    /// Обязан совпадать с местом файла (Standards\Passports или Projects\&lt;id&gt;\Passports).
    /// </summary>
    public string Scope { get; init; } = string.Empty;

    public string Version { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string CodegenKey { get; init; } = string.Empty;

    /// <summary>Человеческое объяснение для галереи карточек (необязательное).</summary>
    public HumanSpec? Human { get; init; }

    /// <summary>Физические контакты — только у hardware.</summary>
    public IReadOnlyList<TerminalSpec> Terminals { get; init; } = Array.Empty<TerminalSpec>();

    /// <summary>Логические входы — только у logic.</summary>
    public IReadOnlyList<PortSpec> Inputs { get; init; } = Array.Empty<PortSpec>();

    /// <summary>Логические выходы — только у logic.</summary>
    public IReadOnlyList<PortSpec> Outputs { get; init; } = Array.Empty<PortSpec>();

    public IReadOnlyDictionary<string, ParameterSpec> Parameters { get; init; } =
        new Dictionary<string, ParameterSpec>(StringComparer.Ordinal);

    public bool IsHardware => string.Equals(Kind, "hardware", StringComparison.Ordinal);
}

/// <summary>Текст карточки для человека: иконка, проблема, принцип, совет.</summary>
public sealed record HumanSpec(string Icon, string Problem, string How, string Tip);

/// <summary>Физический контакт устройства (vcc, gnd, adc, com…).</summary>
public sealed record TerminalSpec(string Id, string Kind, double? Voltage);

/// <summary>Логический порт блока: вход или выход с типом данных (bool, real, integer, string).</summary>
public sealed record PortSpec(string Id, string Type);

/// <summary>Объявление параметра паспорта: тип, значение по умолчанию, границы, варианты.</summary>
public sealed class ParameterSpec
{
    public string Name { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    /// <summary>Есть значение по умолчанию — параметр необязательный.</summary>
    public bool HasDefault { get; init; }

    public double? Min { get; init; }

    public double? Max { get; init; }

    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();
}
