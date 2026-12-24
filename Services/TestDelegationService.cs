/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Временный допуск ИИ для тестового режима. Это не человеческая подпись:
/// токен живёт ограниченное время, привязан к проекту и не даёт release.
/// </summary>
public sealed class TestDelegationRecord
{
    public string Id { get; set; } = string.Empty;
    public string Project { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string[] Permissions { get; set; } = Array.Empty<string>();
    public bool AllowSafety { get; set; }
    public bool Revoked { get; set; }
    public string TokenHash { get; set; } = string.Empty;
}

/// <summary>
/// Выдача и проверка тестовых допусков ИИ. На диске лежит только хеш токена;
/// сам токен показывается пользователю один раз и передаётся ИИ.
/// </summary>
public sealed class TestDelegationService
{
    public static TestDelegationService Shared { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _sync = new();

    public string RootDir => Path.Combine(AppPaths.LocalDataRoot(), "delegations");

    public (TestDelegationRecord Record, string Token) Create(
        string project,
        string subject,
        int hours,
        bool allowFlash,
        bool allowSafety)
    {
        if (string.IsNullOrWhiteSpace(project))
        {
            throw new ArgumentException("Не указан проект", nameof(project));
        }

        hours = Math.Clamp(hours, 1, 24);
        subject = string.IsNullOrWhiteSpace(subject) ? "ai" : subject.Trim();
        var now = DateTimeOffset.Now;
        var token = NewToken();
        var permissions = new List<string> { "answers", "generate" };
        if (allowFlash)
        {
            permissions.Add("flash-bench");
        }

        var record = new TestDelegationRecord
        {
            Id = "dlg_" + now.ToString("yyyyMMdd_HHmmss") + "_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant(),
            Project = project.Trim(),
            Subject = subject,
            CreatedAt = now,
            ExpiresAt = now.AddHours(hours),
            Permissions = permissions.ToArray(),
            AllowSafety = allowSafety,
            TokenHash = HashToken(token)
        };

        lock (_sync)
        {
            Directory.CreateDirectory(RootDir);
            Save(record);
            AppendAudit("выдан " + record.Id + " · " + record.Project + " · " + record.Subject +
                        " · до " + record.ExpiresAt.ToString("yyyy-MM-dd HH:mm:ss") +
                        (allowSafety ? " · safety" : "") +
                        (allowFlash ? " · flash" : ""));
        }

        return (record, token);
    }

    public TestDelegationRecord? ValidateToken(string token, string project, string permission)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var hash = HashToken(token);
        foreach (var record in LoadAll())
        {
            if (record.Revoked || record.ExpiresAt <= DateTimeOffset.Now)
            {
                continue;
            }

            if (!string.Equals(record.Project, project, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(record.TokenHash, hash, StringComparison.Ordinal))
            {
                continue;
            }

            if (permission.Length > 0 && !record.Permissions.Contains(permission))
            {
                continue;
            }

            return record;
        }

        return null;
    }

    public TestDelegationRecord? FindById(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return LoadAll().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
    }

    public bool IsActive(TestDelegationRecord? record, string? permission = null) =>
        record is not null
        && !record.Revoked
        && record.ExpiresAt > DateTimeOffset.Now
        && (permission is null || record.Permissions.Contains(permission));

    public IReadOnlyList<TestDelegationRecord> List(string? project = null)
    {
        return LoadAll()
            .Where(x => project is null || string.Equals(x.Project, project, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.CreatedAt)
            .ToArray();
    }

    public bool Revoke(string id, string? project = null)
    {
        lock (_sync)
        {
            var record = LoadAll().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.Ordinal));
            if (record is null || (project is not null && !string.Equals(record.Project, project, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            record.Revoked = true;
            Save(record);
            AppendAudit("отозван " + record.Id + " · " + record.Project);
            return true;
        }
    }

    private IReadOnlyList<TestDelegationRecord> LoadAll()
    {
        try
        {
            if (!Directory.Exists(RootDir))
            {
                return Array.Empty<TestDelegationRecord>();
            }

            var result = new List<TestDelegationRecord>();
            foreach (var file in Directory.EnumerateFiles(RootDir, "*.json"))
            {
                try
                {
                    var record = JsonSerializer.Deserialize<TestDelegationRecord>(File.ReadAllText(file));
                    if (record is not null && record.Id.Length > 0)
                    {
                        result.Add(record);
                    }
                }
                catch
                {
                    // повреждённый файл не должен ронять проверку остальных
                }
            }

            return result;
        }
        catch
        {
            return Array.Empty<TestDelegationRecord>();
        }
    }

    private void Save(TestDelegationRecord record)
    {
        Directory.CreateDirectory(RootDir);
        var path = Path.Combine(RootDir, record.Id + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(record, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private void AppendAudit(string line)
    {
        try
        {
            Directory.CreateDirectory(RootDir);
            File.AppendAllText(Path.Combine(RootDir, "delegations.log"),
                "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + line + Environment.NewLine,
                new UTF8Encoding(false));
        }
        catch
        {
            // журнал не должен мешать выдаче/отзыву
        }
    }

    private static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
