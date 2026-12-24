/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Единственный канонический хеш IR — используется и в подписях утверждений
/// (answers.json → irHash), и в project.lock (irSha256). Считается по смысловым
/// блокам IR без презентационного ui и без workflow-метаданных: правка панели
/// не требует переутверждения, а изменение пинов/блоков/графа — требует.
/// </summary>
public static class IrHash
{
    public const string Algorithm = "ir-semantic-v1";

    public static string CanonicalHash(string sourceDirectory)
    {
        try
        {
            var path = Path.Combine(sourceDirectory, "project.ir.json");
            if (!File.Exists(path))
            {
                return "missing";
            }

            if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is not JsonObject ir)
            {
                return Sha256(File.ReadAllBytes(path));
            }

            ir.Remove("ui");
            ir.Remove("workflow");
            var canonical = ir.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = false,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            return Sha256(Encoding.UTF8.GetBytes(canonical));
        }
        catch
        {
            return "missing";
        }
    }

    private static string Sha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
