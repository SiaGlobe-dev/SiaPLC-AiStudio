/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Ручное утверждение ответов человеком. Только кнопка «Утвердить» в студии пишет
/// approved-маркеры в answers.json; ИИ и кодогенератор этого делать не могут.
///
/// Ключ подписи на диске хранится только зашифрованным Windows DPAPI (привязка
/// к пользователю и машине + энтропия программы), открытым — только в памяти.
/// Подпись v2 — HMAC-SHA256 и покрывает id вопроса, текст ответа и хеши
/// project.ir.json и паспортов: правка IR/паспортов делает подпись недействительной
/// и требует повторного ручного утверждения.
/// </summary>
public static class UiApproval
{
    public const string ApprovedBy = "SiaPLC-AiStudio.UI";
    public const int SignatureVersion = 2;

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SiaPLC-AiStudio/ui-approval/v2");
    private static readonly object KeyLock = new();
    private static string? _cachedKey;

    /// <summary>Ключ машины: %LOCALAPPDATA%\SiaPLC-AiStudio\ui-approval.key (DPAPI).</summary>
    public static string KeyFile => Path.Combine(AppPaths.LocalDataRoot(), "ui-approval.key");

    public static string MachineKey()
    {
        lock (KeyLock)
        {
            if (_cachedKey is not null)
            {
                return _cachedKey;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
                if (File.Exists(KeyFile))
                {
                    try
                    {
                        var encrypted = File.ReadAllText(KeyFile).Trim();
                        if (encrypted.Length > 0)
                        {
                            var key = Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(encrypted)));
                            if (key.Length >= 32)
                            {
                                _cachedKey = key;
                                return _cachedKey;
                            }
                        }
                    }
                    catch
                    {
                        // Испорченный/старый DPAPI-блок: ключ будет создан заново,
                        // старые подписи это сознательно аннулирует.
                    }
                }

                _cachedKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                var protectedKey = Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(_cachedKey)));
                File.WriteAllText(KeyFile, protectedKey, new UTF8Encoding(false));
                return _cachedKey;
            }
            catch
            {
                // DPAPI недоступен — ключ живёт только в памяти текущего процесса.
                _cachedKey ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                return _cachedKey;
            }
        }
    }

    /// <summary>Подпись v2: HMAC-SHA256(id | ответ | хеш IR | хеш паспортов).</summary>
    public static string Sign(string questionId, string answerText, string irHash, string passportsHash)
    {
        var payload = string.Join(
            "\n",
            "sia-approval-v2",
            (questionId ?? string.Empty).Trim(),
            (answerText ?? string.Empty).Trim(),
            (irHash ?? string.Empty).Trim(),
            (passportsHash ?? string.Empty).Trim());
        using var hmac = new HMACSHA256(Convert.FromHexString(MachineKey()));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    /// <summary>Ответ утверждён человеком по текущим IR и паспортам (подпись v2).</summary>
    public static bool IsHumanApproved(
        JsonNode? answerNode,
        string questionId,
        string answerText,
        string irHash,
        string passportsHash)
    {
        if (answerNode is not JsonObject node)
        {
            return false;
        }

        if (!string.Equals(Text(node, "approvedBy"), ApprovedBy, StringComparison.Ordinal)
            || Text(node, "approvedAt").Length == 0
            || Number(node, "signatureVersion") != SignatureVersion)
        {
            return false;
        }

        var signature = Text(node, "uiSignature");
        if (signature.Length == 0
            || !string.Equals(Text(node, "irHash"), irHash ?? string.Empty, StringComparison.Ordinal)
            || !string.Equals(Text(node, "passportsHash"), passportsHash ?? string.Empty, StringComparison.Ordinal))
        {
            return false;
        }

        var expected = Sign(questionId, answerText, irHash, passportsHash);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(signature));
    }

    /// <summary>Старое утверждение (v1) — требует повторного ручного утверждения.</summary>
    public static bool IsStaleApproval(JsonNode? answerNode)
    {
        if (answerNode is not JsonObject node)
        {
            return false;
        }

        return string.Equals(Text(node, "approvedBy"), ApprovedBy, StringComparison.Ordinal)
               && (Number(node, "signatureVersion") != SignatureVersion
                   || Text(node, "uiSignature").Length == 0);
    }

    /// <summary>Проставить ручное утверждение в узел ответа (вызывается только из UI-команды).</summary>
    public static void MarkApproved(
        JsonObject node,
        string questionId,
        string answerText,
        bool safetyConfirmed,
        string irHash,
        string passportsHash)
    {
        node["status"] = "approved";
        node["answer"] = answerText;
        node["approvedBy"] = ApprovedBy;
        node["approvedAt"] = DateTimeOffset.Now.ToString("O");
        node["signatureVersion"] = SignatureVersion;
        node["irHash"] = irHash ?? string.Empty;
        node["passportsHash"] = passportsHash ?? string.Empty;
        node["uiSignature"] = Sign(questionId, answerText, irHash, passportsHash);
        if (safetyConfirmed)
        {
            node["safetyConfirmed"] = true;
        }
    }

    /// <summary>
    /// Хеши IR и паспортов проекта — то, что покрывает подпись.
    /// Хеш IR считается по смысловым блокам (board/hardware/logic/...),
    /// БЕЗ презентационного ui: правка панели не должна требовать переутверждения,
    /// а изменение пинов, блоков и оборудования — должна.
    /// </summary>
    public static (string IrHash, string PassportsHash) ProjectHashes(CaseRepository repository)
    {
        var passports = new[] { "passports.json", "passports.proposed.json" }
            .Select(name => ReadBytes(repository.SourceDirectory, name))
            .ToArray();
        return (IrHash.CanonicalHash(repository.SourceDirectory), HashFiles(passports));
    }

    /// <summary>
    /// buildGate: все блокирующие вопросы утверждены человеком в интерфейсе студии
    /// по ТЕКУЩИМ IR и паспортам. Единственная точка проверки — HardwareService.FlashAsync;
    /// генерация при этом разрешена только как черновик.
    /// </summary>
    public static BuildApproval Evaluate(CaseRepository repository)
    {
        var reasons = new List<string>();
        var blocking = new List<string>();
        var (irHash, passportsHash) = ProjectHashes(repository);

        try
        {
            if (repository.Requirements?["openQuestions"] is JsonArray questions)
            {
                foreach (var question in questions.OfType<JsonObject>())
                {
                    var id = Text(question, "id");
                    if (id.Length > 0 && Flag(question, "blocking"))
                    {
                        blocking.Add(id);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            reasons.Add("requirements.json не прочитан: " + ex.Message);
        }

        if (blocking.Count == 0)
        {
            reasons.Add("в requirements.json нет блокирующих вопросов — нечего утверждать");
        }

        var approved = 0;
        var wrong = new List<string>();
        var stale = new List<string>();
        var answers = repository.AnswersRoot["answers"] as JsonArray;
        foreach (var id in blocking)
        {
            var answerNode = answers?
                .OfType<JsonObject>()
                .FirstOrDefault(node => string.Equals(Text(node, "questionId"), id, StringComparison.Ordinal));
            var answerText = answerNode is null ? string.Empty : Text(answerNode, "answer");
            if (answerNode is not null
                && IsHumanApproved(answerNode, id, answerText, irHash, passportsHash))
            {
                approved++;
            }
            else
            {
                wrong.Add(id);
                if (IsStaleApproval(answerNode))
                {
                    stale.Add(id);
                }
            }
        }

        if (stale.Count > 0)
        {
            reasons.Add("утверждение устарело (v1 или изменились IR/паспорта): " + string.Join(", ", stale));
        }

        if (wrong.Count > 0)
        {
            reasons.Add("не утверждены человеком: " + string.Join(", ", wrong));
        }

        // Программы — отдельный утверждаемый артефакт проекта (programs.json).
        // Единственный способ открыть этот гейт — галочка «Хочу такой» в студии.
        var programs = ProgramsGate.Evaluate(repository);
        foreach (var reason in programs.Reasons)
        {
            if (!reasons.Contains(reason))
            {
                reasons.Add(reason);
            }
        }

        return new BuildApproval(
            reasons.Count == 0 && blocking.Count > 0,
            approved,
            blocking.Count,
            reasons,
            programs.Required,
            programs.Approved);
    }

    private static byte[]? ReadBytes(string directory, string name)
    {
        try
        {
            var path = Path.Combine(directory, name);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string HashFiles(IEnumerable<byte[]?> files)
    {
        using var sha = SHA256.Create();
        var builder = new StringBuilder();
        var any = false;
        foreach (var file in files)
        {
            if (file is null)
            {
                builder.Append("missing;");
                continue;
            }

            any = true;
            builder.Append(Convert.ToHexString(sha.ComputeHash(file))).Append(';');
        }

        if (!any)
        {
            return "missing";
        }

        return Convert.ToHexString(sha.ComputeHash(Encoding.ASCII.GetBytes(builder.ToString()))).ToLowerInvariant();
    }

    private static byte[] Protect(byte[] data)
    {
        var input = ToBlob(data);
        var entropy = ToBlob(Entropy);
        try
        {
            if (!CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, 0, out var output))
            {
                throw new CryptographicException("DPAPI: не удалось зашифровать ключ");
            }

            try
            {
                return FromBlob(output);
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            Marshal.FreeHGlobal(entropy.Data);
        }
    }

    private static byte[] Unprotect(byte[] data)
    {
        var input = ToBlob(data);
        var entropy = ToBlob(Entropy);
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, 0, out var output))
            {
                throw new CryptographicException("DPAPI: не удалось расшифровать ключ");
            }

            try
            {
                return FromBlob(output);
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            Marshal.FreeHGlobal(entropy.Data);
        }
    }

    private static NativeBlob ToBlob(byte[] data)
    {
        var blob = new NativeBlob
        {
            Length = data.Length,
            Data = data.Length == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(data.Length)
        };
        if (data.Length > 0)
        {
            Marshal.Copy(data, 0, blob.Data, data.Length);
        }

        return blob;
    }

    private static byte[] FromBlob(NativeBlob blob)
    {
        var result = new byte[blob.Length];
        if (blob.Length > 0)
        {
            Marshal.Copy(blob.Data, result, 0, blob.Length);
        }

        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref NativeBlob dataIn,
        string? description,
        ref NativeBlob entropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out NativeBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref NativeBlob dataIn,
        IntPtr description,
        ref NativeBlob entropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out NativeBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    private static string Text(JsonNode? node, string name) =>
        node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) && value is not null
            ? SafeString(value)
            : string.Empty;

    private static int Number(JsonNode? node, string name)
    {
        if (node is not JsonObject obj || !obj.TryGetPropertyValue(name, out var value) || value is null)
        {
            return 0;
        }

        try
        {
            return value.GetValue<int>();
        }
        catch
        {
            return 0;
        }
    }

    private static bool Flag(JsonNode? node, string name) =>
        node is JsonObject obj
        && obj.TryGetPropertyValue(name, out var value)
        && value is not null
        && value.GetValueKind() == System.Text.Json.JsonValueKind.True;

    private static string SafeString(JsonNode value)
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
}

/// <summary>Итог buildGate: что утверждено человеком и чего не хватает.</summary>
public sealed record BuildApproval(
    bool Allowed,
    int Approved,
    int Total,
    IReadOnlyList<string> Reasons,
    bool ProgramsRequired = false,
    bool ProgramsApproved = false);
