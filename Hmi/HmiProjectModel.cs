/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Globalization;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Services;
using SiaPLC.AiStudio.Hardware;

namespace SiaPLC.AiStudio.Hmi;

/// <summary>Один декларативный шаг программы-рецепта.</summary>
public sealed record HmiProgramStep(
    string Type,
    bool Enabled,
    double TargetC,
    int Seconds,
    double DoorSafeC = 0);

/// <summary>Программа стерилизации: первично — список декларативных шагов.</summary>
public sealed record HmiPreset(
    string Id,
    int Number,
    string Name,
    IReadOnlyList<HmiProgramStep> Steps)
{
    public double TemperatureC =>
        Steps.FirstOrDefault(s => s.Type == "heat" && s.Enabled)?.TargetC ?? 0;

    public int DurationSeconds =>
        (int)Math.Round((double)(Steps.FirstOrDefault(s => s.Type == "hold" && s.Enabled)?.Seconds ?? 0));

    public bool Purge =>
        Steps.Any(s => s.Type == "purge" && s.Enabled);

    public double PurgeTemperatureC =>
        Steps.FirstOrDefault(s => s.Type == "purge" && s.Enabled)?.TargetC ?? 0;

    public int PurgeSeconds =>
        Steps.FirstOrDefault(s => s.Type == "purge" && s.Enabled)?.Seconds ?? 0;
}

/// <summary>Датчик из IR, для которого возможна стендовая эмуляция.</summary>
public sealed record HmiSensor(
    string Id,
    string Label,
    string Kind,
    string Unit,
    double Min,
    double Max,
    double Step,
    double Start);

/// <summary>Описывает один параметр, которым можно управлять из HMI.</summary>
public sealed class HmiSettingSpec
{
    public required string Id { get; init; }

    public required string Label { get; init; }

    public string Group { get; init; } = "regulation";

    /// <summary>number, integer, text или password.</summary>
    public string Type { get; init; } = "number";

    public double Min { get; init; }

    public double Max { get; init; }

    public double Step { get; init; } = 1;

    public string Unit { get; init; } = string.Empty;

    public object Default { get; init; } = 0.0;

    public string Hint { get; init; } = string.Empty;

    public bool IsNumeric => Type is "number" or "integer";

    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();
}

public sealed record HmiWifiField(
    string Id,
    string Label,
    string Type,
    string Hint);

/// <summary>
/// Модель HMI, собранная из project.ir.json. Один и тот же объект
/// используется генератором operator.json, демо-сервером и кодогенератором ESP32.
/// </summary>
public sealed class HmiProjectModel
{
    private static readonly Dictionary<string, (string Label, string Group, string Unit, double Step, string Hint)> Labels = new()
    {
        ["filter.alpha"] = ("Фильтр α", "regulation", "", 0.01, "0.01…1.0, меньше — плавнее"),
        ["hysteresis.lowerOffsetC"] = ("Гистерезис: нижний", "regulation", "°C", 0.5, "Включение ниже цели"),
        ["hysteresis.upperOffsetC"] = ("Гистерезис: верхний", "regulation", "°C", 0.5, "Выключение выше цели"),
        ["relay.pulseOnMs"] = ("Импульс: включение", "regulation", "мс", 100, "100…10000 мс"),
        ["relay.pulseOffMs"] = ("Импульс: пауза", "regulation", "мс", 100, "100…10000 мс"),
        ["calibration.offsetC"] = ("Калибровка", "regulation", "°C", 0.1, "−10…+10 °C"),
        ["safety.maxTemperatureC"] = ("Максимум температуры", "safety", "°C", 1, "Аварийный порог нагрева"),
        ["wifi.fallbackMs"] = ("Переход в AP через", "wifi", "мс", 1000, "После потери STA")
    };

    /// <summary>
    /// Датчики, для которых шаблон прошивки умеет стендовую эмуляцию.
    /// Новый тип добавляется здесь и в SensorKind шаблона esp32_main.cpp.tpl.
    /// </summary>
    private static readonly Dictionary<string, (string Label, string Kind, string Unit, double Min, double Max, double Step, double Start)> SensorSpecs = new(StringComparer.Ordinal)
    {
        ["sensor.ntc"] = ("NTC", "ntc", "°C", -40, 200, 0.5, 25)
    };

