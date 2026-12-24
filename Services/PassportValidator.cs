/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Проверка IR по каталогу паспортов. Ошибки блокируют генерацию,
/// предупреждения показываются, но генерацию не останавливают.
/// </summary>
public static class PassportValidator
{
    public static PassportValidation Validate(JsonNode? ir, PassportCatalog catalog)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        CheckKind(ir?["hardware"] as JsonArray, "hardware", catalog, errors, warnings);
        CheckKind(ir?["logic"] as JsonArray, "logic", catalog, errors, warnings);

        return new PassportValidation(errors, warnings);
    }

    private static void CheckKind(
        JsonArray? items,
        string kind,
        PassportCatalog catalog,
        List<string> errors,
        List<string> warnings)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items ?? new JsonArray())
        {
            if (item is null)
            {
                continue;
            }

            var instanceId = Text(item, "id");
            if (instanceId.Length > 0)
            {
                if (seen.TryGetValue(instanceId, out var count))
                {
                    seen[instanceId] = count + 1;
                    errors.Add("повтор id " + instanceId + " в " + kind);
                }
                else
                {
                    seen[instanceId] = 1;
                }
            }

            var passportId = Text(item, "passport");
            if (passportId.Length == 0)
            {
                errors.Add((instanceId.Length == 0 ? kind : instanceId) + ": не указан паспорт");
                continue;
            }

            var own = kind == "hardware" ? catalog.Hardware : catalog.Logic;
            var other = kind == "hardware" ? catalog.Logic : catalog.Hardware;

            if (!own.TryGetValue(passportId, out var passport))
            {
                if (other.ContainsKey(passportId))
                {
                    errors.Add(passportId + ": паспорт " + (kind == "hardware" ? "logic" : "hardware")
                               + " использован как " + kind);
                }
                else
                {
                    errors.Add(passportId + ": паспорта нет в каталоге " + kind);
                }

                continue;
            }

            var version = Text(item, "version");
            if (version.Length > 0
                && passport.Version.Length > 0
                && !string.Equals(version, passport.Version, StringComparison.Ordinal))
            {
                warnings.Add(Label(instanceId, passportId) + ": версия в IR " + version
                             + ", в каталоге " + passport.Version);
            }

            CheckParameters(item, instanceId, passportId, passport, warnings);
        }
    }

    private static void CheckParameters(
        JsonNode item,
        string instanceId,
        string passportId,
        Passport passport,
        List<string> warnings)
    {
        var label = Label(instanceId, passportId);
        var parameters = item["parameters"] as JsonObject;

        if (parameters is not null)
        {
            foreach (var pair in parameters)
            {
                if (!passport.Parameters.ContainsKey(pair.Key))
                {
                    warnings.Add(label + ": параметр «" + pair.Key + "» не объявлен в паспорте");
                }
            }
        }

        foreach (var spec in passport.Parameters.Values)
        {
            if (spec.HasDefault)
            {
                continue;
            }

            var value = parameters is not null
                        && parameters.TryGetPropertyValue(spec.Name, out var node)
                ? node
                : null;

            if (value is null)
            {
                warnings.Add(label + ": не задан обязательный параметр «" + spec.Name + "»");
            }
        }
    }

    private static string Label(string instanceId, string passportId) =>
        instanceId.Length == 0 ? passportId : instanceId + " (" + passportId + ")";

    private static string Text(JsonNode? node, string key)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<string>();
            }
            catch
            {
                return value.ToJsonString();
            }
        }

        return string.Empty;
    }
}
