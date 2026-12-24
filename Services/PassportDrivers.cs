/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Драйверы кодогенератора: паспорта, для которых код умеет собирать работу.
/// Это знание кода, а не данных: каталог объявляет паспорт, а «реализован» он,
/// только если здесь есть его id. Несовпадение каталога и списка — проблема каталога.
/// </summary>
public static class PassportDrivers
{
    private static readonly HashSet<string> HardwareIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "sensor.ntc",             // ADC + B-формула + фильтр/калибровка
        "actuator.relay",         // активный низкий уровень, safe-off
        "display.lcd1602_i2c",    // LiquidCrystal_I2C
        "output.buzzer",          // активный зуммер
        "input.button",           // INPUT_PULLUP + антидребезг
        "net.wifi",               // STA + AP fallback
        "storage.nvs",            // Preferences
        "level.3v3-5v",           // монтажное согласование уровней
        "power.5v",               // внешнее питание
        "power.mains",            // силовая часть
        "safety.thermal-cutoff",  // независимая аппаратная защита
        "safety.pressure-relief", // механический клапан
        "load.heater",           // нагреватель
        "output.ws2812b-strip"     // адресная LED-лента WS2812B (ёлка)
    };

    private static readonly HashSet<string> LogicIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "logic.ntc",
        "logic.filter",
        "logic.calibration",
        "logic.hysteresis",
        "logic.pulse",
        "logic.relay",
        "logic.program",
        "logic.purge",
        "logic.buzzer",
        "logic.lcd",
        "logic.button",
        "logic.wifi",
        "logic.wifi-fallback",
        "logic.safety",
        "logic.nvs",
        "logic.and",
        "logic.or",
        "web.dashboard",
        "logic.effects"            // движок эффектов гирлянды (ёлка)
    };

    public static IReadOnlyCollection<string> Hardware => HardwareIds;

    public static IReadOnlyCollection<string> Logic => LogicIds;

    public static bool IsHardware(string? id) => !string.IsNullOrWhiteSpace(id) && HardwareIds.Contains(id);

    public static bool IsLogic(string? id) => !string.IsNullOrWhiteSpace(id) && LogicIds.Contains(id);
}
