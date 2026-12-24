/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json;

namespace SiaPLC.AiStudio.Hardware;

/// <summary>
/// Стандарт сети студии — одно правило на всю программу, а не на проект и не на ТЗ.
/// Файл лежит рядом с программой: Standards\Network.json.
///
/// bake = false (по умолчанию) — прошивка выходит БЕЗ сети: устройство поднимает
/// точку доступа, человек вводит сеть на странице WiFi в HMI, значения идут в NVS.
/// bake = true — при генерации в прошивку подставляются ssid/password из этого файла.
/// Снятие флага и повторная генерация обязаны перезаписать старые значения пустыми.
/// </summary>
public sealed record NetworkStandard(
    string Ssid,
    string Password,
    string WebUser,
    string WebPassword,
    bool WebAuth,
    bool Bake,
    string ApPassword,
    int FallbackMs)
{
    /// <summary>
    /// Стандарт сети: сначала папка Standards, выбранная в «Путях», затем рядом с exe.
    /// В debug-запуске exe лежит в bin\..., поэтому без первого пути настройки не находились
    /// и прошивка уходила с пустым SSID.
    /// </summary>
    public static string FilePath
    {
        get
        {
            try
            {
                var passports = App.Settings?.Paths?.PassportsDirectory ?? string.Empty;
                if (passports.Length > 0)
                {
                    var standards = Path.GetDirectoryName(
                        passports.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrWhiteSpace(standards))
                    {
                        var candidate = Path.Combine(standards, "Network.json");
                        if (File.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                }
            }
            catch
            {
                // настройки могут быть ещё не загружены
            }

            return Path.Combine(AppContext.BaseDirectory, "Standards", "Network.json");
        }
    }

    /// <summary>
    /// Приватные значения сети (ssid/password), не попадающие в стандарт и в репозиторий.
    /// Ищется в папке секретов из «Путей», иначе в _private рядом с программой.
    /// </summary>
    public static string PrivateFilePath
    {
        get
        {
            try
            {
                var secrets = App.Settings?.Paths?.SecretsPath ?? string.Empty;
                if (secrets.Length > 0)
                {
                    var candidate = Path.Combine(secrets, "Network.private.json");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
            catch
            {
                // настройки могут быть ещё не загружены
            }

            return Path.Combine(AppContext.BaseDirectory, "_private", "Network.private.json");
        }
    }

    public static NetworkStandard? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = document.RootElement;
            var ssid = Read(root, "ssid");
            var password = Read(root, "password");
            var webPassword = Read(root, "webPassword", "autoclave");

            // Приватный файл перекрывает только секреты; остальной стандарт — общий.
            var privatePath = PrivateFilePath;
            if (File.Exists(privatePath))
            {
                try
                {
                    using var privateDocument = JsonDocument.Parse(File.ReadAllText(privatePath));
                    var privateRoot = privateDocument.RootElement;
                    ssid = Read(privateRoot, "ssid", ssid);
                    password = Read(privateRoot, "password", password);
                    webPassword = Read(privateRoot, "webPassword", webPassword);
                }
                catch
                {
                    // битый приватный файл не должен ломать чтение стандарта
                }
            }

            return new NetworkStandard(
                ssid,
                password,
                Read(root, "webUser", "admin"),
                webPassword,
                ReadBool(root, "webAuth", true),
                ReadBool(root, "bake", false),
                Read(root, "apPassword", "autoclave"),
                ReadInt(root, "fallbackMs", 120000));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Значения для прошивки: пустые, если «запекание» выключено.</summary>
    public NetworkStandard? ForFirmware() => Bake ? this : null;

    private static string Read(JsonElement root, string name, string fallback = "") =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    private static bool ReadBool(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) => parsed,
                _ => fallback
            }
            : fallback;

    private static int ReadInt(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed)
            ? parsed
            : fallback;
}
