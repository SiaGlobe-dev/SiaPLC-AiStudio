/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hardware;
using SiaPLC.AiStudio.Hmi;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.Widgets;

namespace SiaPLC.AiStudio.Codegen;

public sealed record GeneratedFile(string RelativePath, long Bytes, string Sha256);

public sealed record GeneratedProject(
    string Directory,
    string MainPath,
    string LockPath,
    IReadOnlyList<GeneratedFile> Files,
    bool DeploymentAllowed,
    IReadOnlyList<string> BlockedReasons,
    DateTimeOffset GeneratedAt,
    bool TestOnly = false);

/// <summary>
/// Генерирует проект PlatformIO для ESP32-S3: паспорта оборудования,
/// драйверы, автомат автоклава, встроенную HMI и project.lock с SHA-256.
/// </summary>
public static class Esp32ProjectGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    private static readonly Dictionary<string, string> SettingFields = new(StringComparer.Ordinal)
    {
        ["filter.alpha"] = "filterAlpha",
        ["hysteresis.lowerOffsetC"] = "hystLower",
        ["hysteresis.upperOffsetC"] = "hystUpper",
        ["relay.pulseOnMs"] = "pulseOnMs",
        ["relay.pulseOffMs"] = "pulseOffMs",
        ["calibration.offsetC"] = "calibOffset",
        ["purge.targetC"] = "purgeTargetC",
        ["purge.holdSeconds"] = "purgeHoldSec",
        ["safety.maxTemperatureC"] = "safetyMaxC"
    };

    public static string DefaultDirectory(string caseId) =>
        Path.Combine(ProjectRegistry.ProjectsRoot, caseId, "generated");

    public static GeneratedProject Generate(
        CaseRepository repository,
        IPassportCatalogService passports,
        string? outputDirectory = null)
    {
        if (!passports.IsConfigured)
        {
            throw new InvalidOperationException(
                "Не выбран путь к каталогу паспортов — укажите папку Standards\\Passports (кнопка «Пути»).");
        }

        // Профиль выбирается по codegenKey паспортов чертежа, а не по id проекта.
        // Новые устройства добавляются паспортом/профилем, без ветки в движке.
        var profile = CodegenProfileRegistry.Match(repository.Ir, passports.Catalog);
        if (profile is not null)
        {
            return profile.Generate(repository, passports, outputDirectory);
        }

        var ir = repository.Ir;
        var catalog = passports.Catalog;
        var validation = PassportValidator.Validate(ir, catalog);
        if (!validation.Ok)
        {
            throw new InvalidOperationException(validation.Text);
        }

        // REQ-BENCH: стендовый контур обязателен для проекта с физическим датчиком.
        var irRoot = repository.Ir;
        var hasPhysicalSensor = (irRoot?["hardware"] as JsonArray)?.OfType<JsonObject>()
            .Any(item => (item["passport"]?.GetValue<string>() ?? string.Empty).StartsWith("sensor.", StringComparison.Ordinal)) == true;
        var hasBenchLogic = (irRoot?["logic"] as JsonArray)?.OfType<JsonObject>()
            .Any(item => item["passport"]?.GetValue<string>() == "logic.sim_thermal") == true;
        var hasBenchRequirement = (irRoot?["traceability"] as JsonArray)?.OfType<JsonObject>()
            .Any(item => item["requirementId"]?.GetValue<string>() == "REQ-BENCH") == true;
        if (hasPhysicalSensor && (!hasBenchLogic || !hasBenchRequirement))
        {
            throw new InvalidOperationException(
                "REQ-BENCH: в проекте есть физический датчик, но нет стендового контура. " +
                "Добавьте в logic блоки logic.sim_thermal + logic.mux_float + logic.mux_bool " +
                "и требование REQ-BENCH в traceability.");
        }
        var model = HmiProjectModel.FromCase(repository);
        if (model.Presets.Count == 0)
        {
            throw new InvalidOperationException("В IR нет ни одной программы — генерировать нечего.");
        }

        var directory = Path.GetFullPath(outputDirectory ?? DefaultDirectory(repository.CaseId));
        CleanOutputDirectory(directory);
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "src"));

        var generatedAt = DateTimeOffset.Now;
        var hmiDirectory = Path.Combine(directory, "hmi");
        var bundle = HmiGenerator.Generate(repository, hmiDirectory);
        var deviceHtml = BuildDeviceHtml(repository, bundle, hmiDirectory);
        RemoveOldHmiFiles(hmiDirectory);

        var pins = ReadPins(ir);
        var ntc = ReadNtc(ir);
        var relay = ReadRelay(ir);
        var lcd = ReadLcd(ir);
        var buzzer = ReadBuzzer(ir);
        var debounceMs = ReadButtonDebounce(ir);
        var purgeTimeout = ReadPurgeTimeout(ir);
        var presetIndex = Math.Max(0, model.Presets.ToList().FindIndex(p => p.Id == model.DefaultPresetId));

        var mainCpp = BuildMainCpp(
            repository,
            model,
            pins,
            ntc,
            relay,
            lcd,
            buzzer,
            debounceMs,
            purgeTimeout,
            presetIndex,
            generatedAt);

        var assetsHeader = BuildAssetsHeader(deviceHtml, generatedAt);
        var platformio = BuildPlatformIo(model, generatedAt);
        WriteUtf8(Path.Combine(directory, "src", "main.cpp"), mainCpp);
        WriteUtf8(Path.Combine(directory, "src", "hmi_assets.h"), assetsHeader);
        WriteUtf8(Path.Combine(directory, "platformio.ini"), platformio);

        // Живые JSON проекта → образ LittleFS. Список берём из IR `templates.files`,
        // а если его нет — все *.json папки проекта: у разных проектов файлов 1…N.
        var templates = ExternalJsonService.SelectTemplates(repository.CaseId, ir?["templates"]);
        if (templates.Files.Count == 0)
        {
            throw new InvalidOperationException(
                "нет JSON-шаблонов проекта: положите файлы в " +
                (templates.Directory.Length > 0 ? templates.Directory : "Templates/projects/" + repository.CaseId));
        }

        if (templates.Missing.Count > 0)
        {
            throw new InvalidOperationException(
                "в IR templates.files указаны отсутствующие файлы: " + string.Join(", ", templates.Missing));
        }

        foreach (var format in templates.Formats)
        {
            Program.Log("шаблон проекта: " + format);
        }

        var liveJson = ExternalJsonService.CopyToDataDirectory(repository.CaseId, directory, templates.Files);
        foreach (var jsonFile in liveJson)
        {
            Program.Log("генерация: живой JSON → " + jsonFile);
        }

        var gate = ReadBuildGate(repository, validation);
        WriteUtf8(Path.Combine(directory, "README.md"), BuildReadme(repository, model, pins, gate, generatedAt));

        var files = CollectFiles(directory, "project.lock");
        WriteUtf8(
            Path.Combine(directory, "project.lock"),
            BuildLock(repository, model, pins, gate, files, catalog, validation, generatedAt));

        return new GeneratedProject(
            directory,
            Path.Combine(directory, "src", "main.cpp"),
            Path.Combine(directory, "project.lock"),
            files,
            gate.DeploymentAllowed,
            gate.Reasons,
            generatedAt,
            gate.TestOnly);
    }

    // ─────────────────────────── Чтение IR ───────────────────────────

    private sealed record Pins(
        int Ntc,
        int Relay,
        int Buzzer,
        int ButtonStart,
        int ButtonReset,
        int I2cSda,
        int I2cScl,
        int StatusLed,
        bool StatusLedWs2812);

    private sealed record NtcParameters(double R25, double Beta, double Divider);

    private sealed record RelayParameters(bool ActiveLow);

    private sealed record LcdParameters(string Address, int Columns, int Rows);

    private sealed record BuzzerParameters(bool ActiveHigh);

    private sealed record BuildGate(
    bool Allowed,
    bool DeploymentAllowed,
    bool SafetyReview,
    bool IrApproved,
    IReadOnlyList<string> Reasons,
    bool TestOnly = false,
    string ApprovalMode = "draft",
    string DelegationId = "");

    private static Pins ReadPins(JsonNode? ir)
    {
        var board = ir?["board"]?["pins"];
        return new Pins(
            Int(board, "ntcAdc", 1),
            Int(board, "relay", 4),
            Int(board, "buzzer", 5),
            Int(board, "buttonStart", 6),
            Int(board, "buttonReset", 7),
            Int(board, "i2cSda", 8),
            Int(board, "i2cScl", 9),
            Int(ir?["board"]?["led"], "pin", 48),
            Text(ir?["board"]?["led"], "type", "ws2812").Equals("ws2812", StringComparison.OrdinalIgnoreCase));
    }

    private static NtcParameters ReadNtc(JsonNode? ir)
    {
        var node = FindHardware(ir, "sensor.ntc");
        return new NtcParameters(
            Number(node?["parameters"], "r25", 10000),
            Number(node?["parameters"], "beta", 3950),
            Number(node?["parameters"], "dividerOhms", 10000));
    }

    private static RelayParameters ReadRelay(JsonNode? ir) =>
        new(Bool(FindHardware(ir, "actuator.relay")?["parameters"], "activeLow", true));

    private static LcdParameters ReadLcd(JsonNode? ir)
    {
        var node = FindHardware(ir, "display.lcd1602_i2c");
        return new LcdParameters(
            Text(node?["parameters"], "address", "0x27"),
            Int(node?["parameters"], "columns", 16),
            Int(node?["parameters"], "rows", 2));
    }

    private static BuzzerParameters ReadBuzzer(JsonNode? ir) =>
        new(Bool(FindHardware(ir, "output.buzzer")?["parameters"], "activeHigh", true));

    private static int ReadButtonDebounce(JsonNode? ir) =>
        Int(FindHardware(ir, "input.button")?["parameters"], "debounceMs", 30);

    private static int ReadPurgeTimeout(JsonNode? ir)
    {
        foreach (var item in Array(ir?["logic"]))
        {
            if (Text(item, "passport") == "logic.purge")
            {
                return Int(item?["parameters"], "timeoutSeconds", 600);
            }
        }

        return 600;
    }

    private static JsonNode? FindHardware(JsonNode? ir, string passport) =>
        Array(ir?["hardware"]).FirstOrDefault(item => Text(item, "passport") == passport);

    private static BuildGate ReadBuildGate(CaseRepository repository, PassportValidation validation)
    {
        // Источник истины — ответы и подписи UI, а не старые блоки build/approvals в IR.
        var human = UiApproval.Evaluate(repository);
        var test = TestApprovalService.Evaluate(repository, human);
        var testOnly = !human.Allowed && test.Allowed;
        var allowed = human.Allowed || testOnly;
        var approvalMode = human.Allowed ? "human" : testOnly ? "test" : "draft";
        var reasons = new List<string>(human.Allowed || testOnly ? System.Array.Empty<string>() : human.Reasons);
        if (!human.Allowed && !testOnly)
        {
            reasons.AddRange(test.Reasons.Where(x => !reasons.Contains(x)));
        }

        if (!validation.Ok)
        {
            reasons.Add(validation.Text);
        }

        var deploymentAllowed = allowed && validation.Ok;
        return new BuildGate(
            allowed,
            deploymentAllowed,
            human.Allowed || testOnly,
            human.Allowed || testOnly,
            reasons.Distinct().ToArray(),
            testOnly,
            approvalMode,
            test.DelegationId);
    }

    // ─────────────────────────── Генерация main.cpp ───────────────────────────

    private static string BuildMainCpp(
        CaseRepository repository,
        HmiProjectModel model,
        Pins pins,
        NtcParameters ntc,
        RelayParameters relay,
        LcdParameters lcd,
        BuzzerParameters buzzer,
        int debounceMs,
        int purgeTimeout,
        int presetIndex,
        DateTimeOffset generatedAt)
    {
        var template = ReadTemplate("esp32_main.cpp.tpl");
        // Жёсткие пределы безопасности из project.ir.json (safetyLimits) — в прошивку.
        var safetyLimits = repository.Ir?["safetyLimits"];
        var safetyMaxC = Num(safetyLimits?["maxTemperatureC"], 140);
        var safetyMinC = Num(safetyLimits?["minTemperatureC"], 0);
        var safetyMaxDuration = (int)Math.Round(Num(safetyLimits?["maxDurationMinutes"], 600));
        var applyBlock = BuildSettingApplyBlock(model);
        // Стандарт сети студии: WiFi-значения попадают в прошивку только при bake = true,
        // а флаг веб-авторизации действует всегда (стенд ↔ реальная работа).
        var network = NetworkStandard.Load();
        var wifi = network?.ForFirmware();

        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = EscapeCpp(generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)),
            ["@@PROJECT_TITLE@@"] = EscapeCpp(model.Title),
            ["@@BOARD_NAME@@"] = EscapeCpp(model.Device),
            ["@@CASE_ID@@"] = EscapeCpp(model.CaseId),
            ["@@SAFETY_MAX_C@@"] = safetyMaxC.ToString("0.##", CultureInfo.InvariantCulture),
            ["@@SAFETY_MIN_C@@"] = safetyMinC.ToString("0.##", CultureInfo.InvariantCulture),
            ["@@SAFETY_MAX_DURATION@@"] = safetyMaxDuration.ToString(CultureInfo.InvariantCulture),
            ["@@PIN_NTC@@"] = Inv(pins.Ntc),
            ["@@PIN_RELAY@@"] = Inv(pins.Relay),
            ["@@PIN_BUZZER@@"] = Inv(pins.Buzzer),
            ["@@PIN_BTN_START@@"] = Inv(pins.ButtonStart),
            ["@@PIN_BTN_RESET@@"] = Inv(pins.ButtonReset),
            ["@@PIN_I2C_SDA@@"] = Inv(pins.I2cSda),
            ["@@PIN_I2C_SCL@@"] = Inv(pins.I2cScl),
            ["@@PIN_STATUS_LED@@"] = Inv(pins.StatusLed),
            ["@@STATUS_LED_WS2812@@"] = pins.StatusLedWs2812 ? "true" : "false",
            ["@@WEB_AUTH_ENABLED@@"] = (network?.WebAuth ?? true) ? "true" : "false",
            ["@@RELAY_ACTIVE_LOW@@"] = relay.ActiveLow ? "true" : "false",
            ["@@BUZZER_ACTIVE_HIGH@@"] = buzzer.ActiveHigh ? "true" : "false",
            ["@@BUTTON_DEBOUNCE_MS@@"] = Inv(debounceMs),
            ["@@NTC_R25@@"] = Inv(ntc.R25),
            ["@@NTC_BETA@@"] = Inv(ntc.Beta),
            ["@@NTC_DIVIDER@@"] = Inv(ntc.Divider),
            ["@@LCD_ADDRESS@@"] = ParseAddress(lcd.Address),
            ["@@LCD_COLUMNS@@"] = Inv(lcd.Columns),
            ["@@LCD_ROWS@@"] = Inv(lcd.Rows),
            ["@@DEFAULT_FILTER_ALPHA@@"] = Inv(Setting(model, "filter.alpha", 0.2)),
            ["@@DEFAULT_HYST_LOWER@@"] = Inv(Setting(model, "hysteresis.lowerOffsetC", -1)),
            ["@@DEFAULT_HYST_UPPER@@"] = Inv(Setting(model, "hysteresis.upperOffsetC", 1)),
            ["@@DEFAULT_PULSE_ON@@"] = Inv((int)Math.Round(Setting(model, "relay.pulseOnMs", 2000))),
            ["@@DEFAULT_PULSE_OFF@@"] = Inv((int)Math.Round(Setting(model, "relay.pulseOffMs", 5000))),
            ["@@DEFAULT_CALIB@@"] = Inv(Setting(model, "calibration.offsetC", 0)),
            ["@@DEFAULT_PURGE_TARGET@@"] = Inv(Setting(model, "purge.targetC", 125)),
            ["@@DEFAULT_PURGE_HOLD@@"] = Inv((int)Math.Round(Setting(model, "purge.holdSeconds", 60))),
            ["@@DEFAULT_PURGE_TIMEOUT@@"] = Inv(purgeTimeout),
            ["@@DEFAULT_SAFETY_MAX@@"] = Inv(Setting(model, "safety.maxTemperatureC", 140)),
            ["@@DEFAULT_WIFI_FALLBACK@@"] = Inv((int)Math.Round(Setting(model, "wifi.fallbackMs", 120000))),
            ["@@DEFAULT_STA_SSID@@"] = EscapeCpp(wifi?.Ssid ?? string.Empty),
            ["@@DEFAULT_STA_PASSWORD@@"] = EscapeCpp(wifi?.Password ?? string.Empty),
            ["@@DEFAULT_AP_PASS@@"] = EscapeCpp(SettingText(model, "wifi.apPassword", "autoclave")),
            ["@@DEFAULT_WEB_USER@@"] = EscapeCpp(wifi?.WebUser ?? SettingText(model, "web.user", "admin")),
            ["@@DEFAULT_WEB_PASS@@"] = EscapeCpp(wifi?.WebPassword ?? SettingText(model, "web.password", "autoclave")),
            ["@@NTP_OFFSET_SEC@@"] = Inv((int)Math.Round(Setting(model, "clock.utcOffsetSec", 36000))),
            ["@@NTP_SERVER1@@"] = EscapeCpp(SettingText(model, "clock.ntpServer", "pool.ntp.org")),
            ["@@NTP_SERVER2@@"] = EscapeCpp(SettingText(model, "clock.ntpServerAlt", "time.google.com")),
            ["@@DEFAULT_PRESET_INDEX@@"] = Inv(presetIndex),
            ["@@PRESETS_TABLE@@"] = repository.Ir?["templates"] is null ? BuildPresetsTable(model) : string.Empty,
            ["@@PRESET_SLOTS@@"] = (repository.Ir?["templates"] is null && model.Presets.Count > 0 ? model.Presets.Count : 1)
                .ToString(CultureInfo.InvariantCulture),
            ["@@BUILTIN_PRESET_COUNT@@"] = (repository.Ir?["templates"] is null ? model.Presets.Count : 0)
                .ToString(CultureInfo.InvariantCulture),
            ["@@SENSORS_TABLE@@"] = BuildSensorsTable(model, pins),
            ["@@SETTING_APPLY_BLOCK@@"] = applyBlock
        };

        return ApplyTemplate(template, replacements, "esp32_main.cpp.tpl");
    }

    private static IReadOnlyList<HmiSensor> BuildSensorList(HmiProjectModel model) =>
        model.Sensors.Count > 0
            ? model.Sensors
            : new[] { new HmiSensor("ntc1", "NTC", "ntc", "°C", -40, 200, 0.5, 25) };

    private static string BuildSensorsTable(HmiProjectModel model, Pins pins)
    {
        var builder = new StringBuilder();
        foreach (var sensor in BuildSensorList(model))
        {
            var pin = sensor.Kind == "ntc" ? pins.Ntc : 255;
            var kind = sensor.Kind == "ntc" ? "Ntc" : "Ntc";
            builder.Append("  {\"")
                .Append(EscapeCpp(sensor.Id)).Append("\", \"")
                .Append(EscapeCpp(sensor.Label)).Append("\", SensorKind::")
                .Append(kind).Append(", ")
                .Append(Inv(pin)).Append(", ")
                .Append(Inv(sensor.Min)).Append(", ")
                .Append(Inv(sensor.Max)).Append(", ")
                .Append(Inv(sensor.Start)).Append(", \"")
                .Append(EscapeCpp(sensor.Unit)).Append("\"},");
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }

    private static string BuildSettingApplyBlock(HmiProjectModel model)
    {
        var builder = new StringBuilder();
        foreach (var spec in model.Settings.Values.Where(s => s.IsNumeric && s.Group != "wifi"))
        {
            if (!SettingFields.TryGetValue(spec.Id, out var field))
            {
                continue;
            }

            var minimum = Human(spec.Min);
            var maximum = Human(spec.Max);
            builder.AppendLine($"  if (key == \"{spec.Id}\") {{");
            if (spec.Type == "integer")
            {
                builder.AppendLine($"    int v = (int)lroundf(value);");
                builder.AppendLine(
                    $"    if (v < {Inv(spec.Min)} || v > {Inv(spec.Max)}) {{");
                builder.AppendLine(
                    $"      error = \"{EscapeCpp(spec.Label)}: допустимо {minimum}…{maximum}\";");
                builder.AppendLine("      return false;");
                builder.AppendLine("    }");
                builder.AppendLine($"    s.{field} = (uint16_t)v;");
            }
            else
            {
                builder.AppendLine(
                    $"    if (value < {Inv(spec.Min)}f || value > {Inv(spec.Max)}f) {{");
                builder.AppendLine(
                    $"      error = \"{EscapeCpp(spec.Label)}: допустимо {minimum}…{maximum}\";");
                builder.AppendLine("      return false;");
                builder.AppendLine("    }");
                builder.AppendLine($"    s.{field} = value;");
            }

            builder.AppendLine("    return true;");
            builder.AppendLine("  }");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// Убирает из operator-data копии программ и уставок: единственный источник —
    /// файлы LittleFS, которые отдаёт /api/state. В HTML остаются только описания
    /// страниц/виджетов и подписи.
    /// </summary>
    private static string StripProjectData(string operatorJson)
    {
        try
        {
            if (JsonNode.Parse(operatorJson) is not JsonObject root)
            {
                return operatorJson;
            }

            if (root["presets"] is JsonObject presets)
            {
                presets["items"] = new JsonArray();
            }

            if (root["settings"] is JsonObject settings)
            {
                // Схема настроек на устройство приходит из /api/state (settingsSchema),
                // а не из operator.json.
                settings["groups"] = new JsonArray();
            }

            // Демо-диагностика стенда на плате не нужна: её кнопки ничего не делают
            // на реальном устройстве.
            root.Remove("diagnostics");

            return root.ToJsonString(new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
        }
        catch
        {
            return operatorJson;
        }
    }
    private static string BuildPresetsTable(HmiProjectModel model)
    {
        var builder = new StringBuilder();
        foreach (var preset in model.Presets)
        {
            var steps = preset.Steps ?? BuildDefaultSteps(preset);
            var emitted = steps.Where(s => s.Enabled).Take(6).ToArray();
            builder.AppendLine(
                $"  {{ \"{EscapeCpp(preset.Id)}\", \"{EscapeCpp(preset.Name)}\", " +
                $"{Inv(preset.TemperatureC)}f, {preset.DurationSeconds}U, " +
                $"{(preset.Purge ? "true" : "false")}, {Inv(preset.PurgeTemperatureC)}f, {(ushort)preset.PurgeSeconds}U, " +
                $"{emitted.Length}, {{");
            foreach (var step in emitted)
            {
                var type = step.Type switch
                {
                    "purge" => "ProgramStepType::Purge",
                    "hold" => "ProgramStepType::Hold",
                    "cool" => "ProgramStepType::Cool",
                    _ => "ProgramStepType::Heat"
                };
                builder.AppendLine(
                    $"    {{ {type}, {(step.Enabled ? "true" : "false")}, " +
                    $"{Inv(step.TargetC)}f, {(ushort)Math.Clamp(step.Seconds, 0, 3600)}U, " +
                    $"{Inv(step.DoorSafeC)}f }},");
            }

            builder.AppendLine("  } },");
        }

        return builder.ToString().TrimEnd();
    }

    private static IReadOnlyList<HmiProgramStep> BuildDefaultSteps(HmiPreset preset)
    {
        var steps = new List<HmiProgramStep>();
        if (preset.Purge)
        {
            steps.Add(new HmiProgramStep("purge", true, preset.PurgeTemperatureC, preset.PurgeSeconds));
        }

        steps.Add(new HmiProgramStep("heat", true, preset.TemperatureC, 0));
        steps.Add(new HmiProgramStep("hold", true, 0, preset.DurationSeconds));
        return steps;
    }

    private static string FormatPresetDuration(int seconds)
    {
        if (seconds < 60)
        {
            return Math.Max(0, seconds) + " с";
        }

        return seconds % 60 == 0
            ? $"{seconds / 60} мин"
            : $"{seconds / 60} мин {seconds % 60} с";
    }

    // ─────────────────────────── HMI-файлы в прошивке ───────────────────────────

    internal static string BuildDeviceHtml(CaseRepository repository, HmiBundle bundle, string hmiDirectory)
    {
        var panelPath = Path.Combine(repository.SourceDirectory, "panel.json");
        if (!File.Exists(panelPath))
        {
            throw new InvalidOperationException(
                "Панель не сохранена: " + panelPath + ". Сохраните панель в редакторе и повторите генерацию.");
        }

        var panelText = File.ReadAllText(panelPath, Encoding.UTF8);
        var panel = JsonNode.Parse(panelText) as JsonObject
            ?? throw new InvalidOperationException("panel.json: ожидается JSON-объект панели.");
        var types = CollectWidgetTypes(panel);
        if (types.Count == 0)
        {
            throw new InvalidOperationException("В панели нет виджетов — нечего вшивать.");
        }

        var widgetRoot = FindWidgetRoot();
        var widgets = new JsonObject();
        foreach (var type in types)
        {
            var widgetDirectory = Path.Combine(widgetRoot, type);
            var htmlPath = Path.Combine(widgetDirectory, "widget.html");
            var cssPath = Path.Combine(widgetDirectory, "widget.css");
            var jsPath = Path.Combine(widgetDirectory, "widget.js");
            if (!File.Exists(htmlPath) || !File.Exists(cssPath) || !File.Exists(jsPath))
            {
                throw new InvalidOperationException($"Виджет «{type}» не найден в {widgetRoot}.");
            }

            var html = InlineWidget(
                File.ReadAllText(htmlPath, Encoding.UTF8),
                File.ReadAllText(cssPath, Encoding.UTF8),
                File.ReadAllText(jsPath, Encoding.UTF8));
            widgets[type] = new JsonObject { ["html"] = html };
        }

        var panelJson = EmbedJson(panelText);
        var operatorJson = EmbedJson(StripProjectData(bundle.OperatorJson));
        var widgetsJson = EmbedJson(widgets.ToJsonString(new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }));

        // Отпечаток сборки: страница отличается от прошлой даже при том же URL,
        // а браузер/встроенный просмотрщик не показывают старую копию из кэша.
        var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(panelText + operatorJson + widgetsJson)))[..12].ToLowerInvariant();

        var template = HmiGenerator.FindTemplate("device.html");
        var css = File.ReadAllText(HmiGenerator.FindTemplate("device.css"), Encoding.UTF8);
        var js = File.ReadAllText(HmiGenerator.FindTemplate("device.js"), Encoding.UTF8);
        var page = File.ReadAllText(template, Encoding.UTF8)
            .Replace("@@DEVICE_CSS@@", css, StringComparison.Ordinal)
            .Replace("@@DEVICE_JS@@", js, StringComparison.Ordinal)
            .Replace("@@PANEL_JSON@@", panelJson, StringComparison.Ordinal)
            .Replace("@@OPERATOR_JSON@@", operatorJson, StringComparison.Ordinal)
            .Replace("@@WIDGETS_JSON@@", widgetsJson, StringComparison.Ordinal)
            .Replace("@@BUILD_STAMP@@", stamp, StringComparison.Ordinal)
            .Replace("@@BUILD_DATE@@", DateTime.Now.ToString("dd.MM.yyyy HH:mm"), StringComparison.Ordinal)
            .Replace("@@PROJECT@@", EscapeHtml(bundle.Model.Title), StringComparison.Ordinal)
            .Replace("@@DEVICE@@", EscapeHtml(bundle.Model.Device), StringComparison.Ordinal);

        var left = Regex.Match(page, "@@[A-Z0-9_]+@@");
        if (left.Success)
        {
            throw new InvalidOperationException("В шаблоне device.html не заменён маркер " + left.Value);
        }

        WriteUtf8(Path.Combine(hmiDirectory, "device.html"), page);
        WriteUtf8(Path.Combine(hmiDirectory, "panel.json"), panelText);
        return page;
    }

    private static string EmbedJson(string json) =>
        json.Replace("</", "<\\/", StringComparison.Ordinal);

    private static string EscapeHtml(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string InlineWidget(string html, string css, string js)
    {
        html = Regex.Replace(
            html,
            "<link\\b[^>]*href=[\"']widget\\.css(?:\\?[^\"']*)?[\"'][^>]*>",
            "<style>" + css + "</style>",
            RegexOptions.IgnoreCase);
        html = Regex.Replace(
            html,
            "<script\\b[^>]*src=[\"']widget\\.js(?:\\?[^\"']*)?[\"'][^>]*>\\s*</script>",
            "<script>" + js + "</script>",
            RegexOptions.IgnoreCase);
        return html;
    }

    private static HashSet<string> CollectWidgetTypes(JsonObject panel)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);

        void Collect(JsonArray? items)
        {
            if (items is null) return;
            foreach (var item in items)
            {
                var type = item?["type"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(type)) types.Add(type);
            }
        }

        Collect(panel["sharedWidgets"] as JsonArray);
        if (panel["pages"] is JsonObject pages)
        {
            foreach (var page in pages)
            {
                Collect(page.Value?["widgets"] as JsonArray);
            }
        }

        return types;
    }

    private static string FindWidgetRoot()
    {
        var candidates = new[]
        {
            Path.Combine(WidgetPaths.Default.WebDir, "panel-editor", "widgets"),
            Path.Combine(AppContext.BaseDirectory, "web", "panel-editor", "widgets"),
            Path.Combine(AppContext.BaseDirectory, "WidgetsCode", "Assets", "web", "panel-editor", "widgets")
        };

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate)) return candidate;
        }

        throw new DirectoryNotFoundException(
            "Не найдены виджеты редактора: web/panel-editor/widgets рядом с программой.");
    }

    private static void RemoveOldHmiFiles(string hmiDirectory)
    {
        foreach (var name in new[] { "panel.html", "operator.css", "operator.js", "README.md", "hmi.manifest.json" })
        {
            var path = Path.Combine(hmiDirectory, name);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    internal static string BuildAssetsHeader(string deviceHtml, DateTimeOffset generatedAt)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// Сгенерировано SiaPLC-AiStudio " + generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        builder.AppendLine("// Новая панель: panel.json + operator.json + виджеты редактора в одном device.html.");
        builder.AppendLine("#pragma once");
        builder.AppendLine("#include <Arduino.h>");
        builder.AppendLine();
        AppendAsset(builder, "HMI_DEVICE_HTML", deviceHtml);
        return builder.ToString();
    }

    private static void AppendAsset(StringBuilder builder, string name, string content)
    {
        var delimiter = "SIAHMI";
        var suffix = 0;
        while (content.Contains(")" + delimiter + "\"", StringComparison.Ordinal))
        {
            suffix++;
            delimiter = "SIAHMI" + suffix;
        }

        builder.AppendLine($"static const char {name}[] PROGMEM = R\"{delimiter}({content}){delimiter}\";");
        builder.AppendLine();
    }

    // ─────────────────────────── platformio.ini ───────────────────────────

    private static string BuildPlatformIo(HmiProjectModel model, DateTimeOffset generatedAt)
    {
        var template = ReadTemplate("platformio.ini.tpl");
        var board = ToPlatformIoBoard(model.BoardId);
        var env = board.Replace('.', '-');
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ["@@PROJECT_TITLE@@"] = model.Title,
            ["@@BOARD_NAME@@"] = model.Device,
            ["@@ENV_NAME@@"] = env,
            ["@@BOARD@@"] = board,
            ["@@LIB_DEPS@@"] = StandardLibDepsText(),
            ["@@LIBDEPS_DIR@@"] = SharedLibDepsDirectory(),
            ["@@LIBLIBS_DIR@@"] = Esp32ProjectGenerator.SharedLibsDirectory()
        };

        return ApplyTemplate(template, replacements, "platformio.ini.tpl");
    }

    /// <summary>
    /// Общий каталог библиотек PlatformIO для всех проектов студии.
    /// Без него каждый проект качает библиотеки в свой generated\.pio\libdeps,
    /// и на тысяче проектов это тысячи одинаковых копий.
    /// PlatformIO сам добавляет подпапку окружения (esp32-s3-devkitc-1 и т. п.).
    /// </summary>
    public static string SharedLibDepsDirectory()
    {
        var buildRoot = Environment.GetEnvironmentVariable("SIA_BUILD_ROOT");
        if (string.IsNullOrWhiteSpace(buildRoot))
        {
            buildRoot = @"C:\SiaGlobe\NoArhive\SiaSync-Build";
        }

        var dir = Path.Combine(buildRoot, "_pio", "libdeps");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Общая библиотека исходников для всех проектов: projects берут библиотеки
    /// через lib_extra_dirs и не скачивают/не копируют их к себе.
    /// </summary>
    public static string SharedLibsDirectory()
    {
        var buildRoot = Environment.GetEnvironmentVariable("SIA_BUILD_ROOT");
        if (string.IsNullOrWhiteSpace(buildRoot))
        {
            buildRoot = @"C:\SiaGlobe\NoArhive\SiaSync-Build";
        }

        var dir = Path.Combine(buildRoot, "_pio", "libs");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Единый набор библиотек для всех проектов. PlatformIO хранит libdeps по
    /// окружению и при сборке вычищает «лишние» библиотеки; одинаковый набор
    /// в каждом проекте делает общий кеш стабильным — ничего не удаляется и не
    /// скачивается заново при переходе между проектами.
    /// </summary>
    public static readonly string[] StandardLibraries =
    {
        "marcoschwartz/LiquidCrystal_I2C@^1.1.4",
        "bblanchon/ArduinoJson@^7.2.0",
        "adafruit/Adafruit NeoPixel@^1.12.3",
        "adafruit/DHT sensor library@^1.4.6",
        "adafruit/Adafruit Unified Sensor@^1.1.14",
        "adafruit/Adafruit BME280 Library@^2.2.4",
        "adafruit/Adafruit GFX Library@^1.11.11",
        "adafruit/Adafruit SSD1306@^2.5.13",
        "claws/BH1750@^1.3.0",
        "milesburton/DallasTemperature@^3.11.0",
        "paulstoffregen/OneWire@^2.3.8",
        "miguelbalboa/MFRC522@^1.4.11",
        "madhephaestus/ESP32Servo@^3.0.5"
    };

    public static string StandardLibDepsText() =>
        string.Join(Environment.NewLine + "    ", StandardLibraries);

    private static string ToPlatformIoBoard(string boardId)    {
        // В IR: esp32-s3-devkitc-1-n16r8. В PlatformIO: esp32-s3-devkitc-1.
        var index = boardId.IndexOf("-n", StringComparison.OrdinalIgnoreCase);
        if (index > 0 && boardId.Length > index + 2
            && int.TryParse(boardId[(index + 2)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return boardId[..index];
        }

        return boardId switch
        {
            "esp32-s3-devkitc-1-n16r8" => "esp32-s3-devkitc-1",
            _ => boardId
        };
    }

    // ─────────────────────────── README и project.lock ───────────────────────────

    private static string BuildReadme(
        CaseRepository repository,
        HmiProjectModel model,
        Pins pins,
        BuildGate gate,
        DateTimeOffset generatedAt)
    {
        var builder = new StringBuilder();
        var webAuth = NetworkStandard.Load()?.WebAuth ?? true;
        builder.AppendLine($"# {model.Title} · ESP32-S3");
        builder.AppendLine();
        builder.AppendLine($"Сгенерировано SiaPLC-AiStudio {generatedAt:yyyy-MM-dd HH:mm:ss zzz} из `project.ir.json` кейса `{model.CaseId}`.");
        builder.AppendLine();
        builder.AppendLine("> **Черновик.** Прошивка не допущена к эксплуатации. " +
                           "Проверьте силовую часть 230 В, термопредохранитель, клапан и датчик специалистом.");
        builder.AppendLine();
        builder.AppendLine("## Файлы");
        builder.AppendLine();
        builder.AppendLine("```text");
        builder.AppendLine("platformio.ini");
        builder.AppendLine("src/main.cpp          драйверы и автомат автоклава");
        builder.AppendLine("src/hmi_assets.h      device.html: panel.json + operator.json + виджеты в PROGMEM");
        builder.AppendLine("hmi/                  device.html, panel.json, operator.json для просмотра");
        builder.AppendLine("project.lock          SHA-256 файлов, пины, buildGate");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("## Сборка");
        builder.AppendLine();
        builder.AppendLine("```bat");
        builder.AppendLine("pip install platformio");
        builder.AppendLine("pio run -d .");
        builder.AppendLine("pio run -d . -t upload");
        builder.AppendLine("pio device monitor -b 115200");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("Если реестр PlatformIO отдаёт 403 на скачивании NeoPixel:");
        builder.AppendLine();
        builder.AppendLine("```bat");
        builder.AppendLine("pio pkg install -d . --library \"https://github.com/adafruit/Adafruit_NeoPixel/archive/refs/tags/1.15.5.zip\"");
        builder.AppendLine("```");
        builder.AppendLine();
        builder.AppendLine("## GPIO");
        builder.AppendLine();
        builder.AppendLine("| Функция | GPIO |");
        builder.AppendLine("|---|---:|");
        builder.AppendLine($"| NTC (ADC) | {pins.Ntc} |");
        builder.AppendLine($"| Реле | {pins.Relay} |");
        builder.AppendLine($"| Зуммер | {pins.Buzzer} |");
        builder.AppendLine($"| Кнопка «Пуск» | {pins.ButtonStart} |");
        builder.AppendLine($"| Кнопка «Сброс» | {pins.ButtonReset} |");
        builder.AppendLine($"| LCD SDA | {pins.I2cSda} |");
        builder.AppendLine($"| LCD SCL | {pins.I2cScl} |");
        builder.AppendLine($"| RGB LED статуса | {pins.StatusLed} |");
        builder.AppendLine();
        builder.AppendLine("LED статуса: быстрое синее мигание — подключение WiFi; " +
                           "медленное зелёное — STA подключён; янтарное — AP; красное — авария. " +
                           "При первом подключении WiFi даётся короткий сигнал зуммером.");
        builder.AppendLine();
        builder.AppendLine("Силовая часть: 230 В → предохранитель → термопредохранитель 145 °C → реле → нагреватель. " +
                           "Монтаж выполняет квалифицированный электрик.");
        builder.AppendLine();
        builder.AppendLine("## Первый запуск");
        builder.AppendLine();
        builder.AppendLine("- STA-сеть и пароль задаются на странице **WiFi** HMI и сохраняются в NVS.");
        builder.AppendLine("- Если при генерации существовал локальный " +
                           "`Standards\\Network.json` рядом с программой (bake: true), его STA-параметры стали значениями по умолчанию для первой прошивки.");
        builder.AppendLine("- Без STA-параметров плата сразу поднимает AP `Autoclave-XXXX` " +
                           $"(пароль по умолчанию `{SettingText(model, "wifi.apPassword", "autoclave")}`).");
        builder.AppendLine("- Веб-логин по умолчанию: " +
                           $"`{SettingText(model, "web.user", "admin")}` / `{SettingText(model, "web.password", "autoclave")}`. " +
                           "Смените его до подключения к сети.");
        builder.AppendLine("- HMI: `http://192.168.4.1/` в AP или `http://<ip-платы>/` в STA.");
        builder.AppendLine(webAuth
            ? "- Состояние и изменение настроек защищены Basic Auth: браузер запросит логин при первом опросе. " +
              "Статические HMI-файлы не содержат секретов."
            : "- **Basic Auth временно отключён.** HMI и API открыты без пароля — только для стенда/отладки. " +
              "Включите флажок «Не запрашивать пароль в веб-панели» обратно на вкладке «Прошивка» (webAuth: true в Standards\\Network.json) и перегенерируйте проект. " +
              "Пароли в /api/state в этом режиме скрыты (***).");
        builder.AppendLine();
        builder.AppendLine("## Стендовый режим");
        builder.AppendLine();
        builder.AppendLine("- Включается на странице **Настройки** HMI. В шапке появляется бейдж **СТЕНД**, в журнале — запись о включении.");
        builder.AppendLine("- Подменяется только чтение датчиков. Автомат, защиты, гистерезис и реле остаются боевыми.");
        builder.AppendLine("- Виртуальная температура стартует с 25 °C: растёт при запросе нагрева и медленно остывает при выключенном нагреве.");
        builder.AppendLine("- Доступны ручная подстройка температуры и имитация обрыва датчика для проверки аварий.");
        builder.AppendLine("- **Режим не сохраняется в NVS.** После перезагрузки плата всегда стартует с реальным датчиком.");
        if (model.Sensors.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("| Датчик | Тип | Диапазон | Старт |");
            builder.AppendLine("|---|---|---:|---:|");
            foreach (var sensor in model.Sensors)
            {
                builder.AppendLine(
                    $"| {sensor.Id} · {sensor.Label} | {sensor.Kind} | " +
                    $"{Human(sensor.Min)}…{Human(sensor.Max)} {sensor.Unit} | {Human(sensor.Start)} {sensor.Unit} |");
            }
        }
        builder.AppendLine();
        builder.AppendLine("## Программы");
        builder.AppendLine();
        builder.AppendLine("| № | Название | Температура | Время | Продувка |");
        builder.AppendLine("|---:|---|---:|---:|---|");
        foreach (var preset in model.Presets)
        {
            builder.AppendLine(
                $"| {preset.Number} | {preset.Name} | {preset.TemperatureC:0} °C | " +
                $"{FormatPresetDuration(preset.DurationSeconds)} | {(preset.Purge ? "да" : "нет")} |");
        }

        builder.AppendLine();
        builder.AppendLine("Значения пресетов — предложение ИИ, а не утверждённое ТЗ.");
        builder.AppendLine();
        builder.AppendLine("## Безопасность");
        builder.AppendLine();
        builder.AppendLine("- Реле активный низкий уровень; при старте, сбросе и аварии — обесточено.");
        builder.AppendLine("- Обрыв/замыкание NTC и перегрев выше `safety.maxTemperatureC` переводят автомат в FAULT.");
        builder.AppendLine("- Продувка имеет таймаут 10 минут.");
        builder.AppendLine("- Watchdog ESP32 (task WDT) 10 секунд. Внешняя подтяжка входа реле к безопасному уровню обязательна.");
        builder.AppendLine("- Требование SAF-04 про внешний аппаратный watchdog нужно проверить: task WDT не заменяет его.");
        builder.AppendLine("- Программная защита не заменяет термопредохранитель и предохранительный клапан.");
        builder.AppendLine();
        builder.AppendLine("## Статус сборки");
        builder.AppendLine();
        builder.AppendLine($"- buildGate.allowed: `{gate.Allowed.ToString().ToLowerInvariant()}`");
        builder.AppendLine($"- deploymentAllowed: `{gate.DeploymentAllowed.ToString().ToLowerInvariant()}`");
        builder.AppendLine("- Причины:");
        foreach (var reason in gate.Reasons)
        {
            builder.AppendLine($"  - {reason}");
        }

        builder.AppendLine();
        builder.AppendLine("`project.lock` содержит SHA-256 каждого файла и параметры генерации.");
        return builder.ToString();
    }

    private static string BuildLock(
        CaseRepository repository,
        HmiProjectModel model,
        Pins pins,
        BuildGate gate,
        IReadOnlyList<GeneratedFile> files,
        PassportCatalog catalog,
        PassportValidation validation,
        DateTimeOffset generatedAt)
    {
        var irPath = Path.Combine(repository.SourceDirectory, "project.ir.json");
        var irHash = IrHash.CanonicalHash(repository.SourceDirectory);

        var lockData = new
        {
            format = "siaplc-aistudio/esp32-project/1",
            caseId = model.CaseId,
            project = model.Title,
            board = model.BoardId,
            device = model.Device,
            generatedBy = "SiaPLC-AiStudio",
            generatedAt = generatedAt.ToString("O"),
            source = "project.ir.json",
            irSha256 = irHash,
            irHashAlgorithm = IrHash.Algorithm,
            status = gate.TestOnly ? "test" : gate.DeploymentAllowed ? "approved" : "draft",
            wifiProvisioned = NetworkStandard.Load()?.ForFirmware() is not null,
            toolchain = new
            {
                platform = "espressif32@6.13.0",
                framework = "arduino",
                board = ToPlatformIoBoard(model.BoardId),
                hmi = "siaplc-aistudio/hmi/1"
            },
            passports = new
            {
                hardwareTypes = catalog.Hardware.Count,
                logicTypes = catalog.Logic.Count,
                hardwareInstances = (repository.Ir?["hardware"] as JsonArray)?.Count ?? 0,
                logicInstances = (repository.Ir?["logic"] as JsonArray)?.Count ?? 0,
                unsupported = validation.Errors.ToArray()
            },
            buildGate = new
            {
                allowed = gate.Allowed,
                deploymentAllowed = gate.DeploymentAllowed,
                approvalMode = gate.ApprovalMode,
                testOnly = gate.TestOnly,
                delegationId = gate.DelegationId,
                hardwareSafetyReview = gate.SafetyReview,
                irApproved = gate.IrApproved,
                reasons = gate.Reasons
            },
            webAuthEnabled = NetworkStandard.Load()?.WebAuth ?? true,
            pins = new
            {
                ntcAdc = pins.Ntc,
                relay = pins.Relay,
                buzzer = pins.Buzzer,
                buttonStart = pins.ButtonStart,
                buttonReset = pins.ButtonReset,
                i2cSda = pins.I2cSda,
                i2cScl = pins.I2cScl,
                statusLed = pins.StatusLed,
                statusLedType = pins.StatusLedWs2812 ? "ws2812" : "gpio"
            },
            presets = model.Presets.Select(p => new
            {
                id = p.Id,
                number = p.Number,
                name = p.Name,
                temperatureC = p.TemperatureC,
                durationSeconds = p.DurationSeconds,
                purge = p.Purge
            }).ToArray(),
            files = files.Select(f => new { path = f.RelativePath, bytes = f.Bytes, sha256 = f.Sha256 }).ToArray(),
            note = gate.TestOnly
                ? "Тестовый допуск ИИ. Только тестовая генерация/стенд; release требует человека."
                : gate.DeploymentAllowed
                    ? "IR и аппаратная проверка подтверждены."
                    : "Черновик для проверки. Не прошивать без закрытия buildGate."
        };

        return JsonSerializer.Serialize(lockData, JsonOptions);
    }

    /// <summary>
    /// Удаляет прошлую генерацию, но сохраняет .pio — иначе каждая правка
    /// шаблона заставляла бы PlatformIO заново собирать весь фреймворк.
    /// </summary>
    private static void CleanOutputDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var name = Path.GetFileName(entry);
            if (name.Equals(".pio", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    private static IReadOnlyList<GeneratedFile> CollectFiles(string directory, string exclude)
    {
        var files = new List<GeneratedFile>();
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (relative.Equals(exclude, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(".pio/", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(".git/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            files.Add(new GeneratedFile(relative, bytes.LongLength, Sha256(bytes)));
        }

        return files.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // ─────────────────────────── Шаблоны и утилиты ───────────────────────────

    internal static string ReadTemplate(string name)
    {
        var local = Path.Combine(AppContext.BaseDirectory, "codegen-templates", name);
        if (File.Exists(local))
        {
            return File.ReadAllText(local, Encoding.UTF8);
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "Codegen", "Templates", name);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate, Encoding.UTF8);
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Не найден шаблон кодогенератора «{name}». Ожидался codegen-templates\\{name}.",
            local);
    }

    internal static string ApplyTemplate(string template, IReadOnlyDictionary<string, string> replacements, string name)
    {
        var result = template;
        foreach (var (token, value) in replacements)
        {
            result = result.Replace(token, value, StringComparison.Ordinal);
        }

        var left = System.Text.RegularExpressions.Regex.Match(result, "@@[A-Z0-9_]+@@");
        if (left.Success)
        {
            throw new InvalidOperationException($"В шаблоне {name} не заменён маркер {left.Value}");
        }

        return result;
    }

    private static double Setting(HmiProjectModel model, string id, double fallback) =>
        model.DefaultNumber(id, fallback);

    private static string SettingText(HmiProjectModel model, string id, string fallback) =>
        model.Settings.TryGetValue(id, out var spec) && spec.Default is string text ? text : fallback;

    private static string Human(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string Inv(double value) =>
        value.ToString("0.0###", CultureInfo.InvariantCulture);

    private static double Num(JsonNode? node, double fallback) =>
        node is JsonValue value && value.TryGetValue<double>(out var number) ? number : fallback;

    private static string Inv(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string ParseAddress(string address)
    {
        var text = address.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
        {
            return "0x" + hex.ToString("X2", CultureInfo.InvariantCulture);
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return "0x" + number.ToString("X2", CultureInfo.InvariantCulture);
        }

        return "0x27";
    }

    private static string EscapeCpp(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void WriteUtf8(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private static IEnumerable<JsonNode?> Array(JsonNode? node) =>
        node as JsonArray ?? Enumerable.Empty<JsonNode?>();

    private static string Text(JsonNode? node, string key, string fallback = "")
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<string>();
            }
            catch
            {
                return value.ToJsonString().Trim('"');
            }
        }

        return fallback;
    }

    private static double Number(JsonNode? node, string key, double fallback = 0)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<double>();
            }
            catch
            {
                if (double.TryParse(value.ToJsonString().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }
            }
        }

        return fallback;
    }

    private static int Int(JsonNode? node, string key, int fallback) =>
        (int)Math.Round(Number(node, key, fallback));

    private static bool Bool(JsonNode? node, string key, bool fallback = false)
    {
        if (node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) && value is not null)
        {
            try
            {
                return value.GetValue<bool>();
            }
            catch
            {
                return fallback;
            }
        }

        return fallback;
    }
}
