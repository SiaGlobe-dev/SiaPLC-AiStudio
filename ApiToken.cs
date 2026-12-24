/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SiaPLC.AiStudio;

/// <summary>
/// Локальный ключ управляющего API. Основное место —
/// %LOCALAPPDATA%\SiaGlobe\SiaPLC-AiStudio\api.token.
/// Если процесс запущен службой без профиля, ключ ложится в data\api.token.
/// Один токен на запуск; внешние скрипты читают файл, страницы получают cookie.
/// </summary>
public static class ApiToken
{
    private static string? _path;

    public static string FilePath
    {
        get
        {
            if (_path is not null)
            {
                return _path;
            }

            foreach (var candidate in Candidates())
            {
                return candidate;
            }

            return Path.Combine(AppPaths.LocalDataRoot(), "api.token");
        }
    }

    public static string Value { get; } = Create();

    public static string SetCookie => "Sia-Token=" + Value + "; Path=/; SameSite=Strict; HttpOnly";

    public static bool Matches(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(token);
        var b = Encoding.UTF8.GetBytes(Value);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string FromCookie(string? cookie)
    {
        if (string.IsNullOrWhiteSpace(cookie))
        {
            return string.Empty;
        }

        foreach (var part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var text = part.Trim();
            if (text.StartsWith("Sia-Token=", StringComparison.OrdinalIgnoreCase))
            {
                return text["Sia-Token=".Length..];
            }
        }

        return string.Empty;
    }

    private static string Create()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

        foreach (var file in Candidates())
        {
            try
            {
                var folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                File.WriteAllText(file, token);
                _path = file;
                Program.Log("api token: " + file);
                return token;
            }
            catch (Exception ex)
            {
                Program.Log("api token (" + file + "): " + ex.Message);
            }
        }

        _path = Path.Combine(AppPaths.LocalDataRoot(), "api.token");
        return token;
    }

    private static IEnumerable<string> Candidates()
    {
        var list = new List<string>();

        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                list.Add(Path.Combine(local, "SiaGlobe", "SiaPLC-AiStudio", "api.token"));
            }
        }
        catch
        {
            // следующий кандидат
        }

        try
        {
            var profile = Environment.GetEnvironmentVariable("USERPROFILE");
            if (!string.IsNullOrWhiteSpace(profile)
                && !profile.Contains("systemprofile", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(Path.Combine(profile, "AppData", "Local", "SiaGlobe", "SiaPLC-AiStudio", "api.token"));
            }
        }
        catch
        {
            // следующий кандидат
        }

        list.Add(Path.Combine(AppPaths.LocalDataRoot(), "api.token"));
        return list;
    }
}