    public required string CaseId { get; init; }

    public required string Title { get; init; }

    public required string Device { get; init; }

    public required string BoardId { get; init; }

    public required IReadOnlyList<HmiPreset> Presets { get; init; }

    public required IReadOnlyList<HmiSensor> Sensors { get; init; }

    public required IReadOnlyDictionary<string, HmiSettingSpec> Settings { get; init; }

    public required IReadOnlyList<HmiWifiField> WifiFields { get; init; }

    public required string DefaultPresetId { get; init; }

    public double SafetyMaxC => DefaultNumber("safety.maxTemperatureC", 140);

    public double PurgeTargetC => DefaultNumber("purge.targetC", 125);

    private static IReadOnlyList<HmiProgramStep> ParseProgramSteps(
        JsonNode node,
        bool purgeEnabled,
        double purgeTemperature,
        int purgeSeconds,
        double workTemperature,
        int durationSeconds)
    {
        var result = new List<HmiProgramStep>();
        if (node["steps"] is JsonArray steps)
        {
            foreach (var item in steps.OfType<JsonObject>())
            {
                var type = Json.Text(item, "type");
                if (type.Length == 0)
                {
                    continue;
                }

                result.Add(new HmiProgramStep(
                    type,
                    Json.Bool(item, "enabled", true),
                    Json.Number(item, "targetC", 0),
                    (int)Math.Round(Json.Number(item, "seconds", 0)),
                    Json.Number(item, "doorSafeC", 0)));
            }
        }

        if (result.Count == 0)
        {
            if (purgeEnabled)
            {
                result.Add(new HmiProgramStep("purge", true, purgeTemperature, purgeSeconds));
            }

            result.Add(new HmiProgramStep("heat", true, workTemperature, 0));
            result.Add(new HmiProgramStep("hold", true, 0, durationSeconds));
        }

        return result;
    }

    public static double DefaultPurgeTemperature(double workTemperature, bool purgeEnabled)
    {
        if (!purgeEnabled)
        {
            return 0;
        }

        if (workTemperature <= 35)
        {
            return Math.Max(1, workTemperature - 5);
        }

        return workTemperature > 105 ? 105 : Math.Max(1, workTemperature - 5);
    }

    public static int DefaultPurgeSeconds(double workTemperature) =>
        workTemperature <= 50 ? 5 : 60;

    public double PurgeHoldSeconds => DefaultNumber("purge.holdSeconds", 60);

    public double FilterAlpha => DefaultNumber("filter.alpha", 0.2);

    public double DefaultNumber(string id, double fallback) =>
        Settings.TryGetValue(id, out var spec) && spec.Default is double number ? number : fallback;

