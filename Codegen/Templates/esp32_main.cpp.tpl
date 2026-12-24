/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Сгенерировано SiaPLC-AiStudio @@GENERATED_AT@@.
// Проект: @@PROJECT_TITLE@@ · кейс @@CASE_ID@@ · плата @@BOARD_NAME@@
//
// ЭТО ЧЕРНОВИК. Сгенерированный код не заменяет проверку силовой части,
// аппаратных защит и приёмку специалистом. buildGate проекта остаётся закрытым.
//
// Драйверы: NTC, реле, LCD 16x2 I2C, кнопки, зуммер, NVS, WiFi STA/AP,
// автомат продувки/нагрева/стерилизации и HTTP API для HMI-панели.

#include <Arduino.h>
#include <WiFi.h>
#include <WebServer.h>
#include <Preferences.h>
#include <LittleFS.h>
#include <Wire.h>
#include <LiquidCrystal_I2C.h>
#include <ArduinoJson.h>
#include <Adafruit_NeoPixel.h>
#include <esp_task_wdt.h>
#include <esp_system.h>
#include <time.h>
#include <math.h>

#include "hmi_assets.h"

namespace {

constexpr char PROJECT_NAME[] = "@@PROJECT_TITLE@@";
constexpr char BOARD_NAME[] = "@@BOARD_NAME@@";
constexpr char CASE_ID[] = "@@CASE_ID@@";

// Жёсткие пределы из project.ir.json (safetyLimits): их нельзя обойти правкой JSON в LittleFS.
constexpr float SAFETY_MAX_TEMPERATURE_C = @@SAFETY_MAX_C@@;
constexpr float SAFETY_MIN_TEMPERATURE_C = @@SAFETY_MIN_C@@;
constexpr int SAFETY_MAX_DURATION_MIN = @@SAFETY_MAX_DURATION@@;

// ─────────────────────────── Карта GPIO ───────────────────────────

constexpr int PIN_NTC = @@PIN_NTC@@;
constexpr int PIN_RELAY = @@PIN_RELAY@@;
constexpr int PIN_BUZZER = @@PIN_BUZZER@@;
constexpr int PIN_BTN_START = @@PIN_BTN_START@@;
constexpr int PIN_BTN_RESET = @@PIN_BTN_RESET@@;
constexpr int PIN_I2C_SDA = @@PIN_I2C_SDA@@;
constexpr int PIN_I2C_SCL = @@PIN_I2C_SCL@@;
constexpr int PIN_STATUS_LED = @@PIN_STATUS_LED@@;
constexpr bool STATUS_LED_WS2812 = @@STATUS_LED_WS2812@@;
constexpr bool WEB_AUTH_ENABLED = @@WEB_AUTH_ENABLED@@;

// Секреты в /api/state: при выключенной веб-авторизации пароли маскируются,
// чтобы их не прочитал любой в сети; маску при сохранении настроек не применяем.
constexpr char MASKED_SECRET[] = "***";

constexpr bool RELAY_ACTIVE_LOW = @@RELAY_ACTIVE_LOW@@;
constexpr bool BUZZER_ACTIVE_HIGH = @@BUZZER_ACTIVE_HIGH@@;
constexpr uint16_t BUTTON_DEBOUNCE_MS = @@BUTTON_DEBOUNCE_MS@@;

// ─────────────────────────── Паспорта оборудования ───────────────────────────

constexpr float NTC_R25 = @@NTC_R25@@f;
constexpr float NTC_BETA = @@NTC_BETA@@f;
constexpr float NTC_DIVIDER = @@NTC_DIVIDER@@f;

constexpr uint8_t LCD_ADDRESS = @@LCD_ADDRESS@@;
constexpr uint8_t LCD_COLUMNS = @@LCD_COLUMNS@@;
constexpr uint8_t LCD_ROWS = @@LCD_ROWS@@;

// ─────────────────────────── Уставки по умолчанию ───────────────────────────

constexpr float DEFAULT_FILTER_ALPHA = @@DEFAULT_FILTER_ALPHA@@f;
constexpr float DEFAULT_HYST_LOWER = @@DEFAULT_HYST_LOWER@@f;
constexpr float DEFAULT_HYST_UPPER = @@DEFAULT_HYST_UPPER@@f;
constexpr uint16_t DEFAULT_PULSE_ON_MS = @@DEFAULT_PULSE_ON@@;
constexpr uint16_t DEFAULT_PULSE_OFF_MS = @@DEFAULT_PULSE_OFF@@;
constexpr float DEFAULT_CALIB_OFFSET = @@DEFAULT_CALIB@@f;
constexpr float DEFAULT_PURGE_TARGET = @@DEFAULT_PURGE_TARGET@@f;
constexpr uint16_t DEFAULT_PURGE_HOLD_SEC = @@DEFAULT_PURGE_HOLD@@;
constexpr uint32_t DEFAULT_PURGE_TIMEOUT_SEC = @@DEFAULT_PURGE_TIMEOUT@@;
constexpr float DEFAULT_SAFETY_MAX = @@DEFAULT_SAFETY_MAX@@f;
constexpr int DEFAULT_WIFI_FALLBACK_MS = @@DEFAULT_WIFI_FALLBACK@@;

// Стендовая эмуляция датчиков: только чтение входа, без обхода защит.
constexpr float BENCH_HEATING_RATE_C_PER_SEC = 0.9f;
constexpr float BENCH_COOLING_TAU_SEC = 600.0f;
constexpr float BENCH_AMBIENT_C = 25.0f;

// WiFi STA для первой прошивки. Берётся из стандарта сети студии
// Standards\Network.json при генерации (bake), не из репозитория.
constexpr char DEFAULT_STA_SSID[] = "@@DEFAULT_STA_SSID@@";
constexpr char DEFAULT_STA_PASSWORD[] = "@@DEFAULT_STA_PASSWORD@@";

constexpr char DEFAULT_AP_PASSWORD[] = "@@DEFAULT_AP_PASS@@";
constexpr char DEFAULT_WEB_USER[] = "@@DEFAULT_WEB_USER@@";
constexpr char DEFAULT_WEB_PASSWORD[] = "@@DEFAULT_WEB_PASS@@";

constexpr uint8_t DEFAULT_PRESET_INDEX = @@DEFAULT_PRESET_INDEX@@;
constexpr size_t LOG_CAPACITY = 20;

// ─────────────────────────── Программы из IR ───────────────────────────

enum class ProgramStepType : uint8_t { Purge, Heat, Hold, Cool };

struct ProgramStep {
  ProgramStepType type;
  bool enabled;
  float targetC;
  uint16_t seconds;
  float doorSafeC;
};

struct Preset {
  char id[12];
  char name[72];
  float temperatureC;
  uint32_t durationSeconds;
  bool purge;
  float purgeTemperatureC;
  uint16_t purgeSeconds;
  uint8_t stepCount;
  ProgramStep steps[6];
};

static const Preset BUILTIN_PRESETS[@@PRESET_SLOTS@@] = {
@@PRESETS_TABLE@@
};

static constexpr size_t BUILTIN_PRESET_COUNT = @@BUILTIN_PRESET_COUNT@@;
static constexpr size_t PRESET_CAPACITY = 12;

// Программы можно менять из панели; правленый список живёт в NVS.
static Preset PRESETS[PRESET_CAPACITY];
static size_t PRESET_COUNT = 0;

// ─────────────────────────── Датчики из IR ───────────────────────────
// Таблица генерируется из hardware[] project.ir.json. Чтобы добавить датчик:
// passport sensor.* → HmiProjectModel.SensorSpecs, новый SensorKind и ветка
// readSensorRaw. HMI и стенд подхватят его из этой же таблицы.

enum class SensorKind : uint8_t { Ntc };

struct SensorDef {
  const char* id;
  const char* label;
  SensorKind kind;
  uint8_t pin;
  float minValue;
  float maxValue;
  float startValue;
  const char* unit;
};

static const SensorDef SENSORS[] = {
@@SENSORS_TABLE@@
};

static constexpr size_t SENSOR_COUNT = sizeof(SENSORS) / sizeof(SENSORS[0]);
static_assert(SENSOR_COUNT > 0, "В проекте нет датчиков для генерации");

// ─────────────────────────── Кнопка с антидребезгом ───────────────────────────

struct DebouncedButton {
  uint8_t pin = 255;
  bool stablePressed = false;
  bool rawPressed = false;
  uint32_t changedMs = 0;
  bool pressEvent = false;

  void begin(uint8_t p) {
    pin = p;
    pinMode(pin, INPUT_PULLUP);
    stablePressed = (digitalRead(pin) == LOW);
    rawPressed = stablePressed;
    changedMs = millis();
    pressEvent = false;
  }

  void update(uint32_t now) {
    if (pin == 255) {
      return;
    }
    bool raw = (digitalRead(pin) == LOW);
    if (raw != rawPressed) {
      rawPressed = raw;
      changedMs = now;
    }
    if (stablePressed != raw && now - changedMs >= BUTTON_DEBOUNCE_MS) {
      stablePressed = raw;
      if (stablePressed) {
        pressEvent = true;
      }
    }
  }

