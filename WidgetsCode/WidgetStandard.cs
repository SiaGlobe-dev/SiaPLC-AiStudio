/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Widgets;

/// <summary>
/// Единый стандарт виджета: паспорт 2.0.
/// Смысловые параметры (title, unit, min, max, warnHigh, alarmHigh, decimals)
/// и оформление (surface, accent). Идентификатор — читаемый id + uid,
/// статус — draft / verified / approved с отпечатком approvedHash.
/// </summary>
public static class WidgetStandard
{
    public const string Current = "2.0";

    private static readonly JsonSerializerOptions Canonical = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string ShortHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))
            .ToLowerInvariant()[..16];

    /// <summary>Отпечаток вёрстки: widget.html + паспорт без approvedHash.</summary>
    public static string Hash(string directory, JsonObject root)
    {
        var clean = (JsonObject)root.DeepClone();
        clean.Remove("approvedHash");
        clean.Remove("approvedAt");
        clean.Remove("stale");

        var htmlPath = Path.Combine(directory, "widget.html");
        var html = File.Exists(htmlPath) ? File.ReadAllBytes(htmlPath) : Array.Empty<byte>();
        var json = Encoding.UTF8.GetBytes(clean.ToJsonString(Canonical));

        var buffer = new byte[html.Length + 1 + json.Length];
        Buffer.BlockCopy(html, 0, buffer, 0, html.Length);
        buffer[html.Length] = 0x1f;
        Buffer.BlockCopy(json, 0, buffer, html.Length + 1, json.Length);

        return Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant()[..16];
    }

    /// <summary>Достраивает паспорт до стандарта 2.0 (в памяти; на диск — при записи).</summary>
    public static void Normalize(JsonObject root, string path, string directory)
    {
        var demo = root["demo"] as JsonObject;
        if (root["params"] is not JsonObject parameters)
        {
            parameters = new JsonObject();
            root["params"] = parameters;
        }

        if (!parameters.ContainsKey("title"))
        {
            var demoTitle = Text(demo, "title");
            parameters["title"] = demoTitle.Length > 0 ? demoTitle : Text(root, "name");
        }

        if (!parameters.ContainsKey("unit"))
        {
            parameters["unit"] = Text(demo, "unit");
        }

        if (!parameters.ContainsKey("min"))
        {
            parameters["min"] = Number(demo, "min") ?? 0;
        }

        if (!parameters.ContainsKey("max"))
        {
            parameters["max"] = Number(demo, "max") ?? 100;
        }

        if (!parameters.ContainsKey("warnHigh"))
        {
            parameters["warnHigh"] = Number(demo, "warn") ?? Number(demo, "warnHigh");
        }

        if (!parameters.ContainsKey("alarmHigh"))
        {
            parameters["alarmHigh"] = Number(demo, "alarm") ?? Number(demo, "alarmHigh");
        }

        if (!parameters.ContainsKey("decimals"))
        {
            parameters["decimals"] = 0;
        }

        if (!parameters.ContainsKey("surface"))
        {
            parameters["surface"] = "card";
        }

        if (!parameters.ContainsKey("accent"))
        {
            parameters["accent"] = "auto";
        }

        if (!root.ContainsKey("uid"))
        {
            root["uid"] = ShortHash(path + "|sia");
        }

        if (!root.ContainsKey("version"))
        {
            root["version"] = "1.0";
        }

        var standard = Text(root, "standard");
        root["standard"] = standard.Length > 0 ? standard : "1.0";

        var status = Text(root, "status");
        if (status.Length == 0)
        {
            status = "draft";
        }

        if (status == "ready")
        {
            status = "verified";
        }

        var approvedHash = Text(root, "approvedHash");
        var stale = false;
        if (status == "approved")
        {
            if (approvedHash.Length == 0)
            {
                status = "draft";
            }
            else if (!approvedHash.Equals(Hash(directory, root), StringComparison.OrdinalIgnoreCase))
            {
                status = "draft";
                stale = true;
            }
        }

        root["status"] = status;
        root["stale"] = stale;
    }

    /// <summary>Убирает служебное поле перед записью паспорта на диск.</summary>
    public static void CleanForDisk(JsonObject root) => root.Remove("stale");

    private static string Text(JsonObject? source, string name)
    {
        if (source?[name] is JsonValue value && value.TryGetValue<string>(out var text))
        {
            return text;
        }

        return string.Empty;
    }

    private static JsonNode? Number(JsonObject? source, string name)
    {
        var node = source?[name];
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out var number))
            {
                return Math.Abs(number % 1) < 0.000001 ? JsonValue.Create((long)Math.Round(number)) : JsonValue.Create(number);
            }

            if (value.TryGetValue<string>(out var text)
                && double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return Math.Abs(parsed % 1) < 0.000001 ? JsonValue.Create((long)Math.Round(parsed)) : JsonValue.Create(parsed);
            }
        }

        return null;
    }
}