    public static HmiProjectModel FromCase(CaseRepository repository)
    {
        var ir = repository.Ir;
        // Единый источник данных: программы и настройки из файлов TemplateBuilder.
        var externalSettings = ExternalJsonService.ReadJson(repository.CaseId, "device-settings.json");
        var externalPrograms = ExternalJsonService.ReadJson(repository.CaseId, "programs.json");
        var settings = new Dictionary<string, HmiSettingSpec>(StringComparer.Ordinal);

        foreach (var node in Json.Array(ir?["settings"]))
        {
            var id = Json.Text(node, "id");
            if (id.Length == 0 || settings.ContainsKey(id))
            {
                continue;
            }

            var type = Json.Text(node, "type", "number");
            var hasLabel = Labels.TryGetValue(id, out var meta);
            object defaultValue = type is "text" or "password"
                ? Json.Text(node, "default")
                : Json.Number(node, "default", Json.Number(node, "min", 0));

            settings[id] = new HmiSettingSpec
            {
                Id = id,
                Label = hasLabel ? meta.Label : id,
                Group = hasLabel ? meta.Group : "regulation",
                Type = type,
                Min = Json.Number(node, "min", 0),
                Max = Json.Number(node, "max", 100),
                Step = hasLabel ? meta.Step : 1,
                Unit = hasLabel ? meta.Unit : string.Empty,
                Default = defaultValue,
                Hint = hasLabel ? meta.Hint : string.Empty
            };
        }

        EnsureSetting(settings, "filter.alpha", 0.01, 1.0, 0.2);
        EnsureSetting(settings, "hysteresis.lowerOffsetC", -20, 0, -1);
        EnsureSetting(settings, "hysteresis.upperOffsetC", 0, 20, 1);
        EnsureSetting(settings, "relay.pulseOnMs", 100, 10000, 2000, "integer");
        EnsureSetting(settings, "relay.pulseOffMs", 100, 10000, 5000, "integer");
        EnsureSetting(settings, "calibration.offsetC", -10, 10, 0);
        EnsureSetting(settings, "safety.maxTemperatureC", 0, 140, 140);

        // Настройки из device-settings.json: форма показывает ровно эти поля.
        if (externalSettings?["settings"] is JsonArray externalFields)
        {
            settings.Clear();
            foreach (var node in externalFields.OfType<JsonObject>())
            {
                var tag = Json.Text(node, "tag");
                if (tag.Length == 0)
                {
                    continue;
                }

                var type = Json.Text(node, "type", "number");
                var valueNode = node["value"];
                object defaultValue = type == "select"
                    ? Json.Text(node, "value")
                    : Json.Number(node, "value", 0);
                settings[tag] = new HmiSettingSpec
                {
                    Id = tag,
                    Label = Json.Text(node, "label", tag),
                    Group = "regulation",
                    Type = type,
                    Min = Json.Number(node, "min", 0),
                    Max = Json.Number(node, "max", 100),
                    Step = Json.Number(node, "step", 1),
                    Unit = Json.Text(node, "unit"),
                    Default = defaultValue,
                    Hint = string.Empty,
                    Options = node["options"] is JsonArray optionList
                        ? optionList.Select(option => option?.ToString() ?? string.Empty).ToArray()
                        : Array.Empty<string>()
                };
            }
        }
        EnsureWifiSetting(settings, "wifi.fallbackMs", 120000, 120000, 120000, "integer");

        // Сохранённые параметры первой прошивки подставляем в панель,
        // чтобы SSID и пароль не приходилось вводить заново после перезапуска.
        // Но только при bake=true: иначе приватные креды утекают в operator.json
        // и в саму HMI-страницу каждого проекта.
        var provisioning = NetworkStandard.Load();
        var bakeWifi = provisioning?.Bake == true;
        EnsureWifiText(settings, "wifi.staSsid", "Сеть (SSID)", bakeWifi ? provisioning!.Ssid : string.Empty, "Имя домашней сети");
        EnsureWifiText(settings, "wifi.staPassword", "Пароль сети", bakeWifi ? provisioning!.Password : string.Empty, "Пароль STA");
        // Точка доступа и веб-доступ — из стандарта сети, а имя точки — по проекту:
        // у каждого устройства своя сеть, «Autoclave-01» на чужом проекте неверно.
        var network = SiaPLC.AiStudio.Hardware.NetworkStandard.Load();
        var apSsid = "SiaGlobe-" + repository.CaseId;
        var apPassword = (network?.ApPassword ?? string.Empty).Trim();
        if (apPassword.Length == 0)
        {
            apPassword = "siaglobe";
        }

        EnsureWifiText(settings, "wifi.apSsid", "Точка доступа", apSsid, "Имя сети платы");
        EnsureWifiText(settings, "wifi.apPassword", "Пароль AP", apPassword, "Сменить перед установкой");
        EnsureWifiText(settings, "web.user", "Веб-логин", "admin", "Basic Auth для изменения настроек");
        EnsureWifiText(settings, "web.password", "Веб-пароль",
            (network?.WebPassword ?? string.Empty).Length > 0 ? network!.WebPassword : apPassword,
            "Сменить перед установкой");

        var presets = new List<HmiPreset>();
        var index = 0;
        foreach (var node in Json.Array(ir?["presets"]?["items"]))
        {
            index++;
            var id = Json.Text(node, "id", $"p{index}");
            var workTemperature = Json.Number(node, "temperatureC", 121);
            var purgeEnabled = Json.Bool(node, "purge", true);
            var purgeTemperature = Json.Number(node, "purgeTemperatureC",
                DefaultPurgeTemperature(workTemperature, purgeEnabled));
            var purgeSeconds = (int)Math.Round(Json.Number(node, "purgeSeconds",
                DefaultPurgeSeconds(workTemperature)));
            if (!purgeEnabled)
            {
                purgeTemperature = 0;
            }
            else if (purgeTemperature >= workTemperature)
            {
                // Старые/ошибочные рецепты не должны греть выше цели.
                purgeTemperature = Math.Max(1, workTemperature - 5);
            }

            purgeSeconds = Math.Clamp(purgeSeconds, 0, 3600);
            var steps = ParseProgramSteps(node, purgeEnabled, purgeTemperature, purgeSeconds,
                workTemperature, (int)Math.Round(Json.Number(node, "durationSeconds", 1200)));
            presets.Add(new HmiPreset(
                id,
                index,
                Json.Text(node, "name", $"Программа {index}"),
                steps));
        }

        // Программы из programs.json: свой purge программы важнее defaultPurge.
        if (externalPrograms?["programs"] is JsonArray externalProgramList)
        {
            var profiles = new Dictionary<string, (double Cutoff, int HoldMin, bool Valve)>(StringComparer.OrdinalIgnoreCase);
            if (externalPrograms["purgeProfiles"] is JsonArray profileList)
            {
                foreach (var profile in profileList.OfType<JsonObject>())
                {
                    var profileId = Json.Text(profile, "id");
                    if (profileId.Length > 0)
                    {
                        profiles[profileId] = (
                            Json.Number(profile, "cutoff", 0),
                            (int)Math.Round(Json.Number(profile, "holdMin", 0)),
                            Json.Bool(profile, "valve", true));
                    }
                }
            }

            presets.Clear();
            index = 0;
            foreach (var node in externalProgramList.OfType<JsonObject>())
            {
                index++;
                var id = Json.Text(node, "id", $"p{index}");
                var name = Json.Text(node, "name", $"Программа {index}");
                var workTemperature = Json.Number(node, "temp", 121);
                var holdMinutes = (int)Math.Round(Json.Number(node, "holdMin", 20));
                var purgeId = Json.Text(node, "purge");
                (double Cutoff, int HoldMin, bool Valve) profileValue = default;
                var hasProfile = purgeId.Length > 0 && profiles.TryGetValue(purgeId, out profileValue);
                var purgeEnabled = hasProfile && profileValue.Valve;
                var purgeTemperature = hasProfile ? profileValue.Cutoff : 0;
                if (purgeEnabled && purgeTemperature >= workTemperature)
                {
                    purgeTemperature = Math.Max(1, workTemperature - 5);
                }

                var purgeSeconds = hasProfile ? Math.Min(3600, profileValue.HoldMin * 60) : 0;
                var durationSeconds = Math.Max(60, holdMinutes * 60);
                var programNode = new JsonObject
                {
                    ["name"] = name,
                    ["temperatureC"] = workTemperature,
                    ["durationSeconds"] = durationSeconds,
                    ["purge"] = purgeEnabled,
                    ["purgeTemperatureC"] = purgeTemperature,
                    ["purgeSeconds"] = purgeSeconds
                };
                var steps = ParseProgramSteps(programNode, purgeEnabled, purgeTemperature, purgeSeconds,
                    workTemperature, durationSeconds);
                presets.Add(new HmiPreset(id, index, name, steps));
            }
        }

        var sensors = new List<HmiSensor>();
        foreach (var node in Json.Array(ir?["hardware"]))
        {
            var passport = Json.Text(node, "passport");
            if (!SensorSpecs.TryGetValue(passport, out var meta))
            {
                continue;
            }

            var id = Json.Text(node, "id", $"sensor{sensors.Count + 1}");
            if (sensors.Any(s => s.Id == id))
            {
                continue;
            }

            sensors.Add(new HmiSensor(
                id,
                meta.Label,
                meta.Kind,
                meta.Unit,
                meta.Min,
                meta.Max,
                meta.Step,
                meta.Start));
        }

        var defaultPreset = presets.FirstOrDefault(p => p.Id == "p3")?.Id
                            ?? presets.FirstOrDefault()?.Id
                            ?? string.Empty;

        var wifiFields = new[]
        {
            new HmiWifiField("wifi.staSsid", "Сеть (SSID)", "text", "Имя домашней сети"),
            new HmiWifiField("wifi.staPassword", "Пароль сети", "password", "Пароль STA"),
            new HmiWifiField("wifi.apSsid", "Точка доступа", "text", "Имя сети платы"),
            new HmiWifiField("wifi.apPassword", "Пароль AP", "password", "Сменить перед установкой"),
            new HmiWifiField("wifi.fallbackMs", "Переход в AP через", "integer", "После потери STA"),
            new HmiWifiField("web.user", "Веб-логин", "text", "Basic Auth для изменения настроек"),
            new HmiWifiField("web.password", "Веб-пароль", "password", "Сменить перед установкой")
        };

        return new HmiProjectModel
        {
            CaseId = repository.CaseId,
            Title = Json.Text(ir, "title", repository.Title),
            Device = Json.Text(ir?["board"], "name", "ESP32-S3"),
            BoardId = Json.Text(ir?["board"], "id", "esp32-s3"),
            Presets = presets,
            Sensors = sensors,
            Settings = settings,
            WifiFields = wifiFields,
            DefaultPresetId = defaultPreset
        };
    }

