/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Globalization;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Hmi;

public enum HmiRunState
{
    Idle,
    Purge,
    Heat,
    Sterilize,
    Cool,
    Done,
    Fault
}

public sealed record HmiLogEntry(DateTime At, string Level, string Text);

public sealed record HmiCommandResult(int Status, object Body);

/// <summary>
/// Демо-движок автоклава для HMI-сервера Studio. Повторяет конечный автомат
/// IR: IDLE → PURGE → HEAT → STERILIZE → DONE, авария — в FAULT.
/// Значения программы, настроек и пределов берутся из IR, а не из UI-макета.
/// </summary>
public sealed class HmiSimulator
{
    private const double AmbientC = 22.0;
    private const double PurgeTimeoutSeconds = 600;
    // Реальный адрес плата получает по DHCP и присылает сама.
    private const string DemoStaIp = "DHCP";

    private readonly object _gate = new();
    private readonly HmiProjectModel _model;
    private readonly Dictionary<string, object?> _settings = new(StringComparer.Ordinal);
    private readonly List<HmiLogEntry> _log = new();
    private readonly List<HmiPreset> _presets;
    // Очередь запуска (режим по умолчанию): по умолчанию все программы в порядке IR.
    // Пока отображается в hmi_table; команды постановки/снятия — следующий шаг.
    private readonly List<string> _queue = new();

    private double _temperature = 23.5;
    private double _measured = 23.5;
    private bool _benchEnabled;
    private bool _benchFault;
    private double _benchTemperature = 25;
    private double _benchSetTemperature = 25;
    private double _target;
    private double _duration;
    private double _remaining;
    private double _purgeHold;
    private double _purgeTime;
    private double _uptime;
    private double _progress;
    private int _activeIndex;
    private int _stepIndex;
    private HmiRunState _state = HmiRunState.Idle;
    private string _fault = string.Empty;
    private bool _sensorValid = true;
    private bool _heatDemand;
    private bool _relayOn;
    private double _pulseTimer;
    private double _beepTimer;
    private int _beeps;
    private bool _buzzerOn;
    private bool _purgeAtTempLogged;
    private bool _wifiConnected = true;
    private bool _apActive;
    private double _rssi = -58;

    public HmiSimulator(HmiProjectModel model)
    {
        _model = model;
        _presets = model.Presets.ToList();
        _queue.AddRange(_presets.Select(preset => preset.Id));
        _benchSetTemperature = model.Sensors.FirstOrDefault()?.Start ?? 25;
        _benchTemperature = _benchSetTemperature;

        foreach (var spec in model.Settings.Values)
        {
            _settings[spec.Id] = spec.Default;
        }

        _activeIndex = Math.Max(0, _presets.FindIndex(p => p.Id == model.DefaultPresetId));
        if (_presets.Count > 0)
        {
            var preset = _presets[_activeIndex];
            _target = preset.TemperatureC;
            _duration = preset.DurationSeconds;
            _remaining = _duration;
        }

        Log("info", $"Демо-сервер запущен · {model.Title} · {model.Device}");
        Log("info", "Данные программы берутся из project.ir.json");
    }

    public HmiProjectModel Model => _model;

    /// <summary>Демо ускоряет технологическое время в 30 раз.</summary>
    public double TimeScale => 30.0;

    public HmiPreset? ActivePreset =>
        _presets.Count == 0 ? null : _presets[Math.Clamp(_activeIndex, 0, _presets.Count - 1)];

    public object Snapshot()
    {
        lock (_gate)
        {
            return SnapshotLocked();
        }
    }

    public void Tick(double seconds)
    {
        lock (_gate)
        {
            TickLocked(seconds);
        }
    }

    public HmiCommandResult Command(JsonObject? command)
    {
        lock (_gate)
        {
            var action = command?["action"]?.GetValue<string>()?.Trim().ToLowerInvariant() ?? string.Empty;
            return action switch
            {
                "start" => Start(),
                "stop" => Stop(),
                "reset" => Reset(),
                // Кнопки панели автоклава шлют имена команд прошивки:
                // без этих алиасов редактор интерфейса получал 400 и ПУСК не работал.
                "program1_start" => Start(),
                "program1_stop" => Stop(),
                "program1_reset" => Reset(),
                "selectpreset" => SelectPreset(command),
                "presets.save" => SavePresets(command),
                "settings.save" => SaveSettings(command),
                "wifi.save" => SaveWifi(command),
                "bench.set" => BenchSet(command),
                "bench.temperature" => BenchTemperature(command),
                "bench.fault" => BenchFault(command),
                "diag.sensorfault" => SimulateSensorFault(),
                "diag.overheat" => SimulateOverheat(),
                "diag.clearfault" => Reset(),
                _ => Error(400, $"Неизвестная команда «{action}»")
            };
        }
    }

    // ─────────────────────────── Такт симуляции ───────────────────────────

