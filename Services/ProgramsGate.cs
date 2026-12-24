/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// buildGate по программам: пока человек не поставил «Хочу такой» на вкладке
/// «Демонстрация примеров», прошивка не собирается — как и без утверждённых ответов.
///
/// Источник истины — programs.json в папке проекта. Его пишет только студия
/// (клик человека); IR лишь объявляет, что проект работает на программах
/// (sourcePrograms / approvals.programs). Флаг approved в IR разрешением не является:
/// правка IR не должна открывать сборку и не должна её закрывать, если человек
/// уже выбрал шаблон.
///
/// Статусы:
///   нет файла        → «программы не утверждены»;
///   status=approved  → разрешено (с проверкой, что шаблон не обновился);
///   status=cancelled → «выбор отменён»;
///   templateVersion < версии шаблона в Standards/Templates → «Устарело».
/// </summary>
public static class ProgramsGate
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static ProgramsGateResult Evaluate(CaseRepository repository)
    {
        var reasons = new List<string>();
        var file = Path.Combine(repository.SourceDirectory, ProgramsDemoService.FileName);

        var declared = false;
        try
        {
            declared = DeclaresPrograms(repository.Ir);
        }
        catch (Exception exception)
        {
            reasons.Add("программы: IR не прочитан: " + exception.Message);
        }

        // Файл уже сам по себе означает, что проект работает на программах.
        var required = declared || File.Exists(file);
        if (!required)
        {
            return new ProgramsGateResult(false, false, string.Empty, 0, reasons);
        }

        if (!File.Exists(file))
        {
            reasons.Add("программы не утверждены: нет " + ProgramsDemoService.FileName +
                        " — вкладка «Демонстрация примеров» → «Хочу такой»");
            return new ProgramsGateResult(true, false, string.Empty, 0, reasons);
        }

        var templateId = string.Empty;
        var storedVersion = 0;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject artifact)
            {
                reasons.Add("программы: " + ProgramsDemoService.FileName + " — не JSON-объект");
                return new ProgramsGateResult(true, false, string.Empty, 0, reasons);
            }

            var status = Text(artifact, "status");
            templateId = Text(artifact, "templateId");
            storedVersion = Number(artifact, "templateVersion");

            // Файл старого формата (siaplc/programs-choice/1) статуса не имел —
            // в нём лежал только templateId, и это уже было утверждение.
            if (status.Length > 0
                && !string.Equals(status, ProgramsDemoService.ArtifactStatusApproved, StringComparison.OrdinalIgnoreCase))
            {
                reasons.Add("программы: статус «" + status + "» — нужно утверждение («Хочу такой»)");
                return new ProgramsGateResult(true, false, templateId, storedVersion, reasons);
            }

            if (templateId.Length == 0)
            {
                reasons.Add("программы: в " + ProgramsDemoService.FileName + " нет templateId");
                return new ProgramsGateResult(true, false, string.Empty, 0, reasons);
            }

            var template = new ProgramsDemoService()
                .LoadAll()
                .FirstOrDefault(item => string.Equals(item.Id, templateId, StringComparison.OrdinalIgnoreCase));
            if (template is null)
            {
                reasons.Add("программы: шаблон «" + templateId + "» не найден в Standards/Templates");
            }
            else if (storedVersion > 0 && template.Version > storedVersion)
            {
                reasons.Add("программы: шаблон «" + templateId + "» обновлён до v" + template.Version +
                            " — выберите «Хочу такой» заново");
            }
            else
            {
                // Утверждённый шаблон не должен применяться к чужому устройству:
                // иначе в теплице окажутся программы автоклава. Проверяем только когда
                // тип проекта вообще определён — старые проекты без deviceKind не блокируем.
                var projectKind = ProgramsDemoService.ResolveProjectKind(repository.CaseId);
                if (projectKind.Length > 0 && !ProgramsDemoService.IsForProject(template, projectKind))
                {
                    reasons.Add("программы: шаблон «" + templateId + "» для другого устройства (" +
                                template.DevicesLabel + "), а проект — " +
                                Models.ProgramsDemoLabel.Device(projectKind));
                }
            }
        }
        catch (Exception exception)
        {
            reasons.Add("программы: " + ProgramsDemoService.FileName + " не прочитан: " + exception.Message);
        }

        var approved = reasons.Count == 0;
        Program.Log("programs: required=" + required + ", approved=" + approved +
                    ", template=" + (templateId.Length > 0 ? templateId : "(нет)") +
                    (reasons.Count > 0 ? ", причины: " + string.Join("; ", reasons) : string.Empty));
        return new ProgramsGateResult(true, approved, templateId, storedVersion, reasons);
    }

    /// <summary>IR объявляет работу на программах (это не утверждение, только требование).</summary>
    private static bool DeclaresPrograms(JsonNode? ir)
    {
        if (ir is not JsonObject root)
        {
            return false;
        }

        if (root["sourcePrograms"] is not null)
        {
            return true;
        }

        return root["approvals"] is JsonObject approvals && approvals["programs"] is not null;
    }

    private static string Text(JsonObject node, string name) =>
        node[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : string.Empty;

    private static int Number(JsonObject node, string name)
    {
        if (node[name] is not JsonValue value)
        {
            return 0;
        }

        if (value.TryGetValue<int>(out var integer))
        {
            return integer;
        }

        return value.TryGetValue<double>(out var real) ? (int)Math.Round(real) : 0;
    }
}

/// <summary>Итог гейта программ: нужен ли он проекту и чем именно закрыт.</summary>
public sealed record ProgramsGateResult(
    bool Required,
    bool Approved,
    string TemplateId,
    int TemplateVersion,
    IReadOnlyList<string> Reasons);
