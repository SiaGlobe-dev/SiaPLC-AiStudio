/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hmi;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Codegen;

/// <summary>
/// Профиль кодогенерации адресной LED-ленты: WS2812B, эффекты, кнопка,
/// NVS-память и автовыключение. Выбирается по codegenKey паспорта, а не по id проекта.
/// Сеть берётся из пути секретов студии (local.json → paths.secrets → secrets.json)
/// и вшивается в прошивку при генерации; в проект и исходники проекта не пишется.
/// </summary>
public sealed class EffectsStripProjectGenerator : IProjectCodegenProfile
{
    public const string StripPassport = "output.ws2812b-strip";
    public const string EffectsPassport = "logic.effects";
    public const string ProfileKey = "ws2812b-strip";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string Key => ProfileKey;

    public bool Matches(JsonNode? ir, PassportCatalog catalog)
    {
        if (ir?["hardware"] is not JsonArray hardware)
        {
            return false;
        }

        foreach (var item in hardware.OfType<JsonObject>())
        {
            var passportId = Text(item, "passport");
            if (passportId.Length > 0
                && catalog.Hardware.TryGetValue(passportId, out var passport)
                && string.Equals(passport.CodegenKey, ProfileKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public GeneratedProject Generate(
        CaseRepository repository,
        IPassportCatalogService passports,
        string? outputDirectory = null)
    {
        var ir = repository.Ir;
        var validation = PassportValidator.Validate(ir, passports.Catalog);

        var board = ir?["board"];
        var pins = board?["pins"];
        var led = board?["led"];

        var ledCount = (int)Number(HardwareParameter(ir, StripPassport, "count"), 150);
        if (ledCount <= 0)
        {
            ledCount = 150;
        }

        var maxMilliamps = (int)Number(HardwareParameter(ir, StripPassport, "maxMilliamps"), 9000);
        if (maxMilliamps <= 0)
        {
            maxMilliamps = 9000;
        }

        var pinStrip = (int)Number(pins?["stripData"], 16);
        var pinButton = (int)Number(pins?["button"], 10);
        var pinStatus = (int)Number(led?["pin"], 48);
        var boardName = Text(board, "name", "ESP32-S3 DevKitC-1 N16R8");
        var boardId = Text(board, "id", "esp32-s3-devkitc-1-n16r8");

        var settings = ReadSettings(ir);
        var brightness = ClampInt(SettingValue(settings, "brightness", 80), 0, 100);
        var speed = ClampInt(SettingValue(settings, "speed", 5), 1, 10);
        var effect = ClampInt(SettingValue(settings, "effect", 0), 0, 7);
        var autoOff = (int)Math.Max(0, SettingValue(settings, "autoOffSeconds", 21600));
        var transitionMs = ClampInt(SettingValue(settings, "transitionMs", 500), 100, 3000);
        var holdMs = ClampInt(SettingValue(settings, "holdMs", 2000), 500, 10000);
        var debounceMs = ClampInt(SettingValue(settings, "debounceMs", 30), 5, 200);
        var fallbackMs = (int)Math.Max(10000, SettingValue(settings, "wifiFallbackMs", 120000));

        // buildGate: прошивка разрешена только после ручного утверждения в студии.
        // Тестовый допуск ИИ разрешает только тестовую генерацию/стенд, не release.
        var approval = UiApproval.Evaluate(repository);
        var testApproval = TestApprovalService.Evaluate(repository, approval);
        var testOnly = !approval.Allowed && testApproval.Allowed;
        var approvalMode = approval.Allowed ? "human" : testOnly ? "test" : "draft";
        var deploymentAllowed = (approval.Allowed || testOnly) && validation.Ok;
        var blocked = new List<string>(approval.Allowed ? approval.Reasons : testOnly ? Array.Empty<string>() : approval.Reasons);
        if (!validation.Ok)
        {
            blocked.Add("паспорта: " + validation.Text);
        }

        foreach (var warning in validation.Warnings.Take(8))
        {
            blocked.Add("предупреждение: " + warning);
        }

        // Граф: в один порт не могут идти два разных сигнала.
        if (repository.Ir?["wires"] is JsonArray wires)
        {
            var conflicts = wires
                .OfType<JsonObject>()
                .Select(wire => new { Id = Text(wire, "id"), To = Text(wire, "to") })
                .Where(wire => wire.To.Length > 0)
                .GroupBy(wire => wire.To, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .ToList();
            foreach (var conflict in conflicts)
            {
                blocked.Add(
                    "конфликт графа: в порт " + conflict.Key + " идут " +
                    string.Join(", ", conflict.Select(wire => wire.Id)));
            }

            if (conflicts.Count > 0)
            {
                deploymentAllowed = false;
            }
        }

        var directory = Path.GetFullPath(outputDirectory ?? DefaultDirectory(repository.CaseId));
        CleanOutput(directory);
        Directory.CreateDirectory(Path.Combine(directory, "src"));

        var generatedAt = DateTimeOffset.Now;

        // Интерфейс — только из панели и виджетов (никакого ручного HTML).
        var panelPath = Path.Combine(repository.SourceDirectory, "panel.json");
        if (!File.Exists(panelPath))
        {
            throw new InvalidOperationException(
                "Панель не сохранена: " + panelPath + ". Соберите панель в «Редакторе интерфейса» и повторите генерацию.");
        }

        var hmiDirectory = Path.Combine(directory, "hmi");
        var bundle = HmiGenerator.Generate(repository, hmiDirectory);
        var deviceHtml = Esp32ProjectGenerator.BuildDeviceHtml(repository, bundle, hmiDirectory);
        var assetsHeader = Esp32ProjectGenerator.BuildAssetsHeader(deviceHtml, generatedAt);

        var mainCpp = BuildMainCpp(
            repository,
            boardName,
            boardId,
            pinStrip,
            pinButton,
            pinStatus,
            ledCount,
            maxMilliamps,
            brightness,
            speed,
            effect,
            autoOff,
            transitionMs,
            holdMs,
            debounceMs,
            fallbackMs,
            generatedAt);

        var platformio = BuildPlatformIo(repository, boardId, generatedAt);
        WriteUtf8(Path.Combine(directory, "src", "main.cpp"), mainCpp);
        WriteUtf8(Path.Combine(directory, "src", "hmi_assets.h"), assetsHeader);
        WriteUtf8(Path.Combine(directory, "platformio.ini"), platformio);
        WriteUtf8(Path.Combine(directory, "README.md"),
            BuildReadme(repository, boardName, ledCount, pinStrip, pinButton, pinStatus, deploymentAllowed, blocked, generatedAt));

        // Санитизация секретов: реальные SSID/пароли не должны встречаться даже как примеры.
        var leaks = SecretSanitizer.Scan(repository.SourceDirectory, directory);
        foreach (var leak in leaks.Take(8))
        {
            blocked.Add("утечка секрета: " + leak.SecretId + " в " + leak.RelativeFile);
        }

        if (leaks.Count > 0)
        {
            deploymentAllowed = false;
        }

        // JSON проекта → образ LittleFS: страница «JSON» на плате показывает живые файлы
        // (/templates/*.json), их же читает форма настроек.
        var liveJson = ExternalJsonService.CopyToDataDirectory(repository.CaseId, directory);
        foreach (var jsonFile in liveJson)
        {
            Program.Log("генерация: живой JSON → " + jsonFile);
        }

        var files = CollectFiles(directory, "project.lock");
        WriteUtf8(Path.Combine(directory, "project.lock"),
            BuildLock(repository, boardName, boardId, ledCount, deploymentAllowed, blocked, validation, files, generatedAt, approvalMode, testOnly, testApproval.DelegationId));

        return new GeneratedProject(
            directory,
            Path.Combine(directory, "src", "main.cpp"),
            Path.Combine(directory, "project.lock"),
            files,
            deploymentAllowed,
            blocked,
            generatedAt,
            testOnly);
    }

    public static string DefaultDirectory(string caseId) =>
        Path.Combine(ProjectRegistry.ProjectsRoot, caseId, "generated");

    private static string BuildMainCpp(
        CaseRepository repository,
        string boardName,
        string boardId,
        int pinStrip,
        int pinButton,
        int pinStatus,
        int ledCount,
        int maxMilliamps,
        int brightness,
        int speed,
        int effect,
        int autoOff,
        int transitionMs,
        int holdMs,
        int debounceMs,
        int fallbackMs,
        DateTimeOffset generatedAt)
    {
        // Точка доступа: имя по проекту, пароль — из стандарта сети (Standards\Network.json).
        // Сеть дома в прошивку не вшиваем: её вводят на странице Wi-Fi, она живёт в NVS.
        var network = SiaPLC.AiStudio.Hardware.NetworkStandard.Load();
        var apSsid = "SiaGlobe-" + repository.CaseId;
        var apPass = (network?.ApPassword ?? string.Empty).Trim();
        if (apPass.Length == 0)
        {
            apPass = "siaglobe";
        }

        // Схема настроек для формы HMI — из device-settings.json (те же поля, что у автоклава).
        var schemaRoot = ExternalJsonService.ReadJson(repository.CaseId, "device-settings.json");
        var schemaArray = schemaRoot?["settings"]?.DeepClone() as JsonArray ?? new JsonArray();
        var schemaText = schemaArray.ToJsonString(new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        var template = Esp32ProjectGenerator.ReadTemplate("effects_strip_main.cpp.tpl");

        // Программы проекта для страницы «Программы» на плате: тот же programs.json,
        // что в стенде. На устройстве файла проекта нет — вшиваем данные в прошивку.
        var programsRoot = ExternalJsonService.ReadJson(repository.CaseId, "programs.json");
        var programsData = new JsonObject
        {
            ["programs"] = programsRoot?["programs"]?.DeepClone() ?? new JsonArray(),
            ["purgeProfiles"] = programsRoot?["purgeProfiles"]?.DeepClone() ?? new JsonArray(),
            ["groups"] = programsRoot?["groups"]?.DeepClone() ?? new JsonArray(),
            ["queue"] = programsRoot?["queue"]?.DeepClone() ?? new JsonArray(),
            ["queueEnabled"] = programsRoot?["queueEnabled"]?.DeepClone() ?? true,
            ["fields"] = programsRoot?["fields"]?.DeepClone() ?? new JsonArray()
        };
        var programsText = programsData.ToJsonString(new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = EscapeCpp(generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
            ["@@PROJECT_TITLE@@"] = EscapeCpp(repository.Title),
            ["@@BOARD_NAME@@"] = EscapeCpp(boardName),
            ["@@CASE_ID@@"] = EscapeCpp(repository.CaseId),
            ["@@PIN_STRIP@@"] = Inv(pinStrip),
            ["@@PIN_BUTTON@@"] = Inv(pinButton),
            ["@@PIN_STATUS_LED@@"] = Inv(pinStatus),
            ["@@LED_COUNT@@"] = Inv(ledCount),
            ["@@DEFAULT_BRIGHTNESS@@"] = Inv(brightness),
            ["@@DEFAULT_SPEED@@"] = Inv(speed),
            ["@@DEFAULT_EFFECT@@"] = Inv(effect),
            ["@@AUTO_OFF_SECONDS@@"] = Inv(autoOff),
            ["@@TRANSITION_MS@@"] = Inv(transitionMs),
            ["@@HOLD_MS@@"] = Inv(holdMs),
            ["@@DEBOUNCE_MS@@"] = Inv(debounceMs),
            ["@@MAX_MILLIAMPS@@"] = Inv(maxMilliamps),
            ["@@WEB_AUTH@@"] = "false",
            ["@@WEB_USER@@"] = EscapeCpp("admin"),
            ["@@WEB_PASS@@"] = EscapeCpp(string.Empty),
            ["@@WIFI_FALLBACK_MS@@"] = Inv(fallbackMs),
            ["@@AP_SSID@@"] = EscapeCpp(apSsid),
            ["@@AP_PASS@@"] = EscapeCpp(apPass),
            ["@@SETTINGS_SCHEMA@@"] = schemaText,
            ["@@PROGRAMS_DATA@@"] = programsText,
        };

        return Esp32ProjectGenerator.ApplyTemplate(template, replacements, "effects_strip_main.cpp.tpl");
    }

    private static string BuildPlatformIo(CaseRepository repository, string boardId, DateTimeOffset generatedAt)
    {
        var template = Esp32ProjectGenerator.ReadTemplate("effects_strip_platformio.ini.tpl");
        // Имя окружения — по плате, а не по проекту: тогда библиотеки общие
        // для всех проектов на этой плате (libdeps собирается в _pio\libdeps\<env>).
        var env = ToPlatformIoBoard(boardId);
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ["@@PROJECT_TITLE@@"] = repository.Title,
            ["@@BOARD_NAME@@"] = boardId,
            ["@@BOARD@@"] = ToPlatformIoBoard(boardId),
            ["@@ENV_NAME@@"] = env,
            ["@@LIB_DEPS@@"] = Esp32ProjectGenerator.StandardLibDepsText(),
            ["@@LIBDEPS_DIR@@"] = Esp32ProjectGenerator.SharedLibDepsDirectory(),
            ["@@LIBLIBS_DIR@@"] = Esp32ProjectGenerator.SharedLibsDirectory()
        };
        return Esp32ProjectGenerator.ApplyTemplate(template, replacements, "effects_strip_platformio.ini.tpl");
    }

    private static string ToPlatformIoBoard(string boardId)
    {
        var id = (boardId ?? string.Empty).Trim().ToLowerInvariant();
        if (id.StartsWith("esp32-s3-devkitc-1", StringComparison.Ordinal))
        {
            return "esp32-s3-devkitc-1";
        }

        return id.Length == 0 ? "esp32-s3-devkitc-1" : id;
    }

    private static string BuildReadme(
        CaseRepository repository,
        string boardName,
        int ledCount,
        int pinStrip,
        int pinButton,
        int pinStatus,
        bool deploymentAllowed,
        IReadOnlyList<string> blocked,
        DateTimeOffset generatedAt)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# " + repository.Title + " — адресная LED-лента (эффекты)");
        builder.AppendLine();
        builder.AppendLine("Сгенерировано SiaPLC-AiStudio " + generatedAt.ToString("yyyy-MM-dd HH:mm") + ".");
        builder.AppendLine();
        builder.AppendLine(deploymentAllowed
            ? "**Прошивка разрешена.** IR и аппаратная проверка подтверждены."
            : "**Это черновик.** Прошивка не допущена: " + string.Join("; ", blocked));
        builder.AppendLine();
        builder.AppendLine("## Железо");
        builder.AppendLine();
        builder.AppendLine("| Что | Куда |");
        builder.AppendLine("|---|---|");
        builder.AppendLine("| Плата | " + boardName + " |");
        builder.AppendLine("| Лента WS2812B | DIN → GPIO" + pinStrip + ", питание 5 В, GND общий |");
        builder.AppendLine("| Кнопка | GPIO" + pinButton + " → GND (INPUT_PULLUP) |");
        builder.AppendLine("| Встроенный WS2812 | GPIO" + pinStatus + " (индикация сети/ошибки) |");
        builder.AppendLine();
        builder.AppendLine("Диодов: " + ledCount + ". Питание ленты — от блока 5 В, земля платы и ленты общая.");
        builder.AppendLine("Данные 3.3 В → 5 В лента: согласователь уровней (level.3v3-5v), иначе возможны сбои цвета.");
        builder.AppendLine("Конденсатор 1000 мкФ на входе ленты; при длинной ленте питание подвести с двух концов.");
        builder.AppendLine();
        builder.AppendLine("## Сборка и прошивка");
        builder.AppendLine();
        builder.AppendLine("```text");
        builder.AppendLine("pio run -d .");
        builder.AppendLine("pio run -d . -t upload");
        builder.AppendLine("pio device monitor -b 115200");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("## Что умеет");
        builder.AppendLine();
        builder.AppendLine("8 эффектов: дыхание, бегущая волна, радуга, звёзды, огонь, снег, стробоскоп, сплошной цвет.");
        builder.AppendLine("Страница с телефона: `http://<ip-платы>/` — эффекты, яркость 0–100 %, скорость 1–10,");
        builder.AppendLine("большая кнопка «Выключить». Интернет не нужен, всё работает в домашней сети.");
        builder.AppendLine("Кнопка: короткое нажатие — следующий эффект, удержание 2 с — выключить/включить.");
        builder.AppendLine("Через 6 часов работы лента плавно гаснет и ждёт нажатия кнопки.");
        builder.AppendLine("Настройки (эффект, яркость, скорость) сохраняются в NVS и переживают отключение питания.");
        builder.AppendLine();
        builder.AppendLine("## Сеть");
        builder.AppendLine();
        builder.AppendLine("Сеть вшита в прошивку из стандарта сети студии (путь секретов) при генерации.");
        builder.AppendLine("В исходниках проекта и в паспортах пароля нет. Если сеть не задана — плата поднимает");
        builder.AppendLine("точку доступа `Elka-2027`, страница: `http://192.168.4.1/`.");
        builder.AppendLine();
        builder.AppendLine("## Защита");
        builder.AppendLine();
        builder.AppendLine("- Ток ленты ограничен бюджетом блока питания: при превышении яркость урезается,");
        builder.AppendLine("  встроенный светодиод мигает красным;");
        builder.AppendLine("- brownout (просадка питания) фиксируется при старте — красная индикация;");
        builder.AppendLine("- watchdog 20 с; при зависании плата перезагружается и восстанавливает эффект.");
        builder.AppendLine();
        builder.AppendLine("Датчиков температуры по ТЗ нет: перегрев исключается токовым бюджетом,");
        builder.AppendLine("проверкой соединений и вентиляцией блока питания.");
        return builder.ToString();
    }

    private static string BuildLock(
        CaseRepository repository,
        string boardName,
        string boardId,
        int ledCount,
        bool deploymentAllowed,
        IReadOnlyList<string> blocked,
        PassportValidation validation,
        IReadOnlyList<GeneratedFile> files,
        DateTimeOffset generatedAt,
        string approvalMode,
        bool testOnly,
        string delegationId)
    {
        var irPath = Path.Combine(repository.SourceDirectory, "project.ir.json");
        var irHash = IrHash.CanonicalHash(repository.SourceDirectory);
        var lockData = new
        {
            format = "siaplc-aistudio/esp32-project/1",
            kind = "effects-strip",
            caseId = repository.CaseId,
            project = repository.Title,
            board = boardId,
            boardName,
            generatedBy = "SiaPLC-AiStudio",
            generatedAt = generatedAt.ToString("O"),
            source = "project.ir.json",
            irSha256 = irHash,
            irHashAlgorithm = IrHash.Algorithm,
            status = deploymentAllowed ? (testOnly ? "test" : "approved") : "draft",
            ledCount,
            networkProvisioned = true,
            networkProvisioning = "ap-nvs",
            toolchain = new
            {
                platform = "espressif32@6.13.0",
                framework = "arduino",
                board = ToPlatformIoBoard(boardId)
            },
            passports = new
            {
                hardwareTypes = (repository.Ir?["hardware"] as JsonArray)?.Count ?? 0,
                unsupported = validation.Errors.ToArray()
            },
            buildGate = new
            {
                deploymentAllowed,
                approvalMode,
                testOnly,
                delegationId,
                reasons = blocked
            },
            files = files.Select(f => new { path = f.RelativePath, bytes = f.Bytes, sha256 = f.Sha256 }).ToArray(),
            note = testOnly
                ? "Тестовый допуск ИИ. Разрешена только тестовая генерация/стенд; release требует утверждения человеком."
                : deploymentAllowed
                    ? "IR и аппаратные записи подтверждены. Прошивка разрешена."
                    : "Черновик. Не прошивать без закрытия buildGate."
        };

        return JsonSerializer.Serialize(lockData, JsonOptions);
    }

    // ─────────────────────────── Данные IR ───────────────────────────

    private static JsonNode? HardwareParameter(JsonNode? ir, string passportId, string parameter)
    {
        if (ir?["hardware"] is not JsonArray hardware)
        {
            return null;
        }

        foreach (var item in hardware)
        {
            if (string.Equals(Text(item, "passport"), passportId, StringComparison.OrdinalIgnoreCase))
            {
                return item?["parameters"]?[parameter];
            }
        }

        return null;
    }

    private static Dictionary<string, JsonNode?> ReadSettings(JsonNode? ir)
    {
        var settings = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        if (ir?["settings"] is not JsonArray array)
        {
            return settings;
        }

        foreach (var item in array)
        {
            var id = Text(item, "id");
            if (id.Length == 0)
            {
                continue;
            }

            settings[id] = item?["default"] ?? item?["value"];
        }

        return settings;
    }

    private static double SettingValue(IReadOnlyDictionary<string, JsonNode?> settings, string id, double fallback)
    {
        if (settings.TryGetValue(id, out var node) && node is not null)
        {
            try
            {
                return node.GetValue<double>();
            }
            catch
            {
            }
        }

        return fallback;
    }

    // ─────────────────────────── Утилиты ───────────────────────────

    private static void CleanOutput(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (Path.GetFileName(entry).Equals(".pio", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
            catch
            {
            }
        }
    }

    private static IReadOnlyList<GeneratedFile> CollectFiles(string directory, params string[] exclude)
    {
        var list = new List<GeneratedFile>();
        var excluded = new HashSet<string>(exclude, StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (excluded.Contains(Path.GetFileName(file)) || relative.StartsWith(".pio/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            list.Add(new GeneratedFile(
                relative,
                new FileInfo(file).Length,
                Sha256(File.ReadAllBytes(file))));
        }

        return list.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void WriteUtf8(string path, string text)
    {
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string Text(JsonNode? node, string name, string fallback = "")
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(name, out var value) && value is not null)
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

        return fallback;
    }

    private static double Number(JsonNode? node, double fallback)
    {
        if (node is null)
        {
            return fallback;
        }

        try
        {
            return node.GetValue<double>();
        }
        catch
        {
            return fallback;
        }
    }

    private static bool Flag(JsonNode? node)
    {
        if (node is null)
        {
            return false;
        }

        try
        {
            return node.GetValue<bool>();
        }
        catch
        {
            return false;
        }
    }

    private static int ClampInt(double value, int min, int max) =>
        (int)Math.Clamp(Math.Round(value), min, max);

    private static string Inv(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string EscapeCpp(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length + 8);
        foreach (var symbol in text)
        {
            switch (symbol)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': break;
                case '\t': builder.Append("\\t"); break;
                default: builder.Append(symbol); break;
            }
        }

        return builder.ToString();
    }
}