    private void TickLocked(double seconds)
    {
        if (seconds <= 0)
        {
            return;
        }

        var dt = Math.Min(seconds, 0.5);
        _uptime += dt;
        var safetyMax = GetNumber("safety.maxTemperatureC", _model.SafetyMaxC);

        if (_state == HmiRunState.Fault && _sensorValid && _temperature > safetyMax)
        {
            // Перегрев в демо: даём температуре остыть, но нагрев не включаем.
            _temperature += (AmbientC - _temperature) * (1 - Math.Exp(-dt / 25.0));
        }
        else
        {
            var equilibrium = _heatDemand && _sensorValid && _state != HmiRunState.Fault ? 168.0 : AmbientC;
            var tau = _heatDemand ? 28.0 : 75.0;
            _temperature += (equilibrium - _temperature) * (1 - Math.Exp(-dt / tau));
        }

        _temperature = Math.Clamp(_temperature, 15, 180);

        if (_sensorValid)
        {
            var noise = 0.12 * Math.Sin(_uptime * 3.1) + 0.05 * Math.Sin(_uptime * 11.7);
            var raw = _temperature + GetNumber("calibration.offsetC", 0) + noise;
            var alpha = Math.Clamp(GetNumber("filter.alpha", 0.2), 0.01, 1.0);
            var effective = 1 - Math.Pow(1 - alpha, dt);
            _measured += effective * (raw - _measured);
        }

        if (_benchEnabled)
        {
            if (_benchFault)
            {
                _sensorValid = false;
            }
            else
            {
                // Стендовая температура живёт как реальная: растёт при нагреве.
                // Раньше она жёстко перезаписывалась заданным числом, поэтому
                // в редакторе при Пуске ничего не менялось.
                var benchHeating = _heatDemand && _state != HmiRunState.Fault;
                if (benchHeating)
                {
                    _benchTemperature += 0.9 * dt;
                }
                else
                {
                    _benchTemperature += (AmbientC - _benchTemperature) * (1 - Math.Exp(-dt / 600.0));
                }

                _benchTemperature = Math.Clamp(_benchTemperature, -40, 200);
                _temperature = _benchTemperature;
                _measured = _benchTemperature;
                _sensorValid = true;
            }
        }

        if (_sensorValid && _measured > safetyMax + 0.5 && _state != HmiRunState.Fault)
        {
            EnterFault($"Перегрев {_measured.ToString("0.0", CultureInfo.InvariantCulture)} °C (предел {safetyMax:0} °C)");
        }
        StateStep(dt);
        UpdateControl(dt);
        UpdateBeep(dt);

        _rssi = -56 + 4 * Math.Sin(_uptime / 9);
    }

    private HmiProgramStep? ActiveStep()
    {
        var preset = ActivePreset;
        if (preset is null || preset.Steps is null)
        {
            return null;
        }

        if (_stepIndex < 0 || _stepIndex >= preset.Steps.Count)
        {
            return null;
        }

        return preset.Steps[_stepIndex];
    }

    private void BeginStep()
    {
        var preset = ActivePreset;
        if (preset?.Steps is null)
        {
            _state = HmiRunState.Done;
            _heatDemand = false;
            return;
        }

        while (_stepIndex < preset.Steps.Count && !preset.Steps[_stepIndex].Enabled)
        {
            _stepIndex++;
        }

        var step = ActiveStep();
        if (step is null)
        {
            _state = HmiRunState.Done;
            _heatDemand = false;
            _remaining = 0;
            _progress = 100;
            _beeps = 3;
            _beepTimer = 0;
            Log("ok", "Программа завершена · нагрев выключен");
            return;
        }

        _purgeHold = 0;
        _purgeTime = 0;
        _purgeAtTempLogged = false;
        switch (step.Type)
        {
            case "purge":
                _state = HmiRunState.Purge;
                _target = step.TargetC;
                break;
            case "hold":
                _state = HmiRunState.Sterilize;
                _duration = Math.Max(1, step.Seconds);
                _remaining = _duration;
                break;
            case "cool":
                _state = HmiRunState.Cool;
                _target = step.TargetC;
                _heatDemand = false;
                break;
            default:
                _state = HmiRunState.Heat;
                _target = step.TargetC;
                break;
        }
    }

    private void NextStep()
    {
        _stepIndex++;
        BeginStep();
    }