    public IReadOnlyList<HmiSettingSpec> SettingsInGroup(string group) =>
        Settings.Values
            .Where(s => s.Group == group && s.Type is "number" or "integer" or "select")
            .OrderBy(s => s.Id switch
            {
                "filter.alpha" => 0,
                "hysteresis.lowerOffsetC" => 1,
                "hysteresis.upperOffsetC" => 2,
                "relay.pulseOnMs" => 3,
                "relay.pulseOffMs" => 4,
                "calibration.offsetC" => 5,
                "purge.targetC" => 6,
                "purge.holdSeconds" => 7,
                "safety.maxTemperatureC" => 8,
                _ => 99
            })
            .ToArray();

    public JsonObject BuildOperatorJson()
    {
        var statusTable = new JsonArray
        {
            Row("Температура", "temperature", "range", "по уставке", unit: "°C", decimals: 1,
                min: 0, max: 140, toneTag: "temperatureTone", statusTag: "temperatureStatus"),
            Row("Цель программы", "target", "num", "по программе", unit: "°C", decimals: 0),
            Row("Этап", "stageText", "text", "IDLE → DONE", toneTag: "stageTone", statusTag: "stageStatus"),
            Row("Нагрев", "heating", "bool", "по гистерезису", on: "включён", off: "выключен", toneTag: "heatingTone", statusTag: "heatingStatus"),
            Row("Реле", "relay", "bool", "импульсный выход", on: "вкл", off: "выкл", toneTag: "relayTone", statusTag: "relayStatus"),
            Row("Датчик NTC", "sensorText", "text", "исправен", toneTag: "sensorTone", statusTag: "sensorStatus"),
            Row("WiFi", "wifiText", "text", "STA или AP", toneTag: "wifiTone", statusTag: "wifiStatus"),
            Row("Защита", "safetyText", "text", "≤ 140 °C", toneTag: "safetyTone", statusTag: "safetyStatus")
        };

        var secondary = new JsonArray
        {
            new JsonObject { ["label"] = "Цель", ["tag"] = "target", ["kind"] = "num", ["unit"] = "°C", ["decimals"] = 0 },
            new JsonObject { ["label"] = "Осталось", ["tag"] = "remaining", ["kind"] = "time" },
            new JsonObject { ["label"] = "Нагрев", ["tag"] = "heating", ["kind"] = "bool", ["on"] = "вкл", ["off"] = "выкл" }
        };

        var actions = new JsonArray
        {
            new JsonObject { ["action"] = "start", ["label"] = "Старт", ["kind"] = "primary" },
            new JsonObject { ["action"] = "stop", ["label"] = "Стоп", ["kind"] = "danger" },
            new JsonObject { ["action"] = "reset", ["label"] = "Сброс", ["kind"] = "ghost" }
        };

        var presets = new JsonArray();
        foreach (var preset in Presets)
        {
            presets.Add(new JsonObject
            {
                ["id"] = preset.Id,
                ["no"] = preset.Number,
                ["name"] = preset.Name,
                ["steps"] = new JsonArray((preset.Steps ?? Array.Empty<HmiProgramStep>())
                    .Select(step => (JsonNode)new JsonObject
                    {
                        ["type"] = step.Type,
                        ["enabled"] = step.Enabled,
                        ["targetC"] = step.TargetC,
                        ["seconds"] = step.Seconds,
                        ["doorSafeC"] = step.DoorSafeC
                    }).ToArray()),
                ["stepsFormat"] = "siaplc/program-steps/1",
                ["purgeText"] = preset.Purge
                    ? preset.PurgeTemperatureC.ToString("0", CultureInfo.InvariantCulture) + " °C · " +
                      preset.PurgeSeconds.ToString(CultureInfo.InvariantCulture) + " с"
                    : "выкл",
                ["temperatureText"] = preset.TemperatureC.ToString("0", CultureInfo.InvariantCulture) + " °C",
                ["durationText"] = FormatDuration(preset.DurationSeconds)
            });
        }

        var settingsGroups = new JsonArray
        {
            GroupJson("Регулирование", "regulation"),
            GroupJson("Безопасность", "safety")
        };

        var wifiFields = new JsonArray();
        foreach (var field in WifiFields)
        {
            var spec = Settings[field.Id];
            var item = new JsonObject
            {
                ["id"] = field.Id,
                ["label"] = field.Label,
                ["type"] = field.Type,
                ["hint"] = field.Hint
            };

            if (spec.IsNumeric)
            {
                item["min"] = spec.Min;
                item["max"] = spec.Max;
                item["step"] = spec.Step;
                item["unit"] = spec.Unit;
                item["value"] = ToNode(spec.Default);
            }
            else
            {
                item["value"] = ToNode(spec.Default);
            }

            wifiFields.Add(item);
        }

        var pages = new JsonArray
        {
            Page("status", "Состояние"),
            Page("programs", "Программы"),
            Page("settings", "Настройки"),
            Page("wifi", "WiFi"),
            Page("events", "Журнал")
        };

        var benchSensors = new JsonArray();
        foreach (var sensor in Sensors)
        {
            benchSensors.Add(new JsonObject
            {
                ["id"] = sensor.Id,
                ["label"] = sensor.Label,
                ["kind"] = sensor.Kind,
                ["unit"] = sensor.Unit,
                ["min"] = sensor.Min,
                ["max"] = sensor.Max,
                ["step"] = sensor.Step,
                ["start"] = sensor.Start
            });
        }

        return new JsonObject
        {
            ["format"] = "siaplc-aistudio/hmi/1",
            ["generatedBy"] = "SiaPLC-AiStudio",
            ["caseId"] = CaseId,
            ["project"] = Title,
            ["device"] = Device,
            ["board"] = BoardId,
            ["source"] = "project.ir.json",
            ["api"] = new JsonObject
            {
                ["state"] = "api/state",
                ["command"] = "api/command",
                ["pollMs"] = 1000
            },
            ["pages"] = pages,
            ["status"] = new JsonObject
            {
                ["eyebrow"] = "ТЕМПЕРАТУРА",
                ["primary"] = new JsonObject
                {
                    ["tag"] = "temperature",
                    ["unit"] = "°C",
                    ["decimals"] = 1
                },
                ["stage"] = new JsonObject
                {
                    ["tag"] = "stageText",
                    ["toneTag"] = "stageTone"
                },
                ["secondary"] = secondary,
                ["progress"] = new JsonObject
                {
                    ["tag"] = "progress",
                    ["labelTag"] = "programLabel",
                    ["decimals"] = 0
                },
                ["timeline"] = new JsonArray
                {
                    new JsonObject { ["id"] = "idle", ["label"] = "Ожидание" },
                    new JsonObject { ["id"] = "purge", ["label"] = "Продувка" },
                    new JsonObject { ["id"] = "heat", ["label"] = "Нагрев" },
                    new JsonObject { ["id"] = "sterilize", ["label"] = "Стерилизация" },
                    new JsonObject { ["id"] = "done", ["label"] = "Готово" }
                },
                ["hintTag"] = "hint",
                ["actions"] = actions,
                ["table"] = new JsonObject
                {
                    ["title"] = "Параметры",
                    ["columns"] = new JsonArray { "Параметр", "Значение", "Норма", "Статус" },
                    ["rows"] = statusTable
                }
            },
            ["presets"] = new JsonObject
            {
                ["title"] = "Программы стерилизации",
                ["hint"] = "Выберите программу до пуска. Во время цикла выбор заблокирован.",
                ["tag"] = "activePreset",
                ["items"] = presets
            },
            ["settings"] = new JsonObject
            {
                ["title"] = "Настройки",
                ["hint"] = "Настройки хранятся в LittleFS. Стендовый режим — на вкладке «Стенд».",
                ["groups"] = settingsGroups
            },
            ["wifi"] = new JsonObject
            {
                ["title"] = "WiFi",
                ["hint"] = "STA — основной режим. AP поднимается через заданное время без связи.",
                ["fields"] = wifiFields
            },
            ["bench"] = new JsonObject
            {
                ["title"] = "Стендовый режим",
                ["hint"] = "Подменяется только чтение датчиков. Автомат, защиты и реле работают по-настоящему. Режим не сохраняется в NVS.",
                ["persisted"] = false,
                ["actions"] = new JsonObject
                {
                    ["toggle"] = "bench.set",
                    ["temperature"] = "bench.temperature",
                    ["fault"] = "bench.fault"
                },
                ["sensors"] = benchSensors
            },
            ["diagnostics"] = new JsonObject
            {
                ["title"] = "Диагностика (демо)",
                ["demoOnly"] = true,
                ["hint"] = "Проверка реакции панели на аварии. На плате этих кнопок не будет.",
                ["actions"] = new JsonArray
                {
                    new JsonObject { ["action"] = "diag.sensorFault", ["label"] = "Обрыв NTC", ["kind"] = "ghost" },
                    new JsonObject { ["action"] = "diag.overheat", ["label"] = "Перегрев", ["kind"] = "ghost" },
                    new JsonObject { ["action"] = "diag.clearFault", ["label"] = "Сбросить аварию", ["kind"] = "ghost" }
                }
            },
            ["notes"] = new JsonObject
            {
                ["demo"] = "Демо-сервер Studio · значения из IR",
                ["firmware"] = "Эта же панель уходит на ESP32-S3"
            }
        };
    }