  bool consumePress() {
    if (!pressEvent) {
      return false;
    }
    pressEvent = false;
    return true;
  }
};

// ─────────────────────────── Настройки и состояние ───────────────────────────

struct Settings {
  float filterAlpha = DEFAULT_FILTER_ALPHA;
  float hystLower = DEFAULT_HYST_LOWER;
  float hystUpper = DEFAULT_HYST_UPPER;
  uint16_t pulseOnMs = DEFAULT_PULSE_ON_MS;
  uint16_t pulseOffMs = DEFAULT_PULSE_OFF_MS;
  float calibOffset = DEFAULT_CALIB_OFFSET;
  float purgeTargetC = DEFAULT_PURGE_TARGET;
  uint16_t purgeHoldSec = DEFAULT_PURGE_HOLD_SEC;
  float safetyMaxC = DEFAULT_SAFETY_MAX;
  int wifiFallbackMs = DEFAULT_WIFI_FALLBACK_MS;
  char staSsid[33] = "";
  char staPassword[65] = "";
  char apSsid[33] = "";
  char apPassword[65] = "";
  char webUser[33] = "";
  char webPassword[65] = "";
};

enum class RunState : uint8_t { Idle, Purge, Heat, Sterilize, Cool, Done, Fault };
enum class LedMode : uint8_t { Off, WifiConnecting, WifiConnected, AccessPoint, Fault };

struct LogEntry {
  uint32_t atMs;
  char level[6];
  char text[128];
};

struct StageInfo {
  const char* id;
  const char* text;
  const char* tone;
  const char* status;
};

struct ActionResult {
  bool ok;
  int status;
  String message;
};

static Settings settings;
static Preferences prefs;
static bool nvsReady = false;
static LiquidCrystal_I2C lcd(LCD_ADDRESS, LCD_COLUMNS, LCD_ROWS);
static Adafruit_NeoPixel statusLed(1, PIN_STATUS_LED, NEO_GRB + NEO_KHZ800);
// ── Живые шаблоны проекта из LittleFS (/templates/*.json) ────────────────────
// Тип файла определяется полем format, а не именем: у проектов бывает 1…N файлов.
// Программы и настройки из файлов применяются поверх вшитых значений; жёсткие
// пределы берутся из safetyLimits IR и правкой JSON не обходятся.
struct TemplateRuntime {
  bool ok = false;
  bool safeMode = false;
  String source = "LittleFS";
  String error;
  int files = 0;
  int programs = 0;
  int settingsCount = 0;
};

static TemplateRuntime g_templates;
static JsonDocument g_programsDoc;  // живой programs.json: программы, профили, группы, очередь
static char g_defaultPurgeId[16] = "";

// Схема настроек из device-settings.json: форма HMI строится ровно по этим полям.
struct TemplateSettingField {
  char tag[24];
  char label[48];
  char unit[12];
  char type[10];
  char options[160];
  float minValue;
  float maxValue;
  float stepValue;
  float valueNumber;
  char valueText[32];
  bool select;
};

static TemplateSettingField g_settingFields[12];
static size_t g_settingFieldCount = 0;

static void templateFail(const String& text) {
  g_templates.safeMode = true;
  if (g_templates.error.length() == 0) {
    g_templates.error = text;
  }
}

static float templateClamp(float value, float low, float high) {
  if (value < low) return low;
  if (value > high) return high;
  return value;
}

static void templateCopy(char* target, size_t size, const char* value) {
  if (!target || size == 0) return;
  strncpy(target, value ? value : "", size - 1);
  target[size - 1] = '\0';
}

static void templateApplySettings(JsonDocument& doc) {
  for (JsonObjectConst item : doc["settings"].as<JsonArrayConst>()) {
    const char* tag = item["tag"] | "";
    JsonVariantConst value = item["value"];
    g_templates.settingsCount++;

    if (g_settingFieldCount < 12) {
      TemplateSettingField& field = g_settingFields[g_settingFieldCount++];
      templateCopy(field.tag, sizeof(field.tag), tag);
      templateCopy(field.label, sizeof(field.label), item["label"] | tag);
      templateCopy(field.unit, sizeof(field.unit), item["unit"] | "");
      templateCopy(field.type, sizeof(field.type), item["type"] | "text");
      field.select = strcmp(field.type, "select") == 0;
      field.minValue = item["min"] | 0.0f;
      field.maxValue = item["max"] | 0.0f;
      field.stepValue = item["step"] | 0.0f;
      field.options[0] = '\0';
      field.valueNumber = 0.0f;
      field.valueText[0] = '\0';
      if (field.select) {
        String packed;
        for (JsonVariantConst option : item["options"].as<JsonArrayConst>()) {
          if (packed.length() > 0) {
            packed += "|";
          }
          packed += option.as<String>();
        }
        templateCopy(field.options, sizeof(field.options), packed.c_str());
        templateCopy(field.valueText, sizeof(field.valueText), value.is<const char*>() ? value.as<const char*>() : "");
      } else {
        field.valueNumber = value.as<float>();
      }
    }

    if (strcmp(tag, "filter") == 0 && (value.is<float>() || value.is<long>())) {
      settings.filterAlpha = templateClamp(value.as<float>(), 0.01f, 1.0f);
    } else if (strcmp(tag, "calib") == 0 && (value.is<float>() || value.is<long>())) {
      settings.calibOffset = templateClamp(value.as<float>(), -10.0f, 10.0f);
    } else if (strcmp(tag, "pulseOnMs") == 0 && value.is<long>()) {
      settings.pulseOnMs = static_cast<uint16_t>(constrain(value.as<long>(), 100L, 10000L));
    } else if (strcmp(tag, "pulseOffMs") == 0 && value.is<long>()) {
      settings.pulseOffMs = static_cast<uint16_t>(constrain(value.as<long>(), 100L, 10000L));
    } else if (strcmp(tag, "purge") == 0 && value.is<const char*>()) {
      templateCopy(g_defaultPurgeId, sizeof(g_defaultPurgeId), value.as<const char*>());
    } else if (strcmp(tag, "pulse") == 0 && value.is<const char*>()) {
      // Совместимость: старая склейка "800 / 400".
      long onMs = 0;
      long offMs = 0;
      if (sscanf(value.as<const char*>(), "%ld / %ld", &onMs, &offMs) == 2) {
        settings.pulseOnMs = static_cast<uint16_t>(constrain(onMs, 100L, 10000L));
        settings.pulseOffMs = static_cast<uint16_t>(constrain(offMs, 100L, 10000L));
      }
    } else if (strcmp(tag, "safety.maxTemperatureC") == 0 && (value.is<float>() || value.is<long>())) {
      settings.safetyMaxC = templateClamp(value.as<float>(), 0.0f, SAFETY_MAX_TEMPERATURE_C);
    }
  }
}

static void templateApplyPrograms(JsonDocument& doc) {
  g_templates.programs = 0;
  struct TemplateProfile {
    char id[16];
    float cutoff;
    long holdMin;
    bool valve;
  };
  TemplateProfile profiles[8];
  size_t profileCount = 0;
  for (JsonObjectConst item : doc["purgeProfiles"].as<JsonArrayConst>()) {
    if (profileCount >= 8) break;
    TemplateProfile& profile = profiles[profileCount++];
    templateCopy(profile.id, sizeof(profile.id), item["id"] | "");
    profile.cutoff = templateClamp(item["cutoff"] | 0.0f, 0.0f, SAFETY_MAX_TEMPERATURE_C);
    profile.holdMin = item["holdMin"] | 0L;
    profile.valve = item["valve"] | false;
  }

  size_t count = 0;
  for (JsonObjectConst item : doc["programs"].as<JsonArrayConst>()) {
    if (count >= PRESET_CAPACITY) break;
    Preset& preset = PRESETS[count];
    templateCopy(preset.id, sizeof(preset.id), item["id"] | "");
    templateCopy(preset.name, sizeof(preset.name), item["name"] | "");

    float temperature = item["temp"] | 0.0f;
    if (temperature > SAFETY_MAX_TEMPERATURE_C) {
      templateFail(String("программа ") + preset.id + ": " + String(temperature, 1) +
                   " °C выше предела " + String(SAFETY_MAX_TEMPERATURE_C, 1));
      temperature = SAFETY_MAX_TEMPERATURE_C;
    }

    long holdMin = item["holdMin"] | 0L;
    const char* purgeId = item["purge"] | "";
    TemplateProfile* profile = nullptr;
    for (size_t i = 0; i < profileCount; i++) {
      if (strcmp(profiles[i].id, purgeId) == 0) {
        profile = &profiles[i];
        break;
      }
    }
    if (!profile && g_defaultPurgeId[0] != '\0') {
      for (size_t i = 0; i < profileCount; i++) {
        if (strcmp(profiles[i].id, g_defaultPurgeId) == 0) {
          profile = &profiles[i];
          break;
        }
      }
    }

    preset.temperatureC = temperature;
    preset.durationSeconds = static_cast<uint32_t>(constrain(holdMin * 60L, 1L, 36000L));
    preset.purge = profile != nullptr && profile->valve;
    preset.purgeTemperatureC = profile ? profile->cutoff : 0.0f;
    preset.purgeSeconds = profile
                          ? static_cast<uint16_t>(constrain(profile->holdMin * 60L, 0L, 3600L))
                          : 0;
    preset.stepCount = 0;

    if (preset.purge) {
      ProgramStep& step = preset.steps[preset.stepCount++];
      step.type = ProgramStepType::Purge;
      step.enabled = true;
      step.targetC = preset.purgeTemperatureC;
      step.seconds = preset.purgeSeconds;
      step.doorSafeC = 0.0f;
    }
    ProgramStep& heat = preset.steps[preset.stepCount++];
    heat.type = ProgramStepType::Heat;
    heat.enabled = true;
    heat.targetC = temperature;
    heat.seconds = 0;
    heat.doorSafeC = 0.0f;
    ProgramStep& hold = preset.steps[preset.stepCount++];
    hold.type = ProgramStepType::Hold;
    hold.enabled = true;
    hold.targetC = 0.0f;
    hold.seconds = static_cast<uint16_t>(constrain(holdMin * 60L, 1L, 3600L));
    hold.doorSafeC = 0.0f;

    count++;
    g_templates.programs++;
  }

  if (&doc != &g_programsDoc) {
    g_programsDoc.clear();
    g_programsDoc.set(doc.as<JsonObjectConst>());
  }
  if (count > 0) {
    PRESET_COUNT = count;
  } else {
    templateFail("programs.json: нет программ");
  }
}

static void loadTemplateData() {
  g_templates = TemplateRuntime();
  g_defaultPurgeId[0] = '\0';

  File root = LittleFS.open("/templates");
  if (!root || !root.isDirectory()) {
    templateFail("LittleFS: нет папки /templates");
    Serial.println("TEMPLATES: " + g_templates.error);
    return;
  }

  // 1-й проход: настройки устройства (и подсчёт файлов).
  File entry = root.openNextFile();
  while (entry) {
    String name = String(entry.name());
    if (name.endsWith(".json")) {
      g_templates.files++;
      JsonDocument doc;
      DeserializationError error = deserializeJson(doc, entry);
      if (error) {
        templateFail(String("JSON ") + name + ": " + error.c_str());
      } else {
        String format = doc["format"] | "";
        if (format == "siaplc/device-settings/1") {
          templateApplySettings(doc);
        } else if (format != "siaplc/programs/2") {
          templateFail(String("неизвестный format: ") + format);
        }
      }
    }
    entry = root.openNextFile();
  }

  // 2-й проход: программы (их purge имеет приоритет над defaultPurge).
  File programRoot = LittleFS.open("/templates");
  bool programsApplied = false;
  if (programRoot && programRoot.isDirectory()) {
    File programEntry = programRoot.openNextFile();
    while (programEntry) {
      String name = String(programEntry.name());
      if (name.endsWith(".json")) {
        JsonDocument doc;
        DeserializationError error = deserializeJson(doc, programEntry);
        if (!error) {
          String format = doc["format"] | "";
          if (format == "siaplc/programs/2") {
            templateApplyPrograms(doc);
            programsApplied = true;
          }
        }
      }
      programEntry = programRoot.openNextFile();
    }
  }

  if (!programsApplied) {
    templateFail("LittleFS: нет programs.json с format siaplc/programs/2");
  }
  if (g_templates.files == 0) {
    templateFail("LittleFS: в /templates нет JSON");
  }

  g_templates.ok = !g_templates.safeMode;
  if (g_templates.safeMode) {
    Serial.println("TEMPLATES: безопасный режим: " + g_templates.error);
  } else {
    Serial.printf("TEMPLATES: ok, files=%d programs=%d settings=%d\n",
                  g_templates.files, g_templates.programs, g_templates.settingsCount);
  }
}

static WebServer server(80);
static bool wifiConnectBeeped = false;
static LedMode lastLedMode = LedMode::Off;
static bool lastLedOn = false;

static RunState runState = RunState::Idle;
static uint8_t activePresetIndex = DEFAULT_PRESET_INDEX;
static uint8_t currentStepIndex = 0;
static float targetC = 0.0f;
static uint32_t programDurationSec = 0;
static float remainingSec = 0.0f;
static float progressPct = 0.0f;

static float filteredTempC = NAN;
static float controlTempC = NAN;
static bool sensorValid = false;
static uint32_t sensorInvalidSince = 0;

// Стендовый режим — только в RAM, намеренно не сохраняется в NVS.
struct BenchSensorState {
  bool fault = false;
  float virtualValue = NAN;
  float setPoint = NAN;
};

static BenchSensorState benchSensors[SENSOR_COUNT];
static bool benchEnabled = false;
static uint32_t lastBenchMs = 0;

static bool heatDemand = false;
static bool relayOn = false;
static bool pulseOnPhase = true;
static uint32_t pulseElapsedMs = 0;
static uint32_t lastRelayMs = 0;

static uint32_t purgeHoldMs = 0;
static uint32_t purgeElapsedMs = 0;
static bool purgeBeepDone = false;

static uint32_t lastSensorMs = 0;
static uint32_t lastProgramMs = 0;
static uint32_t lastLcdMs = 0;
static uint32_t lastWifiAttemptMs = 0;

static bool staConnected = false;
static bool apActive = false;
static uint32_t staDownSince = 0;

static String faultText;

static bool buzzerOn = false;
static uint8_t beepRemaining = 0;
static bool beepPhaseOn = false;
static uint32_t beepNextToggleMs = 0;

static LogEntry logs[LOG_CAPACITY];
static size_t logCount = 0;
static size_t logHead = 0;

static DebouncedButton btnStart;
static DebouncedButton btnReset;

// ─────────────────────────── Утилиты ───────────────────────────

static float round1(float value) {
  return roundf(value * 10.0f) / 10.0f;
}

static void copyText(char* target, size_t size, const char* source) {
  if (size == 0) {
    return;
  }
  if (source == nullptr) {
    target[0] = '\0';
    return;
  }
  strncpy(target, source, size - 1);
  target[size - 1] = '\0';
}

static void logEvent(const char* level, const String& text) {
  LogEntry& entry = logs[logHead];
  entry.atMs = millis();
  copyText(entry.level, sizeof(entry.level), level);
  copyText(entry.text, sizeof(entry.text), text.c_str());
  logHead = (logHead + 1) % LOG_CAPACITY;
  if (logCount < LOG_CAPACITY) {
    logCount++;
  }
}

// ─────────────────────────── Программы: RAM + NVS ───────────────────────────

static void formatDuration(uint32_t seconds, char* out, size_t size) {
  if (seconds < 60) {
    snprintf(out, size, "%u с", (unsigned)seconds);
  } else if (seconds % 60 == 0) {
    snprintf(out, size, "%u мин", (unsigned)(seconds / 60));
  } else {
    snprintf(out, size, "%u мин %u с", (unsigned)(seconds / 60), (unsigned)(seconds % 60));
  }
}

/** «Тест 100/30» + 30 мин → «Тест 100/30м»; 15 с → «Тест 100/15с». */
static void ensureDurationUnit(char* name, size_t size, uint32_t durationSeconds) {
  String text(name);
  int slash = text.lastIndexOf('/');
  if (slash < 0) {
    return;
  }

  String tail = text.substring(slash + 1);
  if (tail.length() == 0) {
    return;
  }

  for (size_t i = 0; i < tail.length(); i++) {
    if (tail[i] < '0' || tail[i] > '9') {
      return; // уже есть единица или имя не в формате «.../30»
    }
  }

  const char* unit = (durationSeconds >= 60 && durationSeconds % 60 == 0) ? "м" : "с";
  if (text.length() + strlen(unit) < size) {
    text += unit;
    copyText(name, size, text.c_str());
  }
}

static bool parsePresetArray(JsonArrayConst items, Preset* target, size_t capacity,
                             size_t& count, String& error) {
  count = 0;
  for (JsonObjectConst item : items) {
    if (count >= capacity) {
      error = "Не больше " + String((unsigned)capacity) + " программ";
      return false;
    }

    const char* id = item["id"] | "";
    const char* name = item["name"] | "";
    float temperature = item["temperatureC"] | NAN;
    long duration = item["durationSeconds"] | 0;
    bool purge = item["purge"] | false;
    float purgeTemperature = item["purgeTemperatureC"] | NAN;
    long purgeSeconds = item["purgeSeconds"] | 0;

    // Новый формат: плоских полей нет, всё берём из steps.
    if (item["steps"].is<JsonArrayConst>()) {
      for (JsonObjectConst stepItem : item["steps"].as<JsonArrayConst>()) {
        const char* type = stepItem["type"] | "";
        if (strcmp(type, "heat") == 0 && isnan(temperature)) {
          temperature = stepItem["targetC"] | 0.0f;
        } else if (strcmp(type, "hold") == 0 && duration <= 0) {
          duration = stepItem["seconds"] | 0;
        } else if (strcmp(type, "purge") == 0) {
          purge = true;
          purgeTemperature = stepItem["targetC"] | 0.0f;
          purgeSeconds = stepItem["seconds"] | 0;
        }
      }
    }
    if (isnan(temperature)) {
      temperature = 0.0f;
    }
    if (duration <= 0) {
      duration = 1;
    }

    if (strlen(id) == 0 || strlen(id) >= sizeof(target[0].id)) {
      error = "ID программы: от 1 до 11 символов";
      return false;
    }
    if (strlen(name) == 0 || strlen(name) >= sizeof(target[0].name)) {
      error = "Название программы: от 1 до 63 байт";
      return false;
    }
    if (!(temperature >= 0.0f && temperature <= 140.0f)) {
      error = String("Программа «") + name + "»: температура 0…140 °C";
      return false;
    }
    if (duration < 1 || duration > 86400) {
      error = String("Программа «") + name + "»: время от 1 с до 24 ч";
      return false;
    }
    if (!purge) {
      purgeTemperature = 0.0f;
    } else if (isnan(purgeTemperature) || purgeTemperature <= 0.0f) {
      purgeTemperature = temperature > 105.0f ? 105.0f
                          : (temperature > 2.0f ? temperature - 5.0f : 1.0f);
    }
    if (purge && purgeTemperature >= temperature) {
      error = String("Программа «") + name + "»: температура продувки должна быть ниже уставки";
      return false;
    }
    if (purgeSeconds <= 0) {
      purgeSeconds = temperature <= 50.0f ? 5 : 60;
    }
    if (purgeSeconds > 3600) {
      purgeSeconds = 3600;
    }
    for (size_t i = 0; i < count; i++) {
      if (strcmp(target[i].id, id) == 0) {
        error = String("Повторяется ID программы «") + id + "»";
        return false;
      }
    }

    copyText(target[count].id, sizeof(target[count].id), id);
    copyText(target[count].name, sizeof(target[count].name), name);
    ensureDurationUnit(target[count].name, sizeof(target[count].name), static_cast<uint32_t>(duration));
    target[count].temperatureC = temperature;
    target[count].durationSeconds = static_cast<uint32_t>(duration);
    target[count].purge = purge;
    target[count].purgeTemperatureC = purgeTemperature;
    target[count].purgeSeconds = static_cast<uint16_t>(purgeSeconds);
    target[count].stepCount = 0;

    // Основной источник исполнения — steps; плоские поля оставлены для
    // совместимости старых рецептов и UI до полного перехода.
    if (item["steps"].is<JsonArrayConst>()) {
      for (JsonObjectConst stepItem : item["steps"].as<JsonArrayConst>()) {
        if (target[count].stepCount >= 6) {
          break;
        }
        const char* type = stepItem["type"] | "";
        ProgramStepType stepType = ProgramStepType::Heat;
        if (strcmp(type, "purge") == 0) {
          stepType = ProgramStepType::Purge;
        } else if (strcmp(type, "hold") == 0) {
          stepType = ProgramStepType::Hold;
        } else if (strcmp(type, "cool") == 0) {
          stepType = ProgramStepType::Cool;
        }
        ProgramStep& step = target[count].steps[target[count].stepCount];
        step.type = stepType;
        step.enabled = stepItem["enabled"] | true;
        step.targetC = stepItem["targetC"] | 0.0f;
        long stepSeconds = stepItem["seconds"] | 0;
        step.seconds = static_cast<uint16_t>(constrain(stepSeconds, 0L, 3600L));
        step.doorSafeC = stepItem["doorSafeC"] | 0.0f;
        target[count].stepCount++;
      }
    }

    if (target[count].stepCount == 0) {
      if (purge) {
        ProgramStep& purgeStep = target[count].steps[target[count].stepCount++];
        purgeStep.type = ProgramStepType::Purge;
        purgeStep.enabled = true;
        purgeStep.targetC = purgeTemperature;
        purgeStep.seconds = static_cast<uint16_t>(purgeSeconds);
        purgeStep.doorSafeC = 0.0f;
      }
      ProgramStep& heatStep = target[count].steps[target[count].stepCount++];
      heatStep.type = ProgramStepType::Heat;
      heatStep.enabled = true;
      heatStep.targetC = temperature;
      heatStep.seconds = 0;
      heatStep.doorSafeC = 0.0f;
      ProgramStep& holdStep = target[count].steps[target[count].stepCount++];
      holdStep.type = ProgramStepType::Hold;
      holdStep.enabled = true;
      holdStep.targetC = 0.0f;
      holdStep.seconds = static_cast<uint16_t>(constrain(duration, 0L, 3600L));
      holdStep.doorSafeC = 0.0f;
    }

    count++;
  }

  if (count == 0) {
    error = "Нужна хотя бы одна программа";
    return false;
  }
  return true;
}

static void loadPresets(bool nvsOk) {
  PRESET_COUNT = 0;

  if (nvsOk && prefs.isKey("presets")) {
    String saved = prefs.getString("presets", "");
    if (saved.length() > 0) {
      JsonDocument doc;
      DeserializationError error = deserializeJson(doc, saved);
      if (!error && doc.is<JsonArray>()) {
        size_t count = 0;
        String reason;
        if (parsePresetArray(doc.as<JsonArrayConst>(), PRESETS, PRESET_CAPACITY, count, reason)) {
          PRESET_COUNT = count;
          return;
        }
        logEvent("warn", String("Программы из NVS не прочитаны: ") + reason);
      } else {
        logEvent("warn", "Программы из NVS повреждены — взяты встроенные");
      }
    }
  }

  size_t count = BUILTIN_PRESET_COUNT < PRESET_CAPACITY ? BUILTIN_PRESET_COUNT : PRESET_CAPACITY;
  for (size_t i = 0; i < count; i++) {
    PRESETS[i] = BUILTIN_PRESETS[i];
    ensureDurationUnit(PRESETS[i].name, sizeof(PRESETS[i].name), PRESETS[i].durationSeconds);
  }
  PRESET_COUNT = count;
}

static void savePresets() {
  if (!nvsReady) {
    return;
  }

  JsonDocument doc;
  JsonArray items = doc.to<JsonArray>();
  for (size_t i = 0; i < PRESET_COUNT; i++) {
    JsonObject item = items.add<JsonObject>();
    item["id"] = PRESETS[i].id;
    item["name"] = PRESETS[i].name;
    JsonArray steps = item["steps"].to<JsonArray>();
    for (uint8_t s = 0; s < PRESETS[i].stepCount; s++) {
      JsonObject step = steps.add<JsonObject>();
      const ProgramStep& source = PRESETS[i].steps[s];
      step["type"] = source.type == ProgramStepType::Purge ? "purge"
                     : source.type == ProgramStepType::Hold ? "hold"
                     : source.type == ProgramStepType::Cool ? "cool" : "heat";
      step["enabled"] = source.enabled;
      step["targetC"] = source.targetC;
      step["seconds"] = source.seconds;
      step["doorSafeC"] = source.doorSafeC;
    }
  }

  String json;
  serializeJson(doc, json);
  prefs.putString("presets", json);
}

static String jsonEscape(const String& source) {
  String out;
  out.reserve(source.length() + 8);
  for (size_t i = 0; i < source.length(); i++) {
    char c = source[i];
    switch (c) {
      case '"': out += "\\\""; break;
      case '\\': out += "\\\\"; break;
      case '\n': out += "\\n"; break;
      case '\r': out += "\\r"; break;
      case '\t': out += "\\t"; break;
      default:
        if (static_cast<uint8_t>(c) >= 0x20) {
          out += c;
        }
        break;
    }
  }
  return out;
}

static StageInfo stageInfo() {
  switch (runState) {
    case RunState::Purge: return {"purge", "Продувка", "warn", "выполняется"};
    case RunState::Heat: return {"heat", "Нагрев", "warn", "выполняется"};
    case RunState::Sterilize: return {"sterilize", "Стерилизация", "ok", "выполняется"};
    case RunState::Cool: return {"cool", "Охлаждение", "warn", "выполняется"};
    case RunState::Done: return {"done", "Готово", "ok", "завершено"};
    case RunState::Fault: return {"fault", "Авария", "bad", "авария"};
    default: return {"idle", "Ожидание", "muted", "ожидание"};
  }
}

static bool isRunning() {
  return runState == RunState::Purge || runState == RunState::Heat
         || runState == RunState::Sterilize || runState == RunState::Cool;
}

// ─────────────────────────── LED статуса ───────────────────────────

static void setupStatusLed() {
  if (STATUS_LED_WS2812) {
    statusLed.begin();
    statusLed.setBrightness(40);
    statusLed.clear();
    statusLed.show();
  } else {
    pinMode(PIN_STATUS_LED, OUTPUT);
    digitalWrite(PIN_STATUS_LED, LOW);
  }
}

static void writeStatusLed(bool on, uint8_t red, uint8_t green, uint8_t blue) {
  if (STATUS_LED_WS2812) {
    statusLed.setPixelColor(0, on ? statusLed.Color(red, green, blue) : 0);
    statusLed.show();
  } else {
    digitalWrite(PIN_STATUS_LED, on ? HIGH : LOW);
  }
}

static LedMode currentLedMode() {
  if (runState == RunState::Fault) {
    return LedMode::Fault;
  }
  if (staConnected) {
    return LedMode::WifiConnected;
  }
  if (apActive) {
    return LedMode::AccessPoint;
  }
  return LedMode::WifiConnecting;
}

static void updateStatusLed(uint32_t now) {
  LedMode mode = currentLedMode();
  bool on = false;
  uint8_t red = 0;
  uint8_t green = 0;
  uint8_t blue = 0;

  switch (mode) {
    case LedMode::WifiConnecting:
      on = ((now / 200UL) % 2UL) == 0;
      blue = 255;
      green = 60;
      break;
    case LedMode::WifiConnected:
      on = ((now / 1000UL) % 2UL) == 0;
      green = 220;
      break;
    case LedMode::AccessPoint:
      on = ((now / 1200UL) % 2UL) == 0;
      red = 255;
      green = 110;
      break;
    case LedMode::Fault:
      on = ((now / 150UL) % 2UL) == 0;
      red = 255;
      break;
    default:
      break;
  }

  if (mode != lastLedMode) {
    lastLedMode = mode;
    lastLedOn = !on;
  }

  if (on != lastLedOn) {
    lastLedOn = on;
    writeStatusLed(on, red, green, blue);
  }
}

// ─────────────────────────── NVS и настройки ───────────────────────────

static void clampSettings() {
  settings.filterAlpha = constrain(settings.filterAlpha, 0.01f, 1.0f);
  settings.hystLower = constrain(settings.hystLower, -20.0f, 0.0f);
  settings.hystUpper = constrain(settings.hystUpper, 0.0f, 20.0f);
  if (settings.hystUpper <= settings.hystLower) {
    settings.hystLower = -1.0f;
    settings.hystUpper = 1.0f;
  }
  settings.pulseOnMs = constrain(settings.pulseOnMs, (uint16_t)100, (uint16_t)10000);
  settings.pulseOffMs = constrain(settings.pulseOffMs, (uint16_t)100, (uint16_t)10000);
  settings.calibOffset = constrain(settings.calibOffset, -10.0f, 10.0f);
  settings.purgeTargetC = constrain(settings.purgeTargetC, 0.0f, 125.0f);
  settings.purgeHoldSec = constrain(settings.purgeHoldSec, (uint16_t)0, (uint16_t)3600);
  settings.safetyMaxC = constrain(settings.safetyMaxC, 0.0f, 140.0f);
  settings.wifiFallbackMs = constrain(settings.wifiFallbackMs, 10000, 600000);
}

static void loadSettings() {
  settings.filterAlpha = prefs.getFloat("filterA", DEFAULT_FILTER_ALPHA);
  settings.hystLower = prefs.getFloat("hystLo", DEFAULT_HYST_LOWER);
  settings.hystUpper = prefs.getFloat("hystHi", DEFAULT_HYST_UPPER);
  settings.pulseOnMs = prefs.getUShort("pulseOn", DEFAULT_PULSE_ON_MS);
  settings.pulseOffMs = prefs.getUShort("pulseOff", DEFAULT_PULSE_OFF_MS);
  settings.calibOffset = prefs.getFloat("calib", DEFAULT_CALIB_OFFSET);
  settings.purgeTargetC = prefs.getFloat("purgeT", DEFAULT_PURGE_TARGET);
  settings.purgeHoldSec = prefs.getUShort("purgeHold", DEFAULT_PURGE_HOLD_SEC);
  settings.safetyMaxC = prefs.getFloat("safetyMax", DEFAULT_SAFETY_MAX);
  settings.wifiFallbackMs = prefs.getInt("wifiFallback", DEFAULT_WIFI_FALLBACK_MS);

  String staSsid = prefs.getString("staSsid", DEFAULT_STA_SSID);
  String staPass = prefs.getString("staPass", DEFAULT_STA_PASSWORD);
  if (staSsid.length() == 0) {
    staSsid = DEFAULT_STA_SSID;
  }
  if (staPass.length() == 0) {
    staPass = DEFAULT_STA_PASSWORD;
  }
  String apSsid = prefs.getString("apSsid", "");
  String apPass = prefs.getString("apPass", "");
  String webUser = prefs.getString("webUser", "");
  String webPass = prefs.getString("webPass", "");
  copyText(settings.staSsid, sizeof(settings.staSsid), staSsid.c_str());
  copyText(settings.staPassword, sizeof(settings.staPassword), staPass.c_str());
  copyText(settings.apSsid, sizeof(settings.apSsid), apSsid.c_str());
  copyText(settings.apPassword, sizeof(settings.apPassword), apPass.c_str());
  copyText(settings.webUser, sizeof(settings.webUser), webUser.c_str());
  copyText(settings.webPassword, sizeof(settings.webPassword), webPass.c_str());

  clampSettings();
}

static void saveSettings() {
  prefs.putFloat("filterA", settings.filterAlpha);
  prefs.putFloat("hystLo", settings.hystLower);
  prefs.putFloat("hystHi", settings.hystUpper);
  prefs.putUShort("pulseOn", settings.pulseOnMs);
  prefs.putUShort("pulseOff", settings.pulseOffMs);
  prefs.putFloat("calib", settings.calibOffset);
  prefs.putFloat("purgeT", settings.purgeTargetC);
  prefs.putUShort("purgeHold", settings.purgeHoldSec);
  prefs.putFloat("safetyMax", settings.safetyMaxC);
  prefs.putInt("wifiFallback", settings.wifiFallbackMs);
  prefs.putString("staSsid", settings.staSsid);
  prefs.putString("staPass", settings.staPassword);
  prefs.putString("apSsid", settings.apSsid);
  prefs.putString("apPass", settings.apPassword);
  prefs.putString("webUser", settings.webUser);
  prefs.putString("webPass", settings.webPassword);
  prefs.putUChar("active", activePresetIndex);
}

static void ensureIdentityDefaults() {
  if (strlen(settings.apSsid) == 0) {
    char buffer[33];
    snprintf(buffer, sizeof(buffer), "Autoclave-%04X", (uint16_t)(ESP.getEfuseMac() & 0xFFFF));
    copyText(settings.apSsid, sizeof(settings.apSsid), buffer);
  }
  if (strlen(settings.apPassword) == 0) {
    copyText(settings.apPassword, sizeof(settings.apPassword), DEFAULT_AP_PASSWORD);
  }
  if (strlen(settings.webUser) == 0) {
    copyText(settings.webUser, sizeof(settings.webUser), DEFAULT_WEB_USER);
  }
  if (strlen(settings.webPassword) == 0) {
    copyText(settings.webPassword, sizeof(settings.webPassword), DEFAULT_WEB_PASSWORD);
  }
  if (activePresetIndex >= PRESET_COUNT) {
    activePresetIndex = 0;
  }
}

static bool applyNumericSetting(Settings& s, const String& key, float value, String& error) {
@@SETTING_APPLY_BLOCK@@
  error = "Неизвестный параметр: " + key;
  return false;
}

// ─────────────────────────── Программа ───────────────────────────

static void applyPreset(uint8_t index) {
  if (PRESET_COUNT == 0) {
    return;
  }
  if (index >= PRESET_COUNT) {
    index = 0;
  }
  activePresetIndex = index;
  targetC = PRESETS[index].temperatureC;
  programDurationSec = PRESETS[index].durationSeconds;
  remainingSec = static_cast<float>(programDurationSec);
}

// ─────────────────────────── Универсальный исполнитель шагов ───────────────────────────

static void requestBeeps(uint8_t count);

static ProgramStep* currentProgramStep() {
  if (activePresetIndex >= PRESET_COUNT || currentStepIndex >= PRESETS[activePresetIndex].stepCount) {
    return nullptr;
  }
  return &PRESETS[activePresetIndex].steps[currentStepIndex];
}

// ── Очередь запуска: одиночный запуск = очередь из одного элемента ──
static uint8_t queueIndices[PRESET_CAPACITY];
static size_t queueCount = 0;
static size_t queuePos = 0;
static bool queueActive = false;
static bool queueCooldown = false;
static constexpr float QUEUE_COOLDOWN_C = 60.0f;

static void abortQueue() {
  queueActive = false;
  queueCooldown = false;
  queueCount = 0;
  queuePos = 0;
}

static void startQueuedProgram();

static bool queueHasNext() {
  return queueActive && queuePos + 1 < queueCount;
}

static void finishProgram() {
  if (queueHasNext()) {
    // Правило: следующая программа — только после штатного завершения
    // предыдущей, включая остывание до безопасного порога.
    if (sensorValid && !isnan(controlTempC) && controlTempC > QUEUE_COOLDOWN_C + 0.5f) {
      queueCooldown = true;
      runState = RunState::Cool;
      targetC = QUEUE_COOLDOWN_C;
      heatDemand = false;
      digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
      remainingSec = 0.0f;
      logEvent("info", String("Очередь: остывание до ") + String(QUEUE_COOLDOWN_C, 0) + " °C");
      return;
    }
    startQueuedProgram();
    return;
  }

  abortQueue();
  runState = RunState::Done;
  heatDemand = false;
  pulseElapsedMs = 0;
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
  remainingSec = 0.0f;
  progressPct = 100.0f;
  requestBeeps(3);
  logEvent("ok", "Программа завершена · нагрев выключен");
}

static void beginStep(uint8_t index) {
  currentStepIndex = index;
  while (activePresetIndex < PRESET_COUNT
         && currentStepIndex < PRESETS[activePresetIndex].stepCount
         && !PRESETS[activePresetIndex].steps[currentStepIndex].enabled) {
    currentStepIndex++;
  }

  ProgramStep* step = currentProgramStep();
  if (step == nullptr) {
    finishProgram();
    return;
  }

  purgeHoldMs = 0;
  purgeElapsedMs = 0;
  purgeBeepDone = false;
  switch (step->type) {
    case ProgramStepType::Purge:
      runState = RunState::Purge;
      targetC = step->targetC;
      break;
    case ProgramStepType::Heat:
      runState = RunState::Heat;
      targetC = step->targetC;
      break;
    case ProgramStepType::Hold:
      runState = RunState::Sterilize;
      programDurationSec = step->seconds;
      remainingSec = static_cast<float>(step->seconds);
      break;
    case ProgramStepType::Cool:
      runState = RunState::Cool;
      targetC = step->targetC;
      heatDemand = false;
      break;
  }
}

static void nextStep() {
  beginStep(static_cast<uint8_t>(currentStepIndex + 1));
}

static void startQueuedProgram() {
  if (!queueHasNext()) {
    abortQueue();
    runState = RunState::Done;
    return;
  }

  queuePos++;
  queueCooldown = false;
  activePresetIndex = queueIndices[queuePos];
  applyPreset(activePresetIndex);
  purgeHoldMs = 0;
  purgeElapsedMs = 0;
  purgeBeepDone = false;
  progressPct = 0.0f;
  heatDemand = false;
  pulseOnPhase = true;
  pulseElapsedMs = 0;
  currentStepIndex = 0;
  beginStep(0);

  char buffer[96];
  snprintf(buffer, sizeof(buffer), "Очередь %u/%u: %s",
           (unsigned)(queuePos + 1), (unsigned)queueCount, PRESETS[activePresetIndex].name);
  logEvent("info", buffer);
}

static void enterFault(const String& text) {
  if (runState == RunState::Fault) {
    faultText = text;
    return;
  }
  abortQueue();
  runState = RunState::Fault;
  heatDemand = false;
  pulseElapsedMs = 0;
  relayOn = false;
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
  faultText = text;
  logEvent("bad", String("АВАРИЯ: ") + text);
}

static void requestBeeps(uint8_t count) {
  beepRemaining = count;
  beepPhaseOn = false;
  beepNextToggleMs = millis();
}

static ActionResult startProgram() {
  if (runState == RunState::Fault) {
    return {false, 409, "Сначала сбросьте аварию"};
  }
  if (!sensorValid) {
    return {false, 409, "Датчик NTC неисправен — пуск запрещён"};
  }
  if (isRunning()) {
    return {false, 409, "Программа уже выполняется"};
  }
  if (PRESET_COUNT == 0) {
    return {false, 409, "В проекте нет программ"};
  }

  // Очередь из живого programs.json: одиночный запуск = очередь из 1 элемента.
  queueCount = 0;
  queuePos = 0;
  queueActive = false;
  queueCooldown = false;
  if (!g_programsDoc.isNull() && g_programsDoc["queue"].is<JsonArray>()) {
    for (JsonObjectConst item : g_programsDoc["queue"].as<JsonArrayConst>()) {
      const char* kind = item["kind"] | "";
      const char* programId = item["programId"] | "";
      if (strcmp(kind, "program") != 0) {
        continue;
      }
      for (size_t i = 0; i < PRESET_COUNT; i++) {
        if (strcmp(PRESETS[i].id, programId) == 0) {
          queueIndices[queueCount++] = static_cast<uint8_t>(i);
          break;
        }
      }
      if (queueCount >= PRESET_CAPACITY) {
        break;
      }
    }
  }
  if (queueCount == 0) {
    queueIndices[0] = activePresetIndex;
    queueCount = 1;
  }
  activePresetIndex = queueIndices[0];
  queueActive = queueCount > 1;

  applyPreset(activePresetIndex);
  remainingSec = static_cast<float>(programDurationSec);
  purgeHoldMs = 0;
  purgeElapsedMs = 0;
  purgeBeepDone = false;
  progressPct = 0.0f;
  heatDemand = false;
  pulseOnPhase = true;
  pulseElapsedMs = 0;
  currentStepIndex = 0;
  beginStep(0);

  char buffer[96];
  snprintf(buffer, sizeof(buffer), "%s: %s · %.0f °C",
           benchEnabled ? "Пуск · СТЕНД" : "Пуск",
           PRESETS[activePresetIndex].name,
           PRESETS[activePresetIndex].temperatureC);
  logEvent("info", buffer);
  return {true, 200, String(buffer)};
}

static ActionResult stopProgram() {
  if (runState == RunState::Fault) {
    return {false, 409, "Сначала сбросьте аварию"};
  }
  if (!isRunning()) {
    return {true, 200, "Уже остановлено"};
  }

  abortQueue();
  runState = RunState::Idle;
  heatDemand = false;
  pulseElapsedMs = 0;
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
  beepRemaining = 0;
  progressPct = 0.0f;
  purgeHoldMs = 0;
  purgeElapsedMs = 0;
  remainingSec = static_cast<float>(programDurationSec);
  logEvent("warn", "Остановлено оператором");
  return {true, 200, "Программа остановлена"};
}

static ActionResult resetProgram() {
  bool hadFault = (runState == RunState::Fault);
  abortQueue();  // ручной сброс не продолжает прерванную очередь

  runState = RunState::Idle;
  faultText = "";
  heatDemand = false;
  pulseElapsedMs = 0;
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
  beepRemaining = 0;
  beepPhaseOn = false;
  sensorInvalidSince = 0;
  purgeHoldMs = 0;
  purgeElapsedMs = 0;
  progressPct = 0.0f;
  remainingSec = static_cast<float>(programDurationSec);

  if (benchEnabled) {
    for (size_t i = 0; i < SENSOR_COUNT; i++) {
      if (benchSensors[i].fault || isnan(benchSensors[i].setPoint)) {
        continue;
      }
      benchSensors[i].virtualValue = benchSensors[i].setPoint;
    }

    for (size_t i = 0; i < SENSOR_COUNT; i++) {
      if (SENSORS[i].kind != SensorKind::Ntc || benchSensors[i].fault) {
        continue;
      }
      filteredTempC = benchSensors[i].virtualValue;
      controlTempC = filteredTempC + settings.calibOffset;
      sensorValid = true;
      sensorInvalidSince = 0;
      break;
    }
  }

  logEvent("ok", hadFault ? "Авария сброшена" : "Сброс выполнен");
  return {true, 200, hadFault ? "Авария сброшена" : "Сброс выполнен"};
}

static ActionResult selectPreset(const char* id) {
  if (isRunning()) {
    return {false, 409, "Нельзя менять программу во время цикла"};
  }
  if (id == nullptr || strlen(id) == 0) {
    return {false, 400, "Не указана программа"};
  }
  for (size_t i = 0; i < PRESET_COUNT; i++) {
    if (strcmp(PRESETS[i].id, id) == 0) {
      applyPreset(static_cast<uint8_t>(i));
      if (runState == RunState::Done) {
        runState = RunState::Idle;
      }
      progressPct = 0.0f;
      prefs.putUChar("active", activePresetIndex);
      char buffer[96];
      snprintf(buffer, sizeof(buffer), "Выбрана %s", PRESETS[i].name);
      logEvent("ok", buffer);
      return {true, 200, String(buffer)};
    }
  }
  return {false, 400, "Неизвестная программа"};
}

static ActionResult savePresetList(JsonArrayConst items) {
  if (isRunning()) {
    return {false, 409, "Нельзя менять программы во время цикла"};
  }

  // Не держим массив рецептов на стеке web-задачи: после появления steps
  // Preset вырос, и stack overflow перезагружал ESP32 при сохранении.
  static Preset next[PRESET_CAPACITY];
  size_t count = 0;
  String reason;
  if (!parsePresetArray(items, next, PRESET_CAPACITY, count, reason)) {
    return {false, 400, reason};
  }

  char activeId[sizeof(PRESETS[0].id)];
  copyText(activeId, sizeof(activeId), PRESETS[activePresetIndex].id);

  for (size_t i = 0; i < count; i++) {
    PRESETS[i] = next[i];
  }
  PRESET_COUNT = count;

  size_t nextIndex = 0;
  for (size_t i = 0; i < count; i++) {
    if (strcmp(PRESETS[i].id, activeId) == 0) {
      nextIndex = i;
      break;
    }
  }

  applyPreset(static_cast<uint8_t>(nextIndex));
  if (runState == RunState::Done) {
    runState = RunState::Idle;
  }
  progressPct = 0.0f;
  prefs.putUChar("active", activePresetIndex);
  savePresets();

  char buffer[64];
  snprintf(buffer, sizeof(buffer), "Программы сохранены · %u", (unsigned)PRESET_COUNT);
  logEvent("ok", buffer);
  return {true, 200, "Программы сохранены"};
}

// ─────────────────────────── NTC и защита ───────────────────────────

static int sensorIndexById(const char* id) {
  if (id == nullptr) {
    return -1;
  }
  for (size_t i = 0; i < SENSOR_COUNT; i++) {
    if (strcmp(SENSORS[i].id, id) == 0) {
      return static_cast<int>(i);
    }
  }
  return -1;
}

static int ntcSensorIndex() {
  for (size_t i = 0; i < SENSOR_COUNT; i++) {
    if (SENSORS[i].kind == SensorKind::Ntc) {
      return static_cast<int>(i);
    }
  }
  return -1;
}

// Физическое чтение NTC. Стенд вызывает его только при выключенном режиме.
static bool readNtc(uint8_t pin, float& celsius) {
  int millivolts = analogReadMilliVolts(pin);
  if (millivolts < 25 || millivolts > 3220) {
    return false;
  }
  float voltage = millivolts / 1000.0f;
  if (voltage >= 3.29f) {
    return false;
  }
  float resistance = NTC_DIVIDER * voltage / (3.3f - voltage);
  if (resistance < 200.0f || resistance > 200000.0f) {
    return false;
  }
  float steinhart = logf(resistance / NTC_R25) / NTC_BETA + 1.0f / 298.15f;
  if (steinhart <= 0.0f) {
    return false;
  }
  float value = 1.0f / steinhart - 273.15f;
  if (value < -40.0f || value > 200.0f) {
    return false;
  }
  celsius = value;
  return true;
}

static bool readSensorRaw(size_t index, float& value) {
  if (index >= SENSOR_COUNT) {
    return false;
  }
  switch (SENSORS[index].kind) {
    case SensorKind::Ntc:
      return readNtc(SENSORS[index].pin, value);
  }
  return false;
}

// Единственная точка подмены: боевая логика получает значение отсюда.
static bool readSensor(size_t index, float& value) {
  if (index >= SENSOR_COUNT) {
    return false;
  }
  if (!benchEnabled) {
    return readSensorRaw(index, value);
  }
  if (benchSensors[index].fault) {
    return false;
  }
  value = benchSensors[index].virtualValue;
  return true;
}

static void updateBenchModel(uint32_t now) {
  if (!benchEnabled) {
    lastBenchMs = now;
    return;
  }
  uint32_t dtMs = now - lastBenchMs;
  lastBenchMs = now;
  if (dtMs == 0) {
    return;
  }
  float dt = dtMs / 1000.0f;
  bool heating = heatDemand && runState != RunState::Fault;

  for (size_t i = 0; i < SENSOR_COUNT; i++) {
    if (SENSORS[i].kind != SensorKind::Ntc || benchSensors[i].fault) {
      continue;
    }
    float value = benchSensors[i].virtualValue;
    if (isnan(value)) {
      value = SENSORS[i].startValue;
    }
    if (heating) {
      value += BENCH_HEATING_RATE_C_PER_SEC * dt;
    } else {
      value -= (value - BENCH_AMBIENT_C) / BENCH_COOLING_TAU_SEC * dt;
    }
    if (value < SENSORS[i].minValue) {
      value = SENSORS[i].minValue;
    }
    if (value > SENSORS[i].maxValue) {
      value = SENSORS[i].maxValue;
    }
    benchSensors[i].virtualValue = value;
  }
}

static ActionResult setBenchEnabled(bool enabled) {
  if (enabled == benchEnabled) {
    return {true, 200, enabled ? "СТЕНД уже включён" : "СТЕНД уже выключен"};
  }
  if (isRunning()) {
    return {false, 409, "Остановите программу перед переключением СТЕНД"};
  }
  if (enabled && SENSOR_COUNT == 0) {
    return {false, 409, "В проекте нет датчиков"};
  }

  benchEnabled = enabled;
  filteredTempC = NAN;
  controlTempC = NAN;
  sensorValid = false;
  sensorInvalidSince = 0;

  if (enabled) {
    for (size_t i = 0; i < SENSOR_COUNT; i++) {
      benchSensors[i].fault = false;
      if (isnan(benchSensors[i].setPoint)) {
        benchSensors[i].setPoint = SENSORS[i].startValue;
      }
      benchSensors[i].virtualValue = benchSensors[i].setPoint;
    }
    lastBenchMs = millis();

    // Включение СТЕНД — это и сброс аварии: дальше работаем на эмулируемом датчике.
    bool hadFault = (runState == RunState::Fault);
    if (hadFault) {
      runState = RunState::Idle;
      faultText = "";
      heatDemand = false;
      pulseElapsedMs = 0;
      relayOn = false;
      digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
      logEvent("ok", "СТЕНД включён · авария сброшена");
    }

    int ntc = ntcSensorIndex();
    if (ntc >= 0 && !benchSensors[ntc].fault) {
      filteredTempC = benchSensors[ntc].virtualValue;
      controlTempC = filteredTempC + settings.calibOffset;
      sensorValid = true;
      sensorInvalidSince = 0;
    }

    lastBenchMs = millis();
    logEvent("warn", "СТЕНД включён · датчики эмулируются · NVS не сохраняется");
    return {true, 200, hadFault ? "Стендовый режим включён · авария сброшена" : "Стендовый режим включён"};
  }

  logEvent("warn", "СТЕНД выключен · реальный датчик");
  return {true, 200, "Стендовый режим выключен"};
}

static ActionResult setBenchTemperature(const char* sensorId, float value) {
  if (!benchEnabled) {
    return {false, 409, "Сначала включите СТЕНД"};
  }
  int index = sensorIndexById(sensorId);
  if (index < 0) {
    return {false, 400, "Неизвестный датчик"};
  }
  if (benchSensors[index].fault) {
    return {false, 409, "Датчик в режиме обрыва"};
  }
  if (isnan(value)) {
    return {false, 400, "Некорректная температура"};
  }
  if (value < SENSORS[index].minValue) {
    value = SENSORS[index].minValue;
  }
  if (value > SENSORS[index].maxValue) {
    value = SENSORS[index].maxValue;
  }
  benchSensors[index].virtualValue = value;
  benchSensors[index].setPoint = value;

  if (SENSORS[index].kind == SensorKind::Ntc) {
    filteredTempC = value;
    controlTempC = value + settings.calibOffset;
    sensorValid = true;
    sensorInvalidSince = 0;
  }

  char buffer[88];
  snprintf(buffer, sizeof(buffer), "СТЕНД: %s = %.1f %s", SENSORS[index].label, value,
           SENSORS[index].unit);
  logEvent("warn", buffer);
  return {true, 200, String(buffer)};
}

static ActionResult setBenchFault(const char* sensorId, bool enabled) {
  if (!benchEnabled) {
    return {false, 409, "Сначала включите СТЕНД"};
  }
  int index = sensorIndexById(sensorId);
  if (index < 0) {
    return {false, 400, "Неизвестный датчик"};
  }

  benchSensors[index].fault = enabled;
  if (enabled) {
    filteredTempC = NAN;
    sensorValid = false;
    sensorInvalidSince = millis();
    logEvent("warn", "СТЕНД: имитация обрыва датчика");
    return {true, 200, "Имитация обрыва включена"};
  }

  filteredTempC = NAN;
  sensorInvalidSince = 0;
  logEvent("warn", "СТЕНД: датчик восстановлен");
  return {true, 200, "Имитация обрыва выключена"};
}

static void updateSensor() {
  float raw = NAN;
  int index = ntcSensorIndex();
  bool ok = index >= 0 && readSensor(static_cast<size_t>(index), raw);

  if (ok) {
    if (!sensorValid || isnan(filteredTempC)) {
      filteredTempC = raw;
    } else {
      filteredTempC += settings.filterAlpha * (raw - filteredTempC);
    }
    controlTempC = filteredTempC + settings.calibOffset;
    sensorValid = true;
    sensorInvalidSince = 0;
  } else {
    if (sensorValid || sensorInvalidSince == 0) {
      sensorInvalidSince = millis();
    }
    sensorValid = false;
  }

  if (!sensorValid && sensorInvalidSince != 0
      && millis() - sensorInvalidSince > 1200
      && runState != RunState::Fault) {
    enterFault("Обрыв/замыкание NTC");
  }

  if (sensorValid && !isnan(controlTempC)
      && controlTempC > settings.safetyMaxC
      && runState != RunState::Fault) {
    char buffer[96];
    snprintf(buffer, sizeof(buffer), "Перегрев %.1f °C (предел %.0f °C)", controlTempC, settings.safetyMaxC);
    enterFault(buffer);
  }
}

static void updateProgram(uint32_t now) {
  uint32_t dtMs = now - lastProgramMs;
  lastProgramMs = now;
  if (dtMs == 0 || runState == RunState::Idle || runState == RunState::Done || runState == RunState::Fault) {
    return;
  }
  float dt = dtMs / 1000.0f;

  if (queueCooldown) {
    if (sensorValid && !isnan(controlTempC) && controlTempC <= QUEUE_COOLDOWN_C + 0.5f) {
      startQueuedProgram();
    }
    return;
  }

  ProgramStep* step = currentProgramStep();
  if (step == nullptr) {
    finishProgram();
    return;
  }

  switch (step->type) {
    case ProgramStepType::Purge: {
      if (!sensorValid || isnan(controlTempC)) {
        return;
      }
      purgeElapsedMs += dtMs;
      // Считаем выдержку в том же коридоре, что и регулятор: иначе
      // гистерезис (target−1…target+1) сам сбрасывает таймер продувки.
      // Гистерезис может кратковременно уводить температуру ниже порога.
      // Выдержку не обнуляем: считаем суммарное время в рабочем коридоре,
      // иначе таймер никогда не досчитает 60 с.
      const float purgeLower = step->targetC - 0.5f;
      if (controlTempC >= purgeLower) {
        purgeHoldMs += dtMs;
        if (!purgeBeepDone) {
          purgeBeepDone = true;
          requestBeeps(2);
          logEvent("ok", "Продувка: достигнута температура");
        }
      }

      float holdMs = static_cast<float>(step->seconds) * 1000.0f;
      if (holdMs < 1.0f) {
        holdMs = 1.0f;
      }
      progressPct = 5.0f + 5.0f * (static_cast<float>(purgeHoldMs) / holdMs);
      if (progressPct > 10.0f) {
        progressPct = 10.0f;
      }

      if (purgeHoldMs >= static_cast<uint32_t>(holdMs)) {
        nextStep();
        return;
      }

      if (purgeElapsedMs > DEFAULT_PURGE_TIMEOUT_SEC * 1000UL) {
        char buffer[96];
        snprintf(buffer, sizeof(buffer), "Продувка не достигла %.0f °C за 10 мин", step->targetC);
        enterFault(buffer);
      }
      return;
    }
    case ProgramStepType::Heat: {
      if (!sensorValid || isnan(controlTempC)) {
        return;
      }
      if (controlTempC >= step->targetC - 0.2f) {
        nextStep();
        return;
      }
      float span = step->targetC - 22.0f;
      if (span < 1.0f) {
        span = 1.0f;
      }
      float ratio = (controlTempC - 22.0f) / span;
      ratio = constrain(ratio, 0.0f, 1.0f);
      progressPct = 10.0f + 15.0f * ratio;
      return;
    }
    case ProgramStepType::Hold: {
      if (!sensorValid || isnan(controlTempC)) {
        return;
      }
      remainingSec -= dt;
      if (step->seconds > 0) {
        progressPct = 25.0f + 75.0f * (1.0f - constrain(remainingSec / static_cast<float>(step->seconds), 0.0f, 1.0f));
      }
      if (remainingSec <= 0.0f) {
        nextStep();
      }
      return;
    }
    case ProgramStepType::Cool: {
      if (!sensorValid || isnan(controlTempC)) {
        return;
      }
      if (controlTempC <= step->targetC + 0.5f) {
        nextStep();
        return;
      }
      progressPct = constrain(progressPct + 0.5f, 0.0f, 99.0f);
      return;
    }
  }
}

static void setRelay(bool on) {
  relayOn = on;
  bool level = RELAY_ACTIVE_LOW ? !on : on;
  digitalWrite(PIN_RELAY, level ? HIGH : LOW);
}

static void updateRelay(uint32_t now) {
  uint32_t dtMs = now - lastRelayMs;
  lastRelayMs = now;

  bool demand = false;
  if (sensorValid && runState != RunState::Fault) {
    if (runState == RunState::Purge || runState == RunState::Heat || runState == RunState::Sterilize) {
      float lower = targetC + settings.hystLower;
      float upper = targetC + settings.hystUpper;
      if (controlTempC <= lower) {
        heatDemand = true;
      } else if (controlTempC >= upper) {
        heatDemand = false;
      }
      demand = heatDemand;
    } else {
      heatDemand = false;
    }
  } else {
    heatDemand = false;
  }

  heatDemand = demand;

  if (!demand) {
    pulseOnPhase = true;
    pulseElapsedMs = 0;
    setRelay(false);
    return;
  }

  pulseElapsedMs += dtMs;
  if (pulseOnPhase && pulseElapsedMs >= settings.pulseOnMs) {
    pulseOnPhase = false;
    pulseElapsedMs = 0;
  } else if (!pulseOnPhase && pulseElapsedMs >= settings.pulseOffMs) {
    pulseOnPhase = true;
    pulseElapsedMs = 0;
  }
  setRelay(pulseOnPhase);
}

static void setBuzzer(bool on) {
  buzzerOn = on;
  bool level = BUZZER_ACTIVE_HIGH ? on : !on;
  digitalWrite(PIN_BUZZER, level ? HIGH : LOW);
}

static void updateBuzzer(uint32_t now) {
  bool want = false;

  if (runState == RunState::Fault) {
    want = ((now / 500UL) % 2UL) == 0;
  } else if (beepRemaining > 0) {
    if (now >= beepNextToggleMs) {
      beepPhaseOn = !beepPhaseOn;
      if (beepPhaseOn) {
        beepNextToggleMs = now + 300;
      } else {
        beepRemaining--;
        beepNextToggleMs = now + 200;
      }
    }
    want = beepPhaseOn && beepRemaining > 0;
  } else {
    beepPhaseOn = false;
  }

  setBuzzer(want);
}

// ─────────────────────────── LCD ───────────────────────────

static void lcdLine(uint8_t row, const String& text) {
  if (row >= LCD_ROWS) {
    return;
  }
  String padded = text;
  while (padded.length() < LCD_COLUMNS) {
    padded += ' ';
  }
  lcd.setCursor(0, row);
  lcd.print(padded.substring(0, LCD_COLUMNS));
}

static void updateLcd() {
  char line1[24];
  char line2[24];

  if (runState == RunState::Fault) {
    lcdLine(0, "T:--.-C  FAULT");
    lcdLine(1, "RESET TO CLEAR");
    return;
  }

  float shown = sensorValid && !isnan(controlTempC) ? controlTempC : NAN;

  if (!isRunning() && runState != RunState::Done) {
    if (isnan(shown)) {
      snprintf(line1, sizeof(line1), "T:--.-C IDLE");
    } else {
      snprintf(line1, sizeof(line1), "T:%5.1fC IDLE", shown);
    }
    uint32_t minutes = programDurationSec / 60;
    uint32_t seconds = programDurationSec % 60;
    snprintf(line2, sizeof(line2), "P%u %.0fC %02u:%02u", activePresetIndex + 1,
             PRESETS[activePresetIndex].temperatureC, (unsigned)minutes, (unsigned)seconds);
  } else {
    bool heater = relayOn || heatDemand;
    if (isnan(shown)) {
      snprintf(line1, sizeof(line1), "T:--.-C H:%s", heater ? "ON " : "OFF");
    } else {
      snprintf(line1, sizeof(line1), "T:%5.1fC H:%s", shown, heater ? "ON " : "OFF");
    }

    uint32_t shownRemaining = 0;
    if (runState == RunState::Done) {
      shownRemaining = 0;
    } else if (runState == RunState::Sterilize) {
      shownRemaining = static_cast<uint32_t>(ceilf(remainingSec));
    } else {
      shownRemaining = programDurationSec;
    }
    snprintf(line2, sizeof(line2), "P%u %02u:%02u %3u%%", activePresetIndex + 1,
             (unsigned)(shownRemaining / 60), (unsigned)(shownRemaining % 60),
             (unsigned)progressPct);
  }

  if (benchEnabled) {
    strncat(line2, " B", sizeof(line2) - strlen(line2) - 1);
  }

  lcdLine(0, line1);
  lcdLine(1, line2);
}

// ─────────────────────────── WiFi ───────────────────────────

static void startAccessPoint() {
  if (apActive) {
    return;
  }
  if (strlen(settings.apPassword) < 8) {
    logEvent("warn", "AP: пароль короче 8 символов — AP не включена");
    return;
  }
  WiFi.mode(WIFI_AP_STA);
  bool ok = WiFi.softAP(settings.apSsid, settings.apPassword);
  apActive = ok;
  if (ok) {
    logEvent("warn", String("AP включена: ") + settings.apSsid);
    Serial.printf("AP SSID: %s\nAP pass: %s\nAP IP: %s\n", settings.apSsid, settings.apPassword,
                  WiFi.softAPIP().toString().c_str());
  } else {
    logEvent("bad", "AP не запустилась");
  }
}

static void updateWifi(uint32_t now) {
  bool connected = (WiFi.status() == WL_CONNECTED);
  bool hasStaCredentials = strlen(settings.staSsid) > 0;

  if (connected && !staConnected) {
    staConnected = true;
    staDownSince = 0;
    logEvent("ok", String("WiFi STA: ") + WiFi.localIP().toString());
    Serial.printf("WiFi STA connected: %s\n", WiFi.localIP().toString().c_str());
    if (!wifiConnectBeeped) {
      wifiConnectBeeped = true;
      requestBeeps(1);
    }
  } else if (!connected && staConnected) {
    staConnected = false;
    staDownSince = now;
    logEvent("warn", "WiFi STA потерян");
  }

  if (!connected) {
    if (staDownSince == 0) {
      staDownSince = now;
    }
    if (!hasStaCredentials) {
      if (!apActive) {
        startAccessPoint();
      }
    } else {
      if (!apActive && now - staDownSince >= static_cast<uint32_t>(settings.wifiFallbackMs)) {
        startAccessPoint();
      }
      if (now - lastWifiAttemptMs > 30000UL) {
        lastWifiAttemptMs = now;
        WiFi.reconnect();
      }
    }
  }
}

// ─────────────────────────── JSON состояния ───────────────────────────

static String makeHint() {
  char buffer[176];
  switch (runState) {
    case RunState::Idle:
      if (!sensorValid) {
        return benchEnabled
            ? "СТЕНД: датчик в обрыве. Восстановите датчик и нажмите «Сброс»"
            : "Датчик NTC неисправен — пуск заблокирован. Подключите NTC или включите СТЕНД в настройках";
      }
      {
        char duration[32];
        formatDuration(PRESETS[activePresetIndex].durationSeconds, duration, sizeof(duration));
        snprintf(buffer, sizeof(buffer), "Готов к пуску · %s · %.0f °C · %s",
                 PRESETS[activePresetIndex].name, PRESETS[activePresetIndex].temperatureC, duration);
      }
      return String(buffer);

    case RunState::Purge:
      snprintf(buffer, sizeof(buffer), "Продувка: %.1f → %.0f °C · выдержка %u с",
               controlTempC, targetC,
               (unsigned)(purgeHoldMs / 1000UL));
      return String(buffer);

    case RunState::Heat:
      snprintf(buffer, sizeof(buffer), "Выход на %.0f °C · сейчас %.1f °C", targetC, controlTempC);
      return String(buffer);

    case RunState::Sterilize:
      snprintf(buffer, sizeof(buffer), "Стерилизация · осталось %02u:%02u",
               (unsigned)((uint32_t)ceilf(remainingSec) / 60),
               (unsigned)((uint32_t)ceilf(remainingSec) % 60));
      return String(buffer);

    case RunState::Done:
      return "Программа завершена. Нагреватель выключен. Нажмите «Сброс».";

    case RunState::Fault:
      return faultText + ". Нагрев выключен. Нажмите «Сброс».";
  }
  return "";
}

static void addLogJson(JsonArray target) {
  for (size_t i = 0; i < logCount; i++) {
    size_t index = (logHead + LOG_CAPACITY - 1 - i) % LOG_CAPACITY;
    JsonObject entry = target.add<JsonObject>();
    char time[8];
    snprintf(time, sizeof(time), "%02u:%02u",
             (unsigned)((logs[index].atMs / 60000UL) % 100),
             (unsigned)((logs[index].atMs / 1000UL) % 60));
    entry["time"] = time;
    entry["level"] = logs[index].level;
    entry["text"] = logs[index].text;
  }
}

static String buildStateJson() {
  JsonDocument doc;
  doc["format"] = "siaaistudio/hmi-state/1";
  doc["ok"] = true;
  doc["online"] = true;
  doc["source"] = "ESP32-S3 · прошивка";
  doc["demo"] = false;
  doc["timeScale"] = 1;
  doc["device"] = BOARD_NAME;

  StageInfo stage = stageInfo();
  JsonObject values = doc["values"].to<JsonObject>();

  if (sensorValid && !isnan(controlTempC)) {
    values["temperature"] = round1(controlTempC);
  } else {
    values["temperature"] = nullptr;
  }
  values["temperatureTone"] = sensorValid
      ? (controlTempC > settings.safetyMaxC ? "bad" : "ok")
      : "muted";
  values["temperatureStatus"] = sensorValid
      ? (controlTempC > settings.safetyMaxC ? "перегрев" : "норма")
      : "датчик";
  values["target"] = round1(targetC);
  int shownRemaining = 0;
  if (runState == RunState::Done) {
    shownRemaining = 0;
  } else if (runState == RunState::Sterilize || runState == RunState::Fault) {
    shownRemaining = static_cast<int>(ceilf(remainingSec));
  } else {
    shownRemaining = static_cast<int>(programDurationSec);
  }
  values["remaining"] = shownRemaining;
  values["progress"] = static_cast<int>(roundf(progressPct));
  values["stage"] = stage.id;
  values["stageText"] = stage.text;
  values["stageTone"] = stage.tone;
  values["stageStatus"] = stage.status;

  values["heating"] = heatDemand;
  values["heatingTone"] = heatDemand ? "warn" : "muted";
  values["heatingStatus"] = heatDemand ? "включён" : "выключен";
  values["relay"] = relayOn;
  values["relayTone"] = relayOn ? "warn" : "muted";
  values["relayStatus"] = relayOn ? "вкл" : "выкл";

  values["sensorValid"] = sensorValid;
  if (sensorValid) {
    values["sensorText"] = benchEnabled ? "NTC · СТЕНД" : "NTC исправен";
  } else {
    values["sensorText"] = benchEnabled ? "NTC · обрыв (СТЕНД)" : "NTC: обрыв";
  }
  values["sensorTone"] = sensorValid ? "ok" : "bad";
  values["sensorStatus"] = sensorValid ? "исправен" : "обрыв";
  values["bench"] = benchEnabled;
  values["benchText"] = benchEnabled ? "СТЕНД" : "боевой";

  bool wifiOk = staConnected || apActive;
  values["wifi"] = wifiOk;
  if (staConnected) {
    values["wifiText"] = String("STA · ") + WiFi.localIP().toString();
  } else if (apActive) {
    values["wifiText"] = "AP · 192.168.4.1";
  } else {
    values["wifiText"] = "нет связи";
  }
  values["wifiTone"] = staConnected ? "ok" : (apActive ? "warn" : "bad");
  values["wifiStatus"] = staConnected ? "STA" : (apActive ? "AP" : "нет связи");

  values["safetyText"] = (runState == RunState::Fault) ? "авария" : "норма";
  values["safetyTone"] = (runState == RunState::Fault) ? "bad" : "ok";
  values["safetyStatus"] = (runState == RunState::Fault) ? "авария" : "норма";

  values["buzzer"] = buzzerOn;
  values["buzzerText"] = buzzerOn ? "сигнал" : "тишина";
  values["buzzerTone"] = buzzerOn ? "warn" : "muted";
  values["buzzerStatus"] = buzzerOn ? "сигнал" : "тишина";

  values["fault"] = (runState == RunState::Fault);
  values["faultText"] = faultText;
  values["runState"] = stage.id;
  values["activePreset"] = PRESETS[activePresetIndex].id;
  values["programName"] = PRESETS[activePresetIndex].name;
  char label[64];
  snprintf(label, sizeof(label), "P%u · %s", activePresetIndex + 1, PRESETS[activePresetIndex].name);
  values["queueCount"] = queueCount;
  values["queuePosition"] = queueCount > 0 ? queuePos + 1 : 0;
  values["queueActive"] = queueActive;
  values["queueCooling"] = queueCooldown;
  values["programLabel"] = label;
  char shortName[8];
  snprintf(shortName, sizeof(shortName), "P%u", activePresetIndex + 1);
  values["programShort"] = shortName;
  values["programTemp"] = PRESETS[activePresetIndex].temperatureC;
  values["programDuration"] = PRESETS[activePresetIndex].durationSeconds;

  // T_safe двери — параметр шага охлаждения, а не константа аппарата.
  float doorSafeLimit = 60.0f;
  for (uint8_t s = 0; s < PRESETS[activePresetIndex].stepCount; s++) {
    const ProgramStep& step = PRESETS[activePresetIndex].steps[s];
    if (step.type == ProgramStepType::Cool && step.doorSafeC > 0.0f) {
      doorSafeLimit = step.doorSafeC;
      break;
    }
  }
  bool doorSafe = sensorValid && !isnan(controlTempC) && runState != RunState::Fault
                  && !isRunning() && controlTempC <= doorSafeLimit;
  values["doorSafe"] = doorSafe;
  values["doorSafeLimit"] = doorSafeLimit;
  values["doorSafeText"] = doorSafe ? "можно открывать" : "не открывать";
  values["doorSafeTone"] = doorSafe ? "ok" : "warn";
  values["doorSafeStatus"] = doorSafe ? "безопасно" : "горячо";
  values["hint"] = makeHint();
  values["canStart"] = (runState == RunState::Idle || runState == RunState::Done) && sensorValid && !g_templates.safeMode;
  values["canStop"] = isRunning();
  values["canReset"] = (runState != RunState::Idle);
  values["uptime"] = static_cast<uint32_t>(millis() / 1000UL);
  values["rssi"] = staConnected ? WiFi.RSSI() : 0;
  values["staConnected"] = staConnected;
  values["apActive"] = apActive;
  if (staConnected) {
    values["ip"] = WiFi.localIP().toString();
  } else if (apActive) {
    values["ip"] = "192.168.4.1";
  } else {
    values["ip"] = "—";
  }
  // Время по NTP: пока синхронизации не было, показываем прочерки, а не ложные нули.
  struct tm timeInfo;
  bool timeOk = getLocalTime(&timeInfo, 0);
  char timeBuf[16];
  char dateBuf[16];
  if (timeOk) {
    snprintf(timeBuf, sizeof(timeBuf), "%02d:%02d:%02d", timeInfo.tm_hour, timeInfo.tm_min, timeInfo.tm_sec);
    snprintf(dateBuf, sizeof(dateBuf), "%02d.%02d.%04d", timeInfo.tm_mday, timeInfo.tm_mon + 1, timeInfo.tm_year + 1900);
  } else {
    snprintf(timeBuf, sizeof(timeBuf), "--:--:--");
    snprintf(dateBuf, sizeof(dateBuf), "--.--.----");
  }
  values["time"] = timeBuf;
  values["date"] = dateBuf;
  values["timeOk"] = timeOk;
  values["epoch"] = timeOk ? static_cast<uint32_t>(time(nullptr)) : 0;

  JsonObject bench = doc["bench"].to<JsonObject>();
  bench["enabled"] = benchEnabled;
  bench["persisted"] = false;
  JsonArray benchList = bench["sensors"].to<JsonArray>();
  for (size_t i = 0; i < SENSOR_COUNT; i++) {
    JsonObject item = benchList.add<JsonObject>();
    item["id"] = SENSORS[i].id;
    item["label"] = SENSORS[i].label;
    item["kind"] = SENSORS[i].kind == SensorKind::Ntc ? "ntc" : "unknown";
    item["unit"] = SENSORS[i].unit;
    item["min"] = SENSORS[i].minValue;
    item["max"] = SENSORS[i].maxValue;
    item["fault"] = benchSensors[i].fault;
    if (benchSensors[i].fault || isnan(benchSensors[i].virtualValue)) {
      item["value"] = nullptr;
    } else {
      item["value"] = round1(benchSensors[i].virtualValue);
    }
  }

  JsonArray schema = doc["settingsSchema"].to<JsonArray>();
  for (size_t i = 0; i < g_settingFieldCount; i++) {
    const TemplateSettingField& field = g_settingFields[i];
    JsonObject item = schema.add<JsonObject>();
    item["tag"] = field.tag;
    item["label"] = field.label;
    item["unit"] = field.unit;
    item["type"] = field.type;
    if (field.select) {
      item["value"] = field.valueText;
      JsonArray options = item["options"].to<JsonArray>();
      String packed = field.options;
      int start = 0;
      while (start <= (int)packed.length()) {
        int at = packed.indexOf('|', start);
        String part = at < 0 ? packed.substring(start) : packed.substring(start, at);
        if (part.length() > 0) {
          options.add(part);
        }
        if (at < 0) {
          break;
        }
        start = at + 1;
      }
    } else {
      item["value"] = field.valueNumber;
      item["min"] = field.minValue;
      item["max"] = field.maxValue;
      item["step"] = field.stepValue;
    }
  }
  JsonObject s = doc["settings"].to<JsonObject>();
  s["filter.alpha"] = settings.filterAlpha;
  s["hysteresis.lowerOffsetC"] = settings.hystLower;
  s["hysteresis.upperOffsetC"] = settings.hystUpper;
  s["relay.pulseOnMs"] = settings.pulseOnMs;
  s["relay.pulseOffMs"] = settings.pulseOffMs;
  s["calibration.offsetC"] = settings.calibOffset;
  s["purge.targetC"] = settings.purgeTargetC;
  s["purge.holdSeconds"] = settings.purgeHoldSec;
  s["safety.maxTemperatureC"] = settings.safetyMaxC;
  s["wifi.fallbackMs"] = settings.wifiFallbackMs;
  s["wifi.staSsid"] = WEB_AUTH_ENABLED ? settings.staSsid : MASKED_SECRET;
  s["wifi.staPassword"] = WEB_AUTH_ENABLED ? settings.staPassword : MASKED_SECRET;
  s["wifi.apSsid"] = settings.apSsid;
  s["wifi.apPassword"] = WEB_AUTH_ENABLED ? settings.apPassword : MASKED_SECRET;
  s["web.user"] = settings.webUser;
  s["web.password"] = WEB_AUTH_ENABLED ? settings.webPassword : MASKED_SECRET;

  // Полная структура siaplc/programs/2 из LittleFS: программы, профили, группы, очередь.
  if (!g_programsDoc.isNull()) {
    JsonObject programsData = doc["programsData"].to<JsonObject>();
    programsData["programs"] = g_programsDoc["programs"];
    programsData["purgeProfiles"] = g_programsDoc["purgeProfiles"];
    programsData["groups"] = g_programsDoc["groups"];
    programsData["queue"] = g_programsDoc["queue"];
  }

  JsonArray presets = doc["presets"].to<JsonArray>();
  for (size_t i = 0; i < PRESET_COUNT; i++) {
    JsonObject item = presets.add<JsonObject>();
    item["id"] = PRESETS[i].id;
    item["no"] = i + 1;
    item["name"] = PRESETS[i].name;
    JsonArray steps = item["steps"].to<JsonArray>();
    for (uint8_t s = 0; s < PRESETS[i].stepCount; s++) {
      JsonObject step = steps.add<JsonObject>();
      const ProgramStep& source = PRESETS[i].steps[s];
      step["type"] = source.type == ProgramStepType::Purge ? "purge"
                     : source.type == ProgramStepType::Hold ? "hold"
                     : source.type == ProgramStepType::Cool ? "cool" : "heat";
      step["enabled"] = source.enabled;
      step["targetC"] = source.targetC;
      step["seconds"] = source.seconds;
      step["doorSafeC"] = source.doorSafeC;
    }
    item["stepsFormat"] = "siaplc/program-steps/1";
    char temperatureText[16];
    snprintf(temperatureText, sizeof(temperatureText), "%.0f °C", PRESETS[i].temperatureC);
    item["temperatureText"] = temperatureText;
    char durationText[32];
    formatDuration(PRESETS[i].durationSeconds, durationText, sizeof(durationText));
    item["durationText"] = durationText;
    item["durationTextLong"] = durationText;
    item["active"] = (i == activePresetIndex);
  }

  JsonObject templates = doc["templates"].to<JsonObject>();
  templates["ok"] = g_templates.ok;
  templates["safeMode"] = g_templates.safeMode;
  templates["source"] = g_templates.source;
  templates["files"] = g_templates.files;
  templates["programs"] = g_templates.programs;
  templates["settings"] = g_templates.settingsCount;
  templates["error"] = g_templates.error;

  JsonArray log = doc["log"].to<JsonArray>();
  addLogJson(log);

  String out;
  out.reserve(8192);
  serializeJson(doc, out);
  return out;
}

// ─────────────────────────── HTTP ───────────────────────────

static void noCacheHeaders() {
  server.sendHeader("Cache-Control", "no-store, no-cache, must-revalidate, max-age=0");
  server.sendHeader("Pragma", "no-cache");
  server.sendHeader("Expires", "0");
}

static void sendJson(int status, const String& body) {
  noCacheHeaders();
  server.send(status, "application/json; charset=utf-8", body);
}

static void sendCommandResult(const ActionResult& result) {
  String body;
  body.reserve(512 + 8192);
  body += "{\"ok\":";
  body += result.ok ? "true" : "false";
  body += ",\"message\":\"";
  body += jsonEscape(result.message);
  body += "\"";
  if (result.ok) {
    body += ",\"state\":";
    body += buildStateJson();
  } else {
    body += ",\"error\":\"";
    body += jsonEscape(result.message);
    body += "\"";
  }
  body += "}";
  sendJson(result.status, body);
}

static void handleState() {
  // Состояние содержит WiFi/веб-пароли из NVS. Basic Auth можно временно
  // отключить флагом webAuth: false в Standards\Network.json (вкладка «Прошивка») — только для стенда.
  if (WEB_AUTH_ENABLED && !server.authenticate(settings.webUser, settings.webPassword)) {
    server.requestAuthentication(BASIC_AUTH, "Autoclave", "Требуется вход");
    return;
  }
  sendJson(200, buildStateJson());
}

static void handleHealth() {
  JsonDocument doc;
  doc["ok"] = true;
  doc["project"] = PROJECT_NAME;
  doc["board"] = BOARD_NAME;
  doc["case"] = CASE_ID;
  doc["bench"] = benchEnabled;
  doc["uptime"] = static_cast<uint32_t>(millis() / 1000UL);
  doc["heap"] = ESP.getFreeHeap();
  doc["sta"] = staConnected;
  doc["ap"] = apActive;
  doc["ip"] = staConnected ? WiFi.localIP().toString() : (apActive ? "192.168.4.1" : "—");
  String out;
  serializeJson(doc, out);
  sendJson(200, out);
}

static bool applyTemplateSetting(Settings& target, const String& key, JsonVariantConst value, String& error) {
  (void)error;
  if (key == "filter") {
    target.filterAlpha = templateClamp(value.as<float>(), 0.01f, 1.0f);
    return true;
  }
  if (key == "calib") {
    target.calibOffset = templateClamp(value.as<float>(), -10.0f, 10.0f);
    return true;
  }
  if (key == "pulseOnMs") {
    target.pulseOnMs = static_cast<uint16_t>(constrain(value.as<long>(), 100L, 10000L));
    return true;
  }
  if (key == "pulseOffMs") {
    target.pulseOffMs = static_cast<uint16_t>(constrain(value.as<long>(), 100L, 10000L));
    return true;
  }
  if (key == "purge") {
    templateCopy(g_defaultPurgeId, sizeof(g_defaultPurgeId), value.as<const char*>());
    return true;
  }
  return false;
}

static void persistTemplateSettings(JsonObject values) {
  File file = LittleFS.open("/templates/device-settings.json", "r");
  if (!file) {
    return;
  }
  JsonDocument doc;
  DeserializationError error = deserializeJson(doc, file);
  file.close();
  if (error) {
    return;
  }
  for (JsonObject item : doc["settings"].as<JsonArray>()) {
    const char* tag = item["tag"] | "";
    if (!values[tag].isNull()) {
      item["value"] = values[tag];
    }
  }
  File out = LittleFS.open("/templates/device-settings.json", "w");
  if (!out) {
    return;
  }
  serializeJson(doc, out);
  out.close();
}

static void refreshTemplateSettingValues(JsonObject values) {
  for (size_t i = 0; i < g_settingFieldCount; i++) {
    TemplateSettingField& field = g_settingFields[i];
    if (values[field.tag].isNull()) {
      continue;
    }
    if (field.select) {
      templateCopy(field.valueText, sizeof(field.valueText), values[field.tag].as<const char*>());
    } else {
      field.valueNumber = values[field.tag].as<float>();
    }
  }
}
static void sendProgramsResult(bool ok, int code, const String& message) {
  JsonDocument result;
  result["ok"] = ok;
  result["message"] = message;
  result["programs"] = g_programsDoc.isNull() ? 0 : (g_programsDoc["programs"].is<JsonArray>() ? g_programsDoc["programs"].as<JsonArray>().size() : 0);
  result["groups"] = g_programsDoc.isNull() ? 0 : (g_programsDoc["groups"].is<JsonArray>() ? g_programsDoc["groups"].as<JsonArray>().size() : 0);
  result["queue"] = g_programsDoc.isNull() ? 0 : (g_programsDoc["queue"].is<JsonArray>() ? g_programsDoc["queue"].as<JsonArray>().size() : 0);
  result["limitC"] = SAFETY_MAX_TEMPERATURE_C;
  String out;
  serializeJson(result, out);
  noCacheHeaders();
  server.send(code, "application/json; charset=utf-8", out);
}

static bool persistProgramsFile() {
  if (g_programsDoc.isNull()) {
    return false;
  }
  File out = LittleFS.open("/templates/programs.json", "w");
  if (!out) {
    return false;
  }
  serializeJson(g_programsDoc, out);
  out.close();
  return true;
}

static bool profileExists(const char* id) {
  if (g_programsDoc["purgeProfiles"].is<JsonArray>()) {
    for (JsonObjectConst item : g_programsDoc["purgeProfiles"].as<JsonArrayConst>()) {
      if (strcmp(item["id"] | "", id) == 0) {
        return true;
      }
    }
  }
  return false;
}

static bool programExists(const char* id) {
  if (g_programsDoc["programs"].is<JsonArray>()) {
    for (JsonObjectConst item : g_programsDoc["programs"].as<JsonArrayConst>()) {
      if (strcmp(item["id"] | "", id) == 0) {
        return true;
      }
    }
  }
  return false;
}

static void handleProgramsSave() {
  if (!server.hasArg("plain")) {
    sendProgramsResult(false, 400, "Нужно тело JSON");
    return;
  }

  JsonDocument patch;
  DeserializationError error = deserializeJson(patch, server.arg("plain"));
  if (error) {
    sendProgramsResult(false, 400, String("JSON: ") + error.c_str());
    return;
  }
  if (g_programsDoc.isNull()) {
    sendProgramsResult(false, 409, "programs.json не загружен из LittleFS");
    return;
  }

  JsonDocument next;
  next.set(g_programsDoc.as<JsonObjectConst>());
  bool clamped = false;

  if (patch["programs"].is<JsonArrayConst>()) {
    next["programs"] = patch["programs"];
    for (JsonObject item : next["programs"].as<JsonArray>()) {
      String id = item["id"] | "";
      String name = item["name"] | "";
      if (id.length() == 0 || name.length() == 0) {
        sendProgramsResult(false, 400, "У программы должны быть id и название");
        return;
      }
      float temp = item["temp"] | 0.0f;
      if (temp > SAFETY_MAX_TEMPERATURE_C) {
        temp = SAFETY_MAX_TEMPERATURE_C;
        clamped = true;
      }
      if (temp < SAFETY_MIN_TEMPERATURE_C) {
        temp = SAFETY_MIN_TEMPERATURE_C;
        clamped = true;
      }
      item["temp"] = temp;
      long hold = item["holdMin"] | 0L;
      if (hold < 0) {
        hold = 0;
        clamped = true;
      }
      if (hold > SAFETY_MAX_DURATION_MIN) {
        hold = SAFETY_MAX_DURATION_MIN;
        clamped = true;
      }
      item["holdMin"] = hold;
      const char* purge = item["purge"] | "";
      if (strlen(purge) > 0 && !profileExists(purge)) {
        sendProgramsResult(false, 400, String("программа ") + id + ": нет профиля продувки " + purge);
        return;
      }
    }
  }

  if (patch["groups"].is<JsonArrayConst>()) {
    next["groups"] = patch["groups"];
    for (JsonObject group : next["groups"].as<JsonArray>()) {
      const char* groupName = group["name"] | "";
      if (strlen(groupName) == 0) {
        sendProgramsResult(false, 400, "У группы должно быть название");
        return;
      }
      for (JsonVariantConst reference : group["programIds"].as<JsonArrayConst>()) {
        const char* programId = reference | "";
        if (!programExists(programId)) {
          sendProgramsResult(false, 400, String("группа ") + groupName + ": нет программы " + programId);
          return;
        }
      }
    }
  }

  if (patch["queue"].is<JsonArrayConst>()) {
    next["queue"] = patch["queue"];
    for (JsonObjectConst step : next["queue"].as<JsonArrayConst>()) {
      const char* kind = step["kind"] | "";
      const char* programId = step["programId"] | "";
      if (strcmp(kind, "program") != 0) {
        sendProgramsResult(false, 400, "в очереди допустимы только программы (продувка входит в программу)");
        return;
      }
      if (!programExists(programId)) {
        sendProgramsResult(false, 400, String("очередь: нет программы ") + programId);
        return;
      }
    }
  }

  g_programsDoc.set(next.as<JsonObjectConst>());
  templateApplyPrograms(g_programsDoc);
  if (!persistProgramsFile()) {
    sendProgramsResult(false, 500, "Не удалось записать programs.json в LittleFS");
    return;
  }

  String message = clamped
      ? String("Сохранено; значения зажаты пределом ") + String(SAFETY_MAX_TEMPERATURE_C, 1) + " °C"
      : "Сохранено в LittleFS";
  logEvent("ok", message);
  sendProgramsResult(true, 200, message);
}
static void handleCommand() {
  if (WEB_AUTH_ENABLED && !server.authenticate(settings.webUser, settings.webPassword)) {
    server.requestAuthentication(BASIC_AUTH, "Autoclave", "Требуется вход");
    return;
  }

  String body = server.arg("plain");
  if (body.length() == 0) {
    sendCommandResult({false, 400, "Пустое тело команды"});
    return;
  }

  JsonDocument doc;
  DeserializationError error = deserializeJson(doc, body);
  if (error) {
    sendCommandResult({false, 400, "Некорректный JSON"});
    return;
  }

  String action = doc["action"] | "";
  if (action == "start") {
    sendCommandResult(startProgram());
    return;
  }
  if (action == "stop") {
    sendCommandResult(stopProgram());
    return;
  }
  if (action == "reset") {
    sendCommandResult(resetProgram());
    return;
  }
  if (action == "selectPreset" || action == "selectpreset") {
    const char* id = doc["id"] | "";
    sendCommandResult(selectPreset(id));
    return;
  }
  if (action == "presets.save") {
    JsonArrayConst items = doc["items"].as<JsonArrayConst>();
    if (items.isNull()) {
      sendCommandResult({false, 400, "Нужен массив items"});
      return;
    }
    sendCommandResult(savePresetList(items));
    return;
  }
  if (action == "settings.save") {
    JsonObject values = doc["values"].as<JsonObject>();
    if (values.isNull()) {
      sendCommandResult({false, 400, "Нужен объект values"});
      return;
    }
    Settings next = settings;
    for (JsonPair kv : values) {
      String key = kv.key().c_str();
      String applyError;
      if (applyTemplateSetting(next, key, kv.value(), applyError)) {
        continue;
      }
      if (!applyNumericSetting(next, key, kv.value().as<float>(), applyError)) {
        sendCommandResult({false, 400, applyError});
        return;
      }
    }
    if (next.hystLower >= next.hystUpper) {
      sendCommandResult({false, 400, "Гистерезис: верхний порог должен быть выше нижнего"});
      return;
    }
    settings = next;
    clampSettings();
    saveSettings();
    persistTemplateSettings(values);
    refreshTemplateSettingValues(values);
    logEvent("ok", "Настройки сохранены");
    sendCommandResult({true, 200, "Настройки сохранены"});
    return;
  }
  if (action == "wifi.save") {
    JsonObject values = doc["values"].as<JsonObject>();
    if (values.isNull()) {
      sendCommandResult({false, 400, "Нужен объект values"});
      return;
    }
    Settings next = settings;
    for (JsonPair kv : values) {
      String key = kv.key().c_str();
      if (key == "wifi.fallbackMs") {
        next.wifiFallbackMs = kv.value().as<int>();
        continue;
      }
      const char* value = kv.value().as<const char*>();
      if (value == nullptr) {
        continue;
      }
      if (strcmp(value, MASKED_SECRET) == 0) {
        continue;  // поле скрыто в состоянии — значение не меняем
      }
      if (key == "wifi.staSsid") {
        copyText(next.staSsid, sizeof(next.staSsid), value);
      } else if (key == "wifi.staPassword") {
        copyText(next.staPassword, sizeof(next.staPassword), value);
      } else if (key == "wifi.apSsid") {
        copyText(next.apSsid, sizeof(next.apSsid), value);
      } else if (key == "wifi.apPassword") {
        copyText(next.apPassword, sizeof(next.apPassword), value);
      } else if (key == "web.user") {
        copyText(next.webUser, sizeof(next.webUser), value);
      } else if (key == "web.password") {
        copyText(next.webPassword, sizeof(next.webPassword), value);
      }
    }
    if (strlen(next.apSsid) == 0) {
      sendCommandResult({false, 400, "Имя точки доступа не может быть пустым"});
      return;
    }
    if (strlen(next.apPassword) < 8) {
      sendCommandResult({false, 400, "Пароль AP: не менее 8 символов"});
      return;
    }
    if (strlen(next.webUser) == 0 || strlen(next.webPassword) < 8) {
      sendCommandResult({false, 400, "Веб-логин и пароль (от 8 символов) обязательны"});
      return;
    }
    settings = next;
    clampSettings();
    saveSettings();
    persistTemplateSettings(values);
    refreshTemplateSettingValues(values);
    logEvent("ok", "WiFi сохранён · применится после перезагрузки");
    sendCommandResult({true, 200, "WiFi сохранён (применится после перезагрузки)"});
    return;
  }
  if (action == "bench.set") {
    bool enabled = doc["enabled"] | false;
    sendCommandResult(setBenchEnabled(enabled));
    return;
  }
  if (action == "bench.temperature") {
    const char* sensorId = doc["sensor"] | "";
    if (doc["value"].isNull()) {
      sendCommandResult({false, 400, "Нужно значение температуры"});
      return;
    }
    sendCommandResult(setBenchTemperature(sensorId, doc["value"].as<float>()));
    return;
  }
  if (action == "bench.fault") {
    const char* sensorId = doc["sensor"] | "";
    bool enabled = doc["enabled"] | false;
    sendCommandResult(setBenchFault(sensorId, enabled));
    return;
  }
  if (action == "diag.sensorFault" || action == "diag.overheat" || action == "diag.clearFault") {
    sendCommandResult({false, 400, "Диагностика доступна только в Studio"});
    return;
  }

  sendCommandResult({false, 400, "Неизвестная команда"});
}

static void sendAsset(const char* contentType, const char* content) {
  noCacheHeaders();
  server.send_P(200, contentType, content);
}

static bool sendFsJson(const String& path) {
  if (!LittleFS.exists(path)) {
    noCacheHeaders();
    server.send(404, "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"no file\"}");
    return true;
  }
  File file = LittleFS.open(path, "r");
  if (!file) {
    noCacheHeaders();
    server.send(500, "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"read failed\"}");
    return true;
  }
  noCacheHeaders();
  server.streamFile(file, "application/json; charset=utf-8");
  file.close();
  return true;
}

static void handleTemplates() {
  JsonDocument doc;
  JsonArray files = doc["files"].to<JsonArray>();
  File dir = LittleFS.open("/templates");
  if (dir && dir.isDirectory()) {
    File entry = dir.openNextFile();
    while (entry) {
      String name = String(entry.name());
      if (name.endsWith(".json")) {
        String base = name.substring(name.lastIndexOf('/') + 1);
        JsonObject item = files.add<JsonObject>();
        item["name"] = base;
        item["path"] = "LittleFS:/templates/" + base;
        item["fsPath"] = "LittleFS:/templates/" + base;
        item["bytes"] = (uint32_t)entry.size();
        item["source"] = "LittleFS";
      }
      entry = dir.openNextFile();
    }
  }
  doc["ok"] = true;
  doc["source"] = "LittleFS";
  doc["folder"] = "LittleFS:/templates";
  String out;
  serializeJson(doc, out);
  noCacheHeaders();
  server.send(200, "application/json; charset=utf-8", out);
}

static void handleTemplateFile() {
  String name = server.hasArg("file") ? server.arg("file") : String();
  String path = "/templates/" + name;
  if (name.length() == 0 || name.indexOf("..") >= 0 || !LittleFS.exists(path)) {
    JsonDocument err;
    err["ok"] = false;
    err["error"] = "Файл не найден в LittleFS: LittleFS" + path;
    err["path"] = "LittleFS" + path;
    String out;
    serializeJson(err, out);
    noCacheHeaders();
    server.send(404, "application/json; charset=utf-8", out);
    return;
  }
  File file = LittleFS.open(path, "r");
  if (!file) {
    noCacheHeaders();
    server.send(500, "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"read failed\"}");
    return;
  }
  noCacheHeaders();
  server.streamFile(file, "application/json; charset=utf-8");
  file.close();
}

static void setupWeb() {
  server.on("/", HTTP_GET, []() { sendAsset("text/html; charset=utf-8", HMI_DEVICE_HTML); });
  server.on("/panel.html", HTTP_GET, []() { sendAsset("text/html; charset=utf-8", HMI_DEVICE_HTML); });
  server.on("/api/state", HTTP_GET, handleState);
  server.on("/api/health", HTTP_GET, handleHealth);
  server.on("/api/command", HTTP_POST, handleCommand);
  server.on("/api/templates", HTTP_GET, handleTemplates);
  server.on("/api/programs/save", HTTP_POST, handleProgramsSave);
  server.on("/api/template", HTTP_GET, handleTemplateFile);
  server.on("/favicon.ico", HTTP_GET, []() { server.send(204); });
  server.onNotFound([]() {
    noCacheHeaders();
    server.send(404, "application/json; charset=utf-8", "{\"ok\":false,\"error\":\"not found\"}");
  });
  server.begin();
}

// ─────────────────────────── Настройка платы ───────────────────────────

static void setupWatchdog() {
#if defined(ESP_ARDUINO_VERSION_MAJOR) && ESP_ARDUINO_VERSION_MAJOR >= 3
  esp_task_wdt_config_t config = {};
  config.timeout_ms = 10000;
  config.idle_core_mask = 0;
  config.trigger_panic = true;
  esp_task_wdt_init(&config);
#else
  esp_task_wdt_init(10, true);
#endif
  esp_task_wdt_add(NULL);
}

}  // namespace