    private void StateStep(double dt)
    {
        var step = ActiveStep();
        if (step is null)
        {
            if (_state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize or HmiRunState.Cool)
            {
                NextStep();
            }
            return;
        }

        if (step.Type == "purge")
        {
            if (!_sensorValid)
            {
                EnterFault("Обрыв датчика NTC");
                return;
            }

            _purgeTime += dt;
            var purgeLower = step.TargetC + GetNumber("hysteresis.lowerOffsetC", -1);
            if (_measured >= purgeLower)
            {
                if (!_purgeAtTempLogged)
                {
                    _purgeAtTempLogged = true;
                    _beeps = 2;
                    _beepTimer = 0;
                    Log("ok", $"Продувка: достигнуто {step.TargetC:0} °C");
                }

                _purgeHold += dt * TimeScale;
            }

            var hold = Math.Max(1, step.Seconds);
            _progress = Math.Min(10, 5 + 5 * (_purgeHold / hold));
            if (_purgeHold >= hold)
            {
                Log("ok", "Продувка завершена, выход на температуру");
                NextStep();
                return;
            }

            if (_purgeTime > PurgeTimeoutSeconds)
            {
                EnterFault("Продувка не достигла температуры за 10 мин");
            }
            return;
        }

        if (step.Type == "heat")
        {
            if (!_sensorValid)
            {
                EnterFault("Обрыв датчика NTC");
                return;
            }

            _progress = 10 + 15 * Math.Clamp((_measured - AmbientC) / Math.Max(1, _target - AmbientC), 0, 1);
            if (_measured >= _target)
            {
                NextStep();
            }
            return;
        }

        if (step.Type == "hold")
        {
            if (!_sensorValid)
            {
                EnterFault("Обрыв датчика NTC");
                return;
            }

            _remaining -= dt * TimeScale;
            _progress = 25 + 75 * (1 - Math.Clamp(_remaining / Math.Max(1, _duration), 0, 1));
            if (_remaining <= 0)
            {
                _remaining = 0;
                NextStep();
            }
            return;
        }

        if (step.Type == "cool")
        {
            if (!_sensorValid)
            {
                EnterFault("Обрыв датчика NTC");
                return;
            }

            _heatDemand = false;
            if (_measured <= _target + 0.5)
            {
                NextStep();
            }
            return;
        }
    }

    private void UpdateControl(double dt)
    {
        var wasDemanding = _heatDemand;

        if (!_sensorValid || _state == HmiRunState.Fault)
        {
            _heatDemand = false;
        }
        else if (_state == HmiRunState.Purge)
        {
            _heatDemand = _measured < _target - 0.3;
        }
        else if (_state is HmiRunState.Heat or HmiRunState.Sterilize)
        {
            var lower = _target + GetNumber("hysteresis.lowerOffsetC", -1);
            var upper = _target + GetNumber("hysteresis.upperOffsetC", 1);
            if (_measured <= lower)
            {
                _heatDemand = true;
            }
            else if (_measured >= upper)
            {
                _heatDemand = false;
            }
        }
        else
        {
            _heatDemand = false;
        }

        // Для отображения «Нагрев» важен спрос, а не текущая фаза импульса.
        if (_heatDemand && !wasDemanding)
        {
            _relayOn = true;
            _pulseTimer = 0;
        }

        if (!_heatDemand)
        {
            _relayOn = false;
            _pulseTimer = 0;
            return;
        }

        _pulseTimer += dt;
        var onSeconds = GetNumber("relay.pulseOnMs", 2000) / 1000.0;
        var offSeconds = GetNumber("relay.pulseOffMs", 5000) / 1000.0;
        if (_relayOn && _pulseTimer >= onSeconds)
        {
            _relayOn = false;
            _pulseTimer = 0;
        }
        else if (!_relayOn && _pulseTimer >= offSeconds)
        {
            _relayOn = true;
            _pulseTimer = 0;
        }
    }

    private void UpdateBeep(double dt)
    {
        if (_state == HmiRunState.Fault)
        {
            _buzzerOn = true;
            return;
        }

        if (_beeps <= 0)
        {
            _buzzerOn = false;
            return;
        }

        _beepTimer += dt;
        _buzzerOn = (_beepTimer % 0.6) < 0.3;
        if (_beepTimer >= _beeps * 0.6)
        {
            _beeps = 0;
            _buzzerOn = false;
        }
    }

    // ─────────────────────────── Команды ───────────────────────────

    private HmiCommandResult Start()
    {
        if (_state == HmiRunState.Fault)
        {
            return Error(409, "Сначала сбросьте аварию");
        }

        if (!_sensorValid)
        {
            return Error(409, "Датчик NTC неисправен — пуск запрещён");
        }

        if (_state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize or HmiRunState.Cool)
        {
            return Error(409, "Программа уже выполняется");
        }

        var preset = ActivePreset;
        if (preset is null || preset.Steps is null || preset.Steps.Count == 0)
        {
            return Error(409, "В проекте нет программ");
        }

        _stepIndex = 0;
        _progress = 0;
        _heatDemand = false;
        _relayOn = false;
        _beeps = 0;
        _buzzerOn = false;
        BeginStep();
        Log("info", $"Пуск: {preset.Name} · {preset.TemperatureC:0} °C · {FormatDuration(preset.DurationSeconds)}");
        return Ok(_state == HmiRunState.Purge ? "Пуск: продувка" : "Пуск: нагрев");
    }

    private HmiCommandResult Stop()
    {
        if (_state == HmiRunState.Fault)
        {
            return Error(409, "Сначала сбросьте аварию");
        }

        if (_state == HmiRunState.Idle)
        {
            return Ok("Уже остановлено");
        }

        _state = HmiRunState.Idle;
        _heatDemand = false;
        _relayOn = false;
        _beeps = 0;
        _buzzerOn = false;
        _progress = 0;
        _purgeHold = 0;
        _remaining = _duration;
        Log("warn", "Остановлено оператором");
        return Ok("Программа остановлена");
    }