    private JsonObject GroupJson(string title, string group)
    {
        var fields = new JsonArray();
        foreach (var spec in SettingsInGroup(group))
        {
            fields.Add(new JsonObject
            {
                ["id"] = spec.Id,
                ["label"] = spec.Label,
                ["type"] = spec.Type,
                ["min"] = spec.Min,
                ["max"] = spec.Max,
                ["step"] = spec.Step,
                ["unit"] = spec.Unit,
                ["value"] = ToNode(spec.Default),
                ["hint"] = spec.Hint,
                ["options"] = spec.Type == "select"
                    ? new JsonArray(spec.Options.Select(option => (JsonNode?)JsonValue.Create(option)).ToArray())
                    : new JsonArray()
            });
        }

        return new JsonObject { ["title"] = title, ["fields"] = fields };
    }

    private static JsonObject Page(string id, string title) => new() { ["id"] = id, ["title"] = title };

    private static JsonObject Row(
        string label,
        string tag,
        string kind,
        string norm,
        string unit = "",
        int decimals = 0,
        double? min = null,
        double? max = null,
        string? on = null,
        string? off = null,
        string? toneTag = null,
        string? statusTag = null)
    {
        var row = new JsonObject
        {
            ["label"] = label,
            ["tag"] = tag,
            ["kind"] = kind,
            ["norm"] = norm
        };

        if (unit.Length > 0)
        {
            row["unit"] = unit;
        }

        if (decimals > 0)
        {
            row["decimals"] = decimals;
        }

        if (min is not null)
        {
            row["min"] = min.Value;
        }

        if (max is not null)
        {
            row["max"] = max.Value;
        }

        if (on is not null)
        {
            row["on"] = on;
        }

        if (off is not null)
        {
            row["off"] = off;
        }

        if (toneTag is not null)
        {
            row["toneTag"] = toneTag;
        }

        if (statusTag is not null)
        {
            row["statusTag"] = statusTag;
        }

        return row;
    }