// ─────────────────────────── Arduino entry points ───────────────────────────

void setup() {
  Serial.begin(115200);
  delay(80);

  // Реле — в безопасное состояние до всего остального.
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);
  pinMode(PIN_RELAY, OUTPUT);
  digitalWrite(PIN_RELAY, RELAY_ACTIVE_LOW ? HIGH : LOW);

  pinMode(PIN_BUZZER, OUTPUT);
  digitalWrite(PIN_BUZZER, BUZZER_ACTIVE_HIGH ? LOW : HIGH);

  setupStatusLed();

  btnStart.begin(PIN_BTN_START);
  btnReset.begin(PIN_BTN_RESET);

  analogReadResolution(12);
  analogSetAttenuation(ADC_11db);

  Wire.begin(PIN_I2C_SDA, PIN_I2C_SCL);
  lcd.init();
  lcd.backlight();
  lcdLine(0, "SiaPLC-AiStudio");
  lcdLine(1, "starting...");

  bool nvsOk = prefs.begin("autoclave", false);
  nvsReady = nvsOk;
  if (nvsOk) {
    loadSettings();
  } else {
    settings = Settings();
    logEvent("bad", "NVS недоступна — загружены безопасные значения");
  }

  loadPresets(nvsOk);
  activePresetIndex = nvsOk ? prefs.getUChar("active", DEFAULT_PRESET_INDEX) : DEFAULT_PRESET_INDEX;
  if (activePresetIndex >= PRESET_COUNT) {
    activePresetIndex = 0;
  }

  ensureIdentityDefaults();
  applyPreset(activePresetIndex);
  saveSettings();

  WiFi.mode(WIFI_AP_STA);
  WiFi.setSleep(false);
  if (strlen(settings.staSsid) > 0) {
    WiFi.begin(settings.staSsid, settings.staPassword);
    lastWifiAttemptMs = millis();
    staDownSince = millis();
  } else {
    startAccessPoint();
  }

  // Сверка времени по NTP: смещение в секундах задаётся проектом (часовой пояс без летнего времени).
  configTime(@@NTP_OFFSET_SEC@@, 0, "@@NTP_SERVER1@@", "@@NTP_SERVER2@@");
  Serial.printf("NTP: смещение %d с, серверы %s / %s\n", @@NTP_OFFSET_SEC@@, "@@NTP_SERVER1@@", "@@NTP_SERVER2@@");

  // Образ LittleFS с живыми JSON: монтируем до старта веб-сервера.
  if (!LittleFS.begin(false)) {
    Serial.println("LittleFS: образ не смонтирован (загрузите uploadfs)");
  }
  loadTemplateData();
  setupWeb();
  setupWatchdog();

  lastSensorMs = millis();
  lastProgramMs = millis();
  lastRelayMs = millis();
  lastLcdMs = 0;
  lastBenchMs = millis();

  Serial.printf("\n%s · %s · %s\n", PROJECT_NAME, BOARD_NAME, CASE_ID);
  Serial.printf("HMI: http://192.168.4.1/ (AP) или http://<ip-платы>/ (STA)\n");
  Serial.printf("Web login: %s / %s\n", settings.webUser, settings.webPassword);
  logEvent("info", String("Запуск · ") + PROJECT_NAME);
}

void loop() {
  esp_task_wdt_reset();
  server.handleClient();

  uint32_t now = millis();
  btnStart.update(now);
  btnReset.update(now);

  if (btnStart.consumePress()) {
    ActionResult result = startProgram();
    if (!result.ok) {
      logEvent("warn", result.message);
    }
  }
  if (btnReset.consumePress()) {
    resetProgram();
  }

  updateBenchModel(now);

  if (now - lastSensorMs >= 200) {
    lastSensorMs = now;
    updateSensor();
  }

  updateProgram(now);
  updateRelay(now);
  updateBuzzer(now);
  updateWifi(now);
  updateStatusLed(now);

  if (now - lastLcdMs >= 500) {
    lastLcdMs = now;
    updateLcd();
  }
}