    private HmiCommandResult Reset()
    {
        var hadFault = _state == HmiRunState.Fault;
        var wasRunning = _state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize;

        if (hadFault)
        {
            _fault = string.Empty;
            _sensorValid = true;
            if (_temperature > _model.SafetyMaxC - 5)
            {
                // Демо: не заставляем ждать реального остывания сосуда.
                _temperature = 34;
                _measured = 34;
            }
        }

        _state = HmiRunState.Idle;
        _heatDemand = false;
        _relayOn = false;
        _beeps = 0;
        _buzzerOn = false;
        _stepIndex = 0;
        _purgeHold = 0;
        _purgeTime = 0;
        _progress = 0;
        _remaining = _duration;

        if (_benchEnabled && !_benchFault)
        {
            _benchTemperature = _benchSetTemperature;
            _temperature = _benchTemperature;
            _measured = _benchTemperature;
            _sensorValid = true;
            Log("info", $"Стенд: NTC возвращён к {_benchTemperature.ToString("0.0", CultureInfo.InvariantCulture)} °C");
        }

        if (hadFault)
        {
            Log("ok", "Авария сброшена");
            return Ok("Авария сброшена");
        }

        if (wasRunning)
        {
            Log("warn", "Программа сброшена");
            return Ok("Программа сброшена");
        }

        Log("info", "Сброс выполнен");
        return Ok("Сброс выполнен");
    }

    private HmiCommandResult SelectPreset(JsonObject? command)
    {
        if (_state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize)
        {
            return Error(409, "Нельзя менять программу во время цикла");
        }

        var id = command?["id"]?.GetValue<string>();
        var index = _presets.FindIndex(p => p.Id == id);
        if (index < 0)
        {
            return Error(400, $"Неизвестная программа «{id}»");
        }

        _activeIndex = index;
        var preset = _presets[index];
        _target = preset.TemperatureC;
        _duration = preset.DurationSeconds;
        _remaining = _duration;
        _progress = 0;
        if (_state == HmiRunState.Done)
        {
            _state = HmiRunState.Idle;
        }

        Log("ok", $"Выбрана программа {preset.Number}: {preset.Name}");
        return Ok($"Выбрана {preset.Name}");
    }

