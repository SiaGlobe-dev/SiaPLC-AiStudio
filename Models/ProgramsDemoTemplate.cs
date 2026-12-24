/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SiaPLC.AiStudio.Models;

/// <summary>
/// Шаблон конфигурации программ (Standards/Templates/*.json).
/// Начало работы: ИИ предлагает карточки, колхозник смотрит пример и ставит «Хочу такой».
/// </summary>
public sealed class ProgramsDemoTemplate
{
    [JsonPropertyName("format")] public string Format { get; set; } = string.Empty;
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("level")] public string Level { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("bullets")] public List<string> Bullets { get; set; } = new();
    [JsonPropertyName("mode")] public string Mode { get; set; } = "presets";
    [JsonPropertyName("queue")] public bool Queue { get; set; }

    /// <summary>Типы устройств, для которых годится шаблон ("autoclave", "greenhouse", ...).
    /// Пусто — универсальный шаблон, показывается всем проектам.</summary>
    [JsonPropertyName("devices")] public List<string> Devices { get; set; } = new();

    /// <summary>Файл-источник (заполняет ProgramsDemoService при чтении папки).</summary>
    [JsonIgnore] public string SourceFile { get; set; } = string.Empty;

    /// <summary>Версия для показа: JSON-значение version + имя файла.</summary>
    [JsonIgnore] public string SourceText =>
        (SourceFile.Length > 0 ? SourceFile : "(нет файла)") + " · v" + Version;

    [JsonIgnore] public string DevicesLabel =>
        Devices.Count == 0 ? "универсальный" : string.Join(" · ", Devices.Select(ProgramsDemoLabel.Device));

    [JsonPropertyName("fields")] public List<DemoField> Fields { get; set; } = new();
    [JsonPropertyName("purgeProfiles")] public List<DemoPurgeProfile> PurgeProfiles { get; set; } = new();
    [JsonPropertyName("settings")] public List<DemoSetting> Settings { get; set; } = new();
    [JsonPropertyName("steps")] public List<DemoStep> Steps { get; set; } = new();
    [JsonPropertyName("programs")] public List<DemoProgram> Programs { get; set; } = new();
    [JsonPropertyName("groups")] public List<DemoGroup> Groups { get; set; } = new();
    [JsonPropertyName("queueExample")] public List<DemoQueueStep> QueueExample { get; set; } = new();
}

public sealed class DemoField
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("unit")] public string Unit { get; set; } = string.Empty;
    [JsonPropertyName("hint")] public string Hint { get; set; } = string.Empty;
}

public sealed class DemoPurgeProfile
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("cutoff")] public double Cutoff { get; set; }
    [JsonPropertyName("holdMin")] public double HoldMin { get; set; }
    [JsonPropertyName("valve")] public bool Valve { get; set; }
}

public sealed class DemoSetting
{
    [JsonPropertyName("tag")] public string Tag { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("unit")] public string Unit { get; set; } = string.Empty;
    [JsonPropertyName("value")] public JsonElement Value { get; set; }
    [JsonPropertyName("options")] public List<JsonElement> Options { get; set; } = new();
}

public sealed class DemoStep
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("desc")] public string Desc { get; set; } = string.Empty;
}

public sealed class DemoProgram
{
    /// <summary>Стабильный id программы (p1, p2, …): на него ссылаются группы и очередь.</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("no")] public int No { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("temp")] public double Temp { get; set; }
    [JsonPropertyName("holdMin")] public double HoldMin { get; set; }
    [JsonPropertyName("purge")] public string Purge { get; set; } = "default";
    [JsonPropertyName("load")] public string Load { get; set; } = string.Empty;
}

public sealed class DemoGroup
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>Ссылки на программы по стабильному id — так группа не ломается при удалении строки.</summary>
    [JsonPropertyName("programIds")] public List<string> ProgramIds { get; set; } = new();

    /// <summary>Старый формат: номера программ 1..N. Читается, но больше не пишется.</summary>
    [JsonPropertyName("programs")] public List<int> Programs { get; set; } = new();
}

public sealed class DemoQueueStep
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("profile")] public string Profile { get; set; } = string.Empty;

    /// <summary>Ссылка на программу по id (новый формат).</summary>
    [JsonPropertyName("programId")] public string ProgramId { get; set; } = string.Empty;

    /// <summary>Старый формат: номер программы. Читается, но больше не пишется.</summary>
    [JsonPropertyName("programNo")] public int ProgramNo { get; set; }
}

/// <summary>
/// Утверждённый набор программ проекта (projects/&lt;id&gt;/programs.json).
/// Пишет только студия по кнопке «Хочу такой»; файл — источник истины для buildGate.
/// Старые файлы без format/status (siaplc/programs-choice/1) читаются как утверждённые.
/// </summary>
public sealed class ProgramsDemoChoice
{
    [JsonPropertyName("format")] public string Format { get; set; } = string.Empty;
    [JsonPropertyName("templateId")] public string TemplateId { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; }
    [JsonPropertyName("approvedAt")] public string ApprovedAt { get; set; } = string.Empty;
    [JsonPropertyName("approvedBy")] public string ApprovedBy { get; set; } = string.Empty;
    [JsonPropertyName("templateVersion")] public int TemplateVersion { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
}