    private static string FormatDuration(int seconds)
    {
        if (seconds < 60)
        {
            return $"{Math.Max(0, seconds)} с";
        }

        var minutes = seconds / 60;
        var rest = seconds % 60;
        return rest == 0 ? $"{minutes} мин" : $"{minutes}:{rest:00}";
    }

    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        double number => JsonValue.Create(number),
        int number => JsonValue.Create(number),
        bool flag => JsonValue.Create(flag),
        string text => JsonValue.Create(text),
        _ => JsonValue.Create(value.ToString())
    };

    private static void EnsureSetting(
        Dictionary<string, HmiSettingSpec> settings,
        string id,
        double min,
        double max,
        double defaultValue,
        string type = "number")
    {
        if (settings.ContainsKey(id))
        {
            return;
        }

        Labels.TryGetValue(id, out var meta);
        settings[id] = new HmiSettingSpec
        {
            Id = id,
            Label = meta.Label ?? id,
            Group = meta.Group ?? "regulation",
            Type = type,
            Min = min,
            Max = max,
            Step = meta.Step > 0 ? meta.Step : 1,
            Unit = meta.Unit ?? string.Empty,
            Default = defaultValue,
            Hint = meta.Hint ?? string.Empty
        };
    }

    private static void EnsureWifiSetting(
        Dictionary<string, HmiSettingSpec> settings,
        string id,
        double min,
        double max,
        double defaultValue,
        string type)
    {
        if (settings.ContainsKey(id))
        {
            return;
        }

        Labels.TryGetValue(id, out var meta);
        settings[id] = new HmiSettingSpec
        {
            Id = id,
            Label = meta.Label ?? id,
            Group = "wifi",
            Type = type,
            Min = min,
            Max = max,
            Step = meta.Step > 0 ? meta.Step : 1000,
            Unit = meta.Unit ?? string.Empty,
            Default = defaultValue,
            Hint = meta.Hint ?? string.Empty
        };
    }

    private static void EnsureWifiText(
        Dictionary<string, HmiSettingSpec> settings,
        string id,
        string label,
        string defaultValue,
        string hint)
    {
        if (settings.ContainsKey(id))
        {
            return;
        }

        settings[id] = new HmiSettingSpec
        {
            Id = id,
            Label = label,
            Group = "wifi",
            Type = id.EndsWith("password", StringComparison.OrdinalIgnoreCase) ? "password" : "text",
            Default = defaultValue,
            Hint = hint
        };
    }
}

internal static class Json
{
    public static IEnumerable<JsonNode?> Array(JsonNode? node) =>
        node as JsonArray ?? Enumerable.Empty<JsonNode?>();

    public static string Text(JsonNode? node, string key, string fallback = "")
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

    public static double Number(JsonNode? node, string key, double fallback = 0)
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

    public static bool Bool(JsonNode? node, string key, bool fallback = false)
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