    private static IReadOnlyList<HmiProgramStep> ParseSteps(
        JsonObject item,
        bool purgeEnabled,
        double purgeTemperature,
        int purgeSeconds,
        double temperature,
        int duration)
    {
        var result = new List<HmiProgramStep>();
        if (item["steps"] is JsonArray steps)
        {
            foreach (var node in steps.OfType<JsonObject>())
            {
                var type = node["type"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (type.Length == 0)
                {
                    continue;
                }

                result.Add(new HmiProgramStep(
                    type,
                    node["enabled"]?.GetValue<bool>() ?? true,
                    TryNumber(node["targetC"], out var target) ? target : 0,
                    TryNumber(node["seconds"], out var seconds) ? (int)Math.Round(seconds) : 0,
                    TryNumber(node["doorSafeC"], out var safe) ? safe : 0));
            }
        }

        if (result.Count == 0)
        {
            if (purgeEnabled)
            {
                result.Add(new HmiProgramStep("purge", true, purgeTemperature, purgeSeconds));
            }

            result.Add(new HmiProgramStep("heat", true, temperature, 0));
            result.Add(new HmiProgramStep("hold", true, 0, duration));
        }

        return result;
    }

    private HmiCommandResult SavePresets(JsonObject? command)
    {
        if (_state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize or HmiRunState.Cool)
        {
            return Error(409, "Нельзя менять программы во время цикла");
        }

        if (command?["items"] is not JsonArray items)
        {
            return Error(400, "Нужен массив items");
        }

        if (items.Count == 0)
        {
            return Error(400, "Нужна хотя бы одна программа");
        }

        if (items.Count > 12)
        {
            return Error(400, "Не больше 12 программ");
        }

        var next = new List<HmiPreset>(items.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in items)
        {
            if (node is not JsonObject item)
            {
                return Error(400, "Каждая программа — объект");
            }

            var id = item["id"]?.GetValue<string>()?.Trim() ?? string.Empty;
            var name = item["name"]?.GetValue<string>()?.Trim() ?? string.Empty;
            if (id.Length == 0 || id.Length > 11)
            {
                return Error(400, "ID программы: от 1 до 11 символов");
            }

            if (!ids.Add(id))
            {
                return Error(400, $"Повторяется ID программы «{id}»");
            }

            if (name.Length == 0 || name.Length > 31)
            {
                return Error(400, "Название программы: от 1 до 31 символа");
            }

            // Новый формат: всё приходит в steps; плоские поля понимаем только
            // как совместимость со старым клиентом/NVS.
            var hasSteps = item["steps"] is JsonArray { Count: > 0 };
            IReadOnlyList<HmiProgramStep> steps;
            double temperature;
            int duration;
            bool purgeEnabled;
            double purgeTemperature;
            int purgeSeconds;

            if (hasSteps)
            {
                steps = ParseSteps(item, false, 0, 0, 0, 0);
                var heat = steps.FirstOrDefault(s => s.Type == "heat" && s.Enabled);
                var hold = steps.FirstOrDefault(s => s.Type == "hold" && s.Enabled);
                var purge = steps.FirstOrDefault(s => s.Type == "purge" && s.Enabled);
                temperature = heat?.TargetC ?? 0;
                duration = hold?.Seconds ?? 0;
                purgeEnabled = purge is not null;
                purgeTemperature = purge?.TargetC ?? 0;
                purgeSeconds = purge?.Seconds ?? 0;

                if (steps.Count == 0)
                {
                    return Error(400, $"{name}: нужен хотя бы один шаг");
                }

                foreach (var step in steps)
                {
                    if (step.Type is not ("purge" or "heat" or "hold" or "cool"))
                    {
                        return Error(400, $"{name}: неизвестный тип шага «{step.Type}»");
                    }

                    if (step.Type is "purge" or "heat" or "cool"
                        && (step.TargetC < 0 || step.TargetC > 140))
                    {
                        return Error(400, $"{name}: температура шага 0…140 °C");
                    }

                    if (step.Seconds < 0 || step.Seconds > 86400)
                    {
                        return Error(400, $"{name}: время шага 0…86400 с");
                    }

                    if (step.Type == "cool" && (step.DoorSafeC < 0 || step.DoorSafeC > 140))
                    {
                        return Error(400, $"{name}: T двери 0…140 °C");
                    }
                }
            }
            else
            {
                if (!TryNumber(item["temperatureC"], out temperature) || temperature < 0 || temperature > 140)
                {
                    return Error(400, $"{name}: температура 0…140 °C");
                }

                if (!TryNumber(item["durationSeconds"], out var legacyDuration)
                    || legacyDuration < 1 || legacyDuration > 86400)
                {
                    return Error(400, $"{name}: время от 1 с до 24 ч");
                }

                duration = (int)Math.Round(legacyDuration);
                purgeEnabled = item["purge"]?.GetValue<bool>() ?? false;
                purgeTemperature = TryNumber(item["purgeTemperatureC"], out var parsedPurge)
                    ? parsedPurge
                    : HmiProjectModel.DefaultPurgeTemperature(temperature, purgeEnabled);
                purgeSeconds = TryNumber(item["purgeSeconds"], out var parsedSeconds)
                    ? (int)Math.Round(parsedSeconds)
                    : HmiProjectModel.DefaultPurgeSeconds(temperature);
                steps = ParseSteps(item, purgeEnabled, purgeTemperature, purgeSeconds, temperature, duration);
            }

            if (temperature < 0 || temperature > 140)
            {
                return Error(400, $"{name}: температура 0…140 °C");
            }

            if (duration < 1 || duration > 86400)
            {
                return Error(400, $"{name}: время от 1 с до 24 ч");
            }

            if (!purgeEnabled)
            {
                purgeTemperature = 0;
            }
            else if (purgeTemperature >= temperature)
            {
                return Error(400, $"{name}: температура продувки должна быть ниже уставки");
            }

            if (purgeSeconds < 0 || purgeSeconds > 3600)
            {
                return Error(400, $"{name}: время продувки 0…3600 с");
            }

            next.Add(new HmiPreset(
                id,
                next.Count + 1,
                name,
                steps));
        }

        var activeId = ActivePreset?.Id;
        _presets.Clear();
        _presets.AddRange(next);
        _activeIndex = activeId is null ? 0 : _presets.FindIndex(p => p.Id == activeId);
        if (_activeIndex < 0)
        {
            _activeIndex = 0;
        }

        var preset = _presets[_activeIndex];
        _target = preset.TemperatureC;
        _duration = preset.DurationSeconds;
        _remaining = _duration;
        _progress = 0;
        if (_state == HmiRunState.Done)
        {
            _state = HmiRunState.Idle;
        }

        Log("ok", $"Программы сохранены · {_presets.Count}");
        return Ok("Программы сохранены");
    }

    private HmiCommandResult SaveSettings(JsonObject? command)
    {
        if (command?["values"] is not JsonObject values)
        {
            return Error(400, "Нужен объект values");
        }

        var applied = 0;
        foreach (var pair in values)
        {
            if (!_model.Settings.TryGetValue(pair.Key, out var spec) || spec.Group == "wifi")
            {
                continue;
            }

            if (spec.IsNumeric)
            {
                if (!TryNumber(pair.Value, out var number))
                {
                    return Error(400, $"{spec.Label}: нужно число");
                }

                if (number < spec.Min - 0.0001 || number > spec.Max + 0.0001)
                {
                    return Error(400, $"{spec.Label}: допустимо {spec.Min:0.##}…{spec.Max:0.##} {spec.Unit}".Trim());
                }

                _settings[pair.Key] = spec.Type == "integer" ? Math.Round(number) : number;
            }
            else
            {
                _settings[pair.Key] = pair.Value?.GetValue<string>() ?? string.Empty;
            }

            applied++;
        }

        Log("ok", $"Настройки сохранены · {applied} параметров");
        return Ok("Настройки сохранены");
    }

    private HmiCommandResult SaveWifi(JsonObject? command)
    {
        if (command?["values"] is not JsonObject values)
        {
            return Error(400, "Нужен объект values");
        }

        var applied = 0;
        foreach (var pair in values)
        {
            if (!_model.Settings.ContainsKey(pair.Key)
                || (!pair.Key.StartsWith("wifi.", StringComparison.Ordinal)
                    && !pair.Key.StartsWith("web.", StringComparison.Ordinal)))
            {
                continue;
            }

            if (pair.Key == "wifi.fallbackMs")
            {
                if (!TryNumber(pair.Value, out var ms) || ms < 10000 || ms > 600000)
                {
                    return Error(400, "Переход в AP: допустимо 10…600 с");
                }

                _settings[pair.Key] = Math.Round(ms);
            }
            else
            {
                _settings[pair.Key] = pair.Value?.GetValue<string>() ?? string.Empty;
            }

            applied++;
        }

        var apSsid = GetText("wifi.apSsid");
        if (apSsid.Length == 0)
        {
            return Error(400, "Имя точки доступа не может быть пустым");
        }

        if (GetText("web.user").Length == 0 || GetText("web.password").Length < 4)
        {
            return Error(400, "Веб-логин и пароль (от 4 символов) обязательны");
        }

        var staSsid = GetText("wifi.staSsid");
        _wifiConnected = staSsid.Length > 0;
        _apActive = !_wifiConnected;
        Log("ok", $"WiFi сохранён · {applied} параметров (демо, применится после перезагрузки)");
        return Ok("WiFi сохранён (демо)");
    }

    private HmiCommandResult BenchSet(JsonObject? command)
    {
        var enabled = command?["enabled"]?.GetValue<bool>() ?? false;
        _benchEnabled = enabled;

        if (!enabled)
        {
            _benchFault = false;
            _sensorValid = true;
        }
        else
        {
            // Включение стенда сбрасывает аварию и ставит датчик на стартовое значение.
            var hadFault = _state == HmiRunState.Fault;
            if (hadFault)
            {
                _state = HmiRunState.Idle;
                _fault = string.Empty;
                _heatDemand = false;
                _relayOn = false;
                _progress = 0;
                Log("ok", "Стенд включён · авария сброшена");
            }

            _benchFault = false;
            _sensorValid = true;
            _benchTemperature = _benchSetTemperature;
            _temperature = _benchTemperature;
            _measured = _benchTemperature;
        }

        Log("info", enabled ? "Стенд включён" : "Стенд выключен");
        return Ok(enabled ? "Стенд включён" : "Стенд выключен");
    }

    private HmiCommandResult BenchTemperature(JsonObject? command)
    {
        if (!_benchEnabled)
        {
            return Error(409, "Стенд выключен");
        }

        var value = command?["value"]?.GetValue<double>() ?? double.NaN;
        if (double.IsNaN(value) || value < -40 || value > 200)
        {
            return Error(400, "Температура стенда: от -40 до 200 °C");
        }

        _benchTemperature = value;
        _benchSetTemperature = value;
        _temperature = value;
        _measured = value;
        _benchFault = false;
        _sensorValid = true;
        return Ok($"Стенд: {value.ToString("0.0", CultureInfo.InvariantCulture)} °C");
    }

    private HmiCommandResult BenchFault(JsonObject? command)
    {
        if (!_benchEnabled)
        {
            return Error(409, "Стенд выключен");
        }

        var enabled = command?["enabled"]?.GetValue<bool>() ?? false;
        _benchFault = enabled;
        _sensorValid = !enabled;
        return Ok(enabled ? "Стенд: обрыв NTC" : "Стенд: датчик восстановлен");
    }

    private HmiCommandResult SimulateSensorFault()
    {
        _sensorValid = false;
        EnterFault("Обрыв датчика NTC (демонстрация)");
        return Ok("Введён обрыв NTC");
    }

    private HmiCommandResult SimulateOverheat()
    {
        _sensorValid = true;
        _temperature = 146;
        _measured = 146;
        EnterFault("Перегрев 146 °C (демонстрация)");
        return Ok("Введён перегрев");
    }

    // ─────────────────────────── Снимок состояния ───────────────────────────

    private object SnapshotLocked()
    {
        var preset = ActivePreset;
        var (stage, stageText, stageTone, stageStatus) = StageInfo();
        var safetyMax = GetNumber("safety.maxTemperatureC", _model.SafetyMaxC);
        var doorSafeLimit = 60.0;
        var coolStep = ActivePreset?.Steps.FirstOrDefault(s => s.Type == "cool" && s.Enabled && s.DoorSafeC > 0);
        if (coolStep is not null)
        {
            doorSafeLimit = coolStep.DoorSafeC;
        }

        var doorSafe = _sensorValid && _temperature <= doorSafeLimit
                       && (_state is HmiRunState.Idle or HmiRunState.Done);
        var canStart = (_state is HmiRunState.Idle or HmiRunState.Done) && _sensorValid;
        var canStop = _state is HmiRunState.Purge or HmiRunState.Heat or HmiRunState.Sterilize or HmiRunState.Cool;
        var canReset = _state != HmiRunState.Idle;

        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["temperature"] = _sensorValid ? Round(_measured, 1) : null,
            ["temperatureTone"] = _sensorValid ? (_measured > safetyMax ? "bad" : "ok") : "muted",
            ["temperatureStatus"] = _sensorValid
                ? (_measured > safetyMax ? "перегрев" : "норма")
                : "датчик",
            ["target"] = Round(_target, 1),
            ["remaining"] = (int)Math.Ceiling(Math.Max(0, _remaining)),
            ["progress"] = Math.Round(Math.Clamp(_progress, 0, 100)),
            ["stage"] = stage,
            ["stageText"] = stageText,
            ["stageTone"] = stageTone,
            ["stageStatus"] = stageStatus,
            ["heating"] = _heatDemand,
            ["heatingTone"] = _heatDemand ? "warn" : "muted",
            ["heatingStatus"] = _heatDemand ? "включён" : "выключен",
            ["relay"] = _relayOn,
            ["relayTone"] = _relayOn ? "warn" : "muted",
            ["relayStatus"] = _relayOn ? "вкл" : "выкл",
            ["sensorValid"] = _sensorValid,
            ["sensorText"] = _sensorValid ? "NTC исправен" : "NTC: обрыв",
            ["sensorTone"] = _sensorValid ? "ok" : "bad",
            ["sensorStatus"] = _sensorValid ? "исправен" : "обрыв",
            ["wifi"] = _wifiConnected,
            ["wifiText"] = WifiText(),
            ["wifiTone"] = _wifiConnected ? "ok" : _apActive ? "warn" : "bad",
            ["wifiStatus"] = _wifiConnected ? "STA" : _apActive ? "AP" : "нет связи",
            ["safetyText"] = _state == HmiRunState.Fault ? "авария" : "норма",
            ["safetyTone"] = _state == HmiRunState.Fault ? "bad" : "ok",
            ["safetyStatus"] = _state == HmiRunState.Fault ? "авария" : "норма",
            ["buzzer"] = _buzzerOn,
            ["buzzerText"] = _buzzerOn ? "сигнал" : "тишина",
            ["buzzerTone"] = _buzzerOn ? "warn" : "muted",
            ["buzzerStatus"] = _buzzerOn ? "сигнал" : "тишина",
            ["fault"] = _state == HmiRunState.Fault,
            ["faultText"] = _fault,
            ["runState"] = stage,
            ["activePreset"] = preset?.Id ?? string.Empty,
            ["programName"] = preset?.Name ?? "Нет программ",
            ["programLabel"] = preset is null ? "Нет программ" : $"P{preset.Number} · {preset.Name}",
            ["programShort"] = preset is null ? "—" : $"P{preset.Number}",
            ["programTemp"] = preset?.TemperatureC ?? 0,
            ["programDuration"] = preset?.DurationSeconds ?? 0,
            ["hint"] = BuildHint(),
            ["doorSafe"] = doorSafe,
            ["doorSafeLimit"] = doorSafeLimit,
            ["doorSafeText"] = doorSafe ? "можно открывать" : "не открывать",
            ["doorSafeTone"] = doorSafe ? "ok" : "warn",
            ["doorSafeStatus"] = doorSafe ? "безопасно" : "горячо",
            ["canStart"] = canStart,
            ["canStop"] = canStop,
            ["canReset"] = canReset,
            ["uptime"] = (int)_uptime,
            ["rssi"] = Math.Round(_rssi),
            ["staConnected"] = _wifiConnected,
            ["apActive"] = _apActive,
            ["ip"] = _wifiConnected ? DemoStaIp : _apActive ? "192.168.4.1" : "—",
            ["time"] = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            ["date"] = DateTime.Now.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
        };

        var presets = _presets.Select(p => new
        {
            id = p.Id,
            no = p.Number,
            name = p.Name,
            steps = (p.Steps ?? Array.Empty<HmiProgramStep>()).Select(step => new
            {
                type = step.Type,
                enabled = step.Enabled,
                targetC = step.TargetC,
                seconds = step.Seconds,
                doorSafeC = step.DoorSafeC
            }).ToArray(),
            stepsFormat = "siaplc/program-steps/1",
            purgeText = p.Purge
                ? p.PurgeTemperatureC.ToString("0", CultureInfo.InvariantCulture) + " °C / " +
                  p.PurgeSeconds.ToString(CultureInfo.InvariantCulture) + " с"
                : "выкл",
            temperatureText = p.TemperatureC.ToString("0", CultureInfo.InvariantCulture) + " °C",
            durationText = FormatDuration(p.DurationSeconds),
            active = preset?.Id == p.Id,
            durationTextLong = FormatDurationLong(p.DurationSeconds)
        }).ToArray();

        var queue = _queue.Select((id, index) =>
        {
            var item = _presets.FirstOrDefault(candidate => candidate.Id == id);
            return new
            {
                position = index + 1,
                id,
                no = item?.Number ?? 0,
                name = item?.Name ?? id,
                temperatureText = item is null
                    ? "—"
                    : item.TemperatureC.ToString("0", CultureInfo.InvariantCulture) + " °C",
                durationText = item is null ? "—" : FormatDuration(item.DurationSeconds),
                active = preset?.Id == id
            };
        }).ToArray();

        var log = _log.AsEnumerable()
            .Reverse()
            .Take(40)
            .Select(e => new
            {
                time = e.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                level = e.Level,
                text = e.Text
            })
            .ToArray();

        return new
        {
            format = "siaplc-aistudio/hmi-state/1",
            ok = true,
            online = true,
            source = "HMI-сервер · демо",
            demo = true,
            timeScale = TimeScale,
            generatedAt = DateTimeOffset.Now.ToString("O"),
            device = _model.Device,
            values,
            settings = new Dictionary<string, object?>(_settings, StringComparer.Ordinal),
            presets,
            queue,
            log,
            bench = new
            {
                enabled = _benchEnabled,
                sensors = new[]
                {
                    new
                    {
                        id = "ntc1",
                        label = "NTC",
                        unit = "°C",
                        value = _benchEnabled && !_benchFault ? Round(_benchTemperature, 1) : (double?)null,
                        fault = _benchFault
                    }
                }
            }
        };
    }

    private string BuildHint()
    {
        var preset = ActivePreset;
        switch (_state)
        {
            case HmiRunState.Idle:
                if (!_sensorValid)
                {
                    return "Датчик NTC неисправен — пуск заблокирован";
                }

                return preset is null
                    ? "Нет программ для запуска"
                    : $"Готов к пуску · {preset.Name} · {preset.TemperatureC:0} °C · {FormatDuration(preset.DurationSeconds)}";

            case HmiRunState.Cool:
                return $"Охлаждение: {_measured:0.0} → {_target:0} °C";
            case HmiRunState.Purge:
                return $"Продувка: {_measured:0.0} → {_target:0} °C · выдержка {_purgeHold:0} с";

            case HmiRunState.Heat:
                return $"Выход на {_target:0} °C · сейчас {_measured:0.0} °C";

            case HmiRunState.Sterilize:
                return $"Стерилизация · осталось {FormatClock((int)Math.Ceiling(_remaining))} · демо ×{TimeScale:0}";

            case HmiRunState.Done:
                return "Программа завершена. Нагреватель выключен. Нажмите «Сброс».";

            case HmiRunState.Fault:
                return $"{_fault}. Нагрев выключен. Нажмите «Сброс».";

            default:
                return string.Empty;
        }
    }

    private (string Id, string Text, string Tone, string Status) StageInfo() =>
        _state switch
        {
            HmiRunState.Idle => ("idle", "Ожидание", "muted", "ожидание"),
            HmiRunState.Purge => ("purge", "Продувка", "warn", "выполняется"),
            HmiRunState.Heat => ("heat", "Нагрев", "warn", "выполняется"),
            HmiRunState.Sterilize => ("sterilize", "Стерилизация", "ok", "выполняется"),
            HmiRunState.Cool => ("cool", "Охлаждение", "warn", "выполняется"),
            HmiRunState.Done => ("done", "Готово", "ok", "завершено"),
            HmiRunState.Fault => ("fault", "Авария", "bad", "авария"),
            _ => ("idle", "Ожидание", "muted", "ожидание")
        };

    private string WifiText()
    {
        if (_wifiConnected)
        {
            return "STA · " + DemoStaIp;
        }

        return _apActive ? "AP · 192.168.4.1" : "нет связи";
    }

    // ─────────────────────────── Утилиты ───────────────────────────

    private void EnterFault(string text)
    {
        if (_state == HmiRunState.Fault)
        {
            _fault = text;
            return;
        }

        _state = HmiRunState.Fault;
        _fault = text;
        _heatDemand = false;
        _relayOn = false;
        _buzzerOn = true;
        Log("bad", "АВАРИЯ: " + text);
    }

    private double GetNumber(string id, double fallback) =>
        _settings.TryGetValue(id, out var value) && value is not null
            ? Convert.ToDouble(value, CultureInfo.InvariantCulture)
            : fallback;

    private string GetText(string id) => _settings.TryGetValue(id, out var value) ? value as string ?? string.Empty : string.Empty;

    private static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is null)
        {
            return false;
        }

        if (node is JsonValue jsonValue)
        {
            if (jsonValue.TryGetValue<double>(out value))
            {
                return true;
            }

            if (jsonValue.TryGetValue<string>(out var text))
            {
                return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
        }

        return false;
    }

    private HmiCommandResult Ok(string message) =>
        new(200, new { ok = true, message, state = SnapshotLocked() });

    private HmiCommandResult Error(int status, string message) =>
        new(status, new { ok = false, error = message, state = SnapshotLocked() });

    private void Log(string level, string text)
    {
        _log.Add(new HmiLogEntry(DateTime.Now, level, text));
        if (_log.Count > 80)
        {
            _log.RemoveAt(0);
        }
    }

    private static double Round(double value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);

    private static string FormatDuration(int seconds)
    {
        if (seconds < 60)
        {
            return $"{Math.Max(0, seconds)} с";
        }

        return seconds % 60 == 0 ? $"{seconds / 60} мин" : $"{seconds / 60}:{seconds % 60:00}";
    }

    private static string FormatDurationLong(int seconds)
    {
        if (seconds < 60)
        {
            return $"{Math.Max(0, seconds)} с";
        }

        return seconds % 60 == 0 ? $"{seconds / 60} мин" : $"{seconds / 60} мин {seconds % 60} с";
    }

    private static string FormatClock(int seconds)
    {
        var minutes = seconds / 60;
        var rest = seconds % 60;
        return $"{minutes}:{rest:00}";
    }
}
