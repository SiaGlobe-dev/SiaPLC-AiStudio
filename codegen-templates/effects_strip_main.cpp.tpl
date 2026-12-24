/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Сгенерировано SiaPLC-AiStudio @@GENERATED_AT@@.
// Проект: @@PROJECT_TITLE@@ · кейс @@CASE_ID@@ · плата @@BOARD_NAME@@
//
// @@PROJECT_TITLE@@: адресная лента WS2812B, эффекты, кнопка на корпусе,
// NVS, автовыключение 6 часов, WiFi STA + AP fallback.
// Интерфейс — панель SiaPLC-AiStudio из panel.json и виджетов Standards\Widgets,
// вшитая в прошивку как HMI_DEVICE_HTML. Своей HTML-страницы у прошивки нет.
// WiFi-значения взяты из стандарта сети студии при генерации; в проекте их нет.

#include <Arduino.h>
#include <WiFi.h>
#include <WebServer.h>
#include <Preferences.h>
#include <LittleFS.h>
#include <Adafruit_NeoPixel.h>
#include <esp_task_wdt.h>
#include <esp_system.h>
#include <math.h>

#include "hmi_assets.h"


namespace {

constexpr char PROJECT_NAME[] = "@@PROJECT_TITLE@@";
constexpr char BOARD_NAME[] = "@@BOARD_NAME@@";
constexpr char CASE_ID[] = "@@CASE_ID@@";

// ─────────────────────────── Карта GPIO ───────────────────────────

constexpr int PIN_STRIP = @@PIN_STRIP@@;      // DIN ленты WS2812B
constexpr int PIN_BUTTON = @@PIN_BUTTON@@;    // кнопка на корпусе, на GND
constexpr int PIN_STATUS_LED = @@PIN_STATUS_LED@@; // встроенный WS2812 платы

constexpr uint16_t LED_COUNT = @@LED_COUNT@@;
constexpr uint8_t DEFAULT_BRIGHTNESS = @@DEFAULT_BRIGHTNESS@@; // 0..100 %
constexpr uint8_t DEFAULT_SPEED = @@DEFAULT_SPEED@@;           // 1..10
constexpr uint8_t DEFAULT_EFFECT = @@DEFAULT_EFFECT@@;         // 0..7
constexpr uint32_t DEFAULT_AUTO_OFF_SECONDS = @@AUTO_OFF_SECONDS@@;    // 6 часов = 21600
constexpr uint16_t DEFAULT_TRANSITION_MS = @@TRANSITION_MS@@;          // плавный переход, 500 мс
constexpr uint16_t DEFAULT_HOLD_MS = @@HOLD_MS@@;                      // удержание кнопки, 2000 мс
constexpr uint16_t DEFAULT_DEBOUNCE_MS = @@DEBOUNCE_MS@@;              // антидребезг
constexpr uint32_t MAX_MILLIAMPS = @@MAX_MILLIAMPS@@UL;        // бюджет блока питания

// Сеть не вшивается в прошивку: пользователь вводит её один раз в панели,
// плата хранит SSID и пароль в NVS. Точка доступа открывается всегда.
String staSsid;
String staPass;
constexpr char AP_SSID[] = "@@AP_SSID@@";
constexpr char AP_PASS[] = "@@AP_PASS@@";
constexpr uint32_t DEFAULT_WIFI_FALLBACK_MS = @@WIFI_FALLBACK_MS@@UL;

constexpr uint16_t FRAME_INTERVAL_MS = 16; // ~60 кадров в секунду

// ─────────────────────────── Железо ───────────────────────────

Adafruit_NeoPixel strip(LED_COUNT, PIN_STRIP, NEO_GRB + NEO_KHZ800);
Adafruit_NeoPixel statusLed(1, PIN_STATUS_LED, NEO_GRB + NEO_KHZ800);
WebServer server(80);
Preferences prefs;

// ─────────────────────────── Состояние ───────────────────────────

enum Effect : uint8_t {
  EFF_BREATH = 0,
  EFF_WAVE,
  EFF_RAINBOW,
  EFF_STARS,
  EFF_FIRE,
  EFF_SNOW,
  EFF_STROBE,
  EFF_SOLID,
  EFF_COUNT
};

// Схема настроек из device-settings.json: форма HMI строится ровно по этим полям.
constexpr const char* SETTINGS_SCHEMA_JSON = R"json(@@SETTINGS_SCHEMA@@)json";

// Программы проекта из programs.json: страница «Программы» на плате строит
// карточки и таблицу по полям fields — без зашитых колонок конкретной техники.
constexpr const char* PROGRAMS_DATA_JSON = R"json(@@PROGRAMS_DATA@@)json";

constexpr const char* EFFECT_NAMES[EFF_COUNT] = {
  "Дыхание", "Бегущая волна", "Радуга", "Звёзды",
  "Огонь", "Снег", "Стробоскоп", "Сплошной цвет"
};

struct Settings {
  uint8_t effect = DEFAULT_EFFECT;
  uint8_t brightness = DEFAULT_BRIGHTNESS;
  uint8_t speed = DEFAULT_SPEED;
  bool on = true;
  bool autoOffWait = false;
  // Цвет программы: 0xFFD696 — тёплый белый по умолчанию (Q-04), пока в программе его нет.
  uint32_t color = 0xFFD696;
  // Цвет пришёл из программы явно — его берёт и «Дыхание»; иначе у дыхания свой тёплый.
  bool colorFromProgram = false;
  uint32_t autoOffSeconds = DEFAULT_AUTO_OFF_SECONDS;
  uint16_t transitionMs = DEFAULT_TRANSITION_MS;
  uint16_t holdMs = DEFAULT_HOLD_MS;
  uint16_t debounceMs = DEFAULT_DEBOUNCE_MS;
  uint32_t wifiFallbackMs = DEFAULT_WIFI_FALLBACK_MS;
};

Settings settings;
bool nvsReady = false;
bool dirty = false;
uint32_t dirtyAtMs = 0;
uint32_t runningSinceMs = 0;
uint32_t autoOffFadeStartMs = 0;
bool autoOffFading = false;

bool transitionActive = false;
uint32_t transitionStartMs = 0;
uint8_t transitionTarget = DEFAULT_EFFECT;

// Активная программа: имя режима из programs.json, выбранного на «Пульте».
// Она же подсвечивается в списке программ; яркость и скорость можно подкрутить.
String activeProgram = "";

bool btnRaw = true;
bool btnStable = true;
uint32_t btnEdgeMs = 0;
uint32_t btnPressStartMs = 0;
bool btnLongFired = false;

uint32_t wifiStartMs = 0;
uint32_t wifiLastTryMs = 0;
bool apActive = false;
bool wifiLogged = false;

enum StatusPattern { STATUS_CONNECTING, STATUS_ONLINE, STATUS_AP, STATUS_FAULT, STATUS_OFF };
StatusPattern statusPattern = STATUS_CONNECTING;
uint32_t statusFaultUntilMs = 0;
uint32_t lastStatusFrameMs = 0;

uint8_t heat[LED_COUNT];
uint8_t snow[LED_COUNT];
uint8_t stars[LED_COUNT];
uint32_t lastEffectFrameMs = 0;

// ─────────────────────────── Утилиты ───────────────────────────

static uint32_t Wheel(uint8_t pos) {
  pos = 255 - pos;
  if (pos < 85) {
    return strip.Color(255 - pos * 3, 0, pos * 3);
  }
  if (pos < 170) {
    pos -= 85;
    return strip.Color(0, pos * 3, 255 - pos * 3);
  }
  pos -= 170;
  return strip.Color(pos * 3, 255 - pos * 3, 0);
}

static uint32_t ScaleColor(uint32_t color, uint8_t level) {
  uint8_t r = (uint8_t)((color >> 16) & 0xFF);
  uint8_t g = (uint8_t)((color >> 8) & 0xFF);
  uint8_t b = (uint8_t)(color & 0xFF);
  r = (uint8_t)((uint16_t)r * level / 255);
  g = (uint8_t)((uint16_t)g * level / 255);
  b = (uint8_t)((uint16_t)b * level / 255);
  return strip.Color(r, g, b);
}

// Цвет программы в формате #RRGGBB. COLOR_INVALID — не разобрали (тогда тёплый белый).
static constexpr uint32_t COLOR_INVALID = 0xFFFFFFFF;

static uint32_t ParseHexColor(const String& text) {
  String hex = text;
  hex.trim();
  if (hex.startsWith("#")) {
    hex = hex.substring(1);
  }
  if (hex.length() != 6) {
    return COLOR_INVALID;
  }
  for (uint16_t i = 0; i < 6; i++) {
    char c = hex[i];
    bool digit = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    if (!digit) {
      return COLOR_INVALID;
    }
  }
  return (uint32_t)strtoul(hex.c_str(), nullptr, 16);
}

static String HexColor(uint32_t color) {
  char buffer[8];
  snprintf(buffer, sizeof(buffer), "#%06X", (unsigned int)(color & 0xFFFFFF));
  return String(buffer);
}

static uint32_t WorstMilliamps(uint8_t brightnessPercent) {
  return (uint32_t)LED_COUNT * 60UL * brightnessPercent / 100UL;
}

static uint8_t ClampBrightness(uint8_t brightnessPercent) {
  if (brightnessPercent > 100) {
    brightnessPercent = 100;
  }
  uint32_t budget = (uint32_t)LED_COUNT * 60UL;
  if (budget == 0) {
    return brightnessPercent;
  }
  uint32_t maxPercent = MAX_MILLIAMPS * 100UL / budget;
  if (maxPercent > 100) {
    maxPercent = 100;
  }
  return brightnessPercent > maxPercent ? (uint8_t)maxPercent : brightnessPercent;
}

static void MarkDirty() {
  dirty = true;
  dirtyAtMs = millis();
}

// ─────────────────────────── NVS ───────────────────────────

static void LoadSettings() {
  settings.effect = prefs.getUChar("effect", DEFAULT_EFFECT);
  if (settings.effect >= EFF_COUNT) {
    settings.effect = DEFAULT_EFFECT;
  }
  settings.brightness = ClampBrightness(prefs.getUChar("bright", DEFAULT_BRIGHTNESS));
  settings.speed = prefs.getUChar("speed", DEFAULT_SPEED);
  if (settings.speed < 1) {
    settings.speed = 1;
  }
  if (settings.speed > 10) {
    settings.speed = 10;
  }
  settings.on = prefs.getBool("on", true);
  settings.color = prefs.getUInt("color", 0xFFD696);
  settings.colorFromProgram = prefs.getBool("color_prog", false);
  settings.autoOffWait = prefs.getBool("autooff", false);
  if (settings.autoOffWait) {
    settings.on = false;
  }

  settings.autoOffSeconds = prefs.getUInt("autooff_s", DEFAULT_AUTO_OFF_SECONDS);
  if (settings.autoOffSeconds < 3600) settings.autoOffSeconds = 3600;
  if (settings.autoOffSeconds > 43200) settings.autoOffSeconds = 43200;
  settings.transitionMs = prefs.getUShort("transition_ms", DEFAULT_TRANSITION_MS);
  if (settings.transitionMs < 100) settings.transitionMs = 100;
  if (settings.transitionMs > 3000) settings.transitionMs = 3000;
  settings.holdMs = prefs.getUShort("hold_ms", DEFAULT_HOLD_MS);
  if (settings.holdMs < 500) settings.holdMs = 500;
  if (settings.holdMs > 10000) settings.holdMs = 10000;
  settings.debounceMs = prefs.getUShort("debounce_ms", DEFAULT_DEBOUNCE_MS);
  if (settings.debounceMs < 5) settings.debounceMs = 5;
  if (settings.debounceMs > 200) settings.debounceMs = 200;
  settings.wifiFallbackMs = prefs.getUInt("wifi_fallback_ms", DEFAULT_WIFI_FALLBACK_MS);
  if (settings.wifiFallbackMs < 30000) settings.wifiFallbackMs = 30000;
  if (settings.wifiFallbackMs > 600000) settings.wifiFallbackMs = 600000;

  staSsid = prefs.getString("wifi_ssid", "");
  staPass = prefs.getString("wifi_pass", "");
  staSsid.trim();
}

static void SaveSettings() {
  if (!nvsReady) {
    return;
  }
  prefs.putUChar("effect", settings.effect);
  prefs.putUChar("bright", settings.brightness);
  prefs.putUChar("speed", settings.speed);
  prefs.putBool("on", settings.on);
  prefs.putUInt("color", settings.color);
  prefs.putBool("color_prog", settings.colorFromProgram);
  prefs.putBool("autooff", settings.autoOffWait);
  prefs.putUInt("autooff_s", settings.autoOffSeconds);
  prefs.putUShort("transition_ms", settings.transitionMs);
  prefs.putUShort("hold_ms", settings.holdMs);
  prefs.putUShort("debounce_ms", settings.debounceMs);
  prefs.putUInt("wifi_fallback_ms", settings.wifiFallbackMs);
  dirty = false;
}

static void SaveWifiCreds(const String& ssid, const String& pass);

static String serialLine;

// Резервная настройка сети по USB: "wifi SSID|ПАРОЛЬ" (для сервисного кабеля).
static void PollSerialProvisioning() {
  while (Serial.available() > 0) {
    char c = (char)Serial.read();
    if (c == '\n') {
      serialLine.trim();
      if (serialLine.startsWith("wifi ")) {
        String payload = serialLine.substring(5);
        int separator = payload.indexOf('|');
        if (separator > 0) {
          SaveWifiCreds(payload.substring(0, separator), payload.substring(separator + 1));
          Serial.println("Wi-Fi сохранён через USB, перезапуск");
          delay(300);
          ESP.restart();
        } else {
          Serial.println("Формат команды: wifi SSID|ПАРОЛЬ");
        }
      }
      serialLine = "";
    } else if (c != '\r' && serialLine.length() < 200) {
      serialLine += c;
    }
  }
}

static void SaveWifiCreds(const String& ssid, const String& pass) {
  staSsid = ssid;
  staPass = pass;
  staSsid.trim();
  if (nvsReady) {
    prefs.putString("wifi_ssid", staSsid);
    prefs.putString("wifi_pass", staPass);
  }
}

// ─────────────────────────── Кнопка ───────────────────────────

static uint8_t NextEffect(uint8_t current) {
  return (uint8_t)((current + 1) % EFF_COUNT);
}

static void BeginTransition(uint8_t target) {
  if (target == settings.effect) {
    return;
  }
  if (target >= EFF_COUNT) {
    target = 0;
  }
  transitionTarget = target;
  transitionActive = true;
  transitionStartMs = millis();
}

static void SetEffect(uint8_t target) {
  if (target >= EFF_COUNT) {
    target = 0;
  }
  if (target == settings.effect && !transitionActive) {
    return;
  }
  BeginTransition(target);
  MarkDirty();
}

static void SetOn(bool on) {
  if (on) {
    settings.on = true;
    settings.autoOffWait = false;
    runningSinceMs = millis();
    autoOffFading = false;
    autoOffFadeStartMs = 0;
  } else {
    settings.on = false;
  }
  MarkDirty();
}

static void HandleShortPress() {
  if (settings.autoOffWait) {
    SetOn(true);
    return;
  }
  if (!settings.on) {
    SetOn(true);
    return;
  }
  SetEffect(NextEffect(settings.effect));
}

static void HandleLongPress() {
  SetOn(!settings.on);
}

static void UpdateButton(uint32_t now) {
  bool raw = digitalRead(PIN_BUTTON) == LOW;
  if (raw != btnRaw) {
    btnRaw = raw;
    btnEdgeMs = now;
  }
  if (now - btnEdgeMs < settings.debounceMs) {
    return;
  }
  if (raw == btnStable) {
    if (btnStable && !btnLongFired && (now - btnPressStartMs) >= settings.holdMs) {
      btnLongFired = true;
      HandleLongPress();
    }
    return;
  }
  btnStable = raw;
  if (btnStable) {
    btnPressStartMs = now;
    btnLongFired = false;
  } else if (!btnLongFired) {
    HandleShortPress();
  }
}

// ─────────────────────────── Эффекты ───────────────────────────

static uint16_t SpeedStepMs(uint16_t slow, uint16_t fast) {
  uint16_t s = settings.speed < 1 ? 1 : settings.speed;
  if (s > 10) {
    s = 10;
  }
  return (uint16_t)(slow - (uint32_t)(slow - fast) * (s - 1) / 9);
}

static void RenderBreath(uint32_t now) {
  uint16_t period = SpeedStepMs(7000, 2200);
  float phase = (float)(now % period) / (float)period;
  float value = 0.5f - 0.5f * cosf(phase * 2.0f * PI);
  uint8_t level = (uint8_t)(30 + 225 * value);
  // «Дыхание» цветом программы дышит только если цвет задан явно; иначе — свой тёплый.
  uint32_t baseColor = settings.colorFromProgram ? settings.color : strip.Color(255, 214, 170);
  uint32_t color = ScaleColor(baseColor, level);
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    strip.setPixelColor(i, color);
  }
}

static void RenderWave(uint32_t now) {
  uint16_t step = SpeedStepMs(140, 30);
  uint32_t phase = (now / step) & 255;
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    uint8_t hue = (uint8_t)((i * 255UL / LED_COUNT + phase) & 255);
    strip.setPixelColor(i, Wheel(hue));
  }
}

static void RenderRainbow(uint32_t now) {
  uint16_t step = SpeedStepMs(120, 25);
  uint32_t phase = (now / step) & 255;
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    uint8_t hue = (uint8_t)((i * 3 + phase) & 255);
    strip.setPixelColor(i, Wheel(hue));
  }
}

static void RenderStars(uint32_t now) {
  uint8_t decay = 3 + (uint8_t)(10 - settings.speed);
  if (now - lastEffectFrameMs >= 30) {
    for (uint16_t i = 0; i < LED_COUNT; i++) {
      if (stars[i] > decay) {
        stars[i] = (uint8_t)(stars[i] - decay);
      } else {
        stars[i] = 0;
      }
    }
    uint8_t sparkles = (uint8_t)(1 + settings.speed / 3);
    for (uint8_t s = 0; s < sparkles; s++) {
      uint16_t idx = (uint16_t)(random((long)LED_COUNT));
      stars[idx] = 255;
    }
  }
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    uint8_t level = stars[i];
    uint32_t color = (level > 200)
                         ? strip.Color(220, 240, 255)
                         : strip.Color(140, 180, 255);
    strip.setPixelColor(i, ScaleColor(color, level));
  }
}

static void RenderFire(uint32_t now) {
  if (now - lastEffectFrameMs >= 50) {
    for (uint16_t i = 0; i < LED_COUNT; i++) {
      uint8_t base = (uint8_t)random(0, 60);
      if (random(100) < (long)(4 + settings.speed)) {
        base = (uint8_t)(180 + random(0, 75));
      }
      heat[i] = heat[i] > 20 ? (uint8_t)((heat[i] * 3 + base) / 4) : base;
    }
  }
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    uint8_t h = heat[i];
    uint8_t r = h;
    uint8_t g = (uint8_t)(h > 120 ? (h - 120) * 2 / 3 : 0);
    uint8_t b = (uint8_t)(h > 200 ? (h - 200) / 3 : 0);
    strip.setPixelColor(i, strip.Color(r, g, b));
  }
}

static void RenderSnow(uint32_t now) {
  if (now - lastEffectFrameMs >= 40) {
    for (uint16_t i = 0; i < LED_COUNT; i++) {
      if (snow[i] > 0) {
        snow[i] = (uint8_t)(snow[i] - (2 + (uint8_t)(10 - settings.speed) / 2));
      } else if (random(1000) < (long)(8 + settings.speed * 2)) {
        snow[i] = (uint8_t)(120 + random(0, 135));
      }
    }
  }
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    strip.setPixelColor(i, ScaleColor(strip.Color(200, 220, 255), snow[i]));
  }
}

static void RenderStrobe(uint32_t now) {
  uint16_t period = SpeedStepMs(900, 120);
  bool on = ((now % period) < (period / 2));
  uint32_t color = on ? strip.Color(255, 255, 255) : strip.Color(0, 0, 0);
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    strip.setPixelColor(i, color);
  }
}

static void RenderSolid(uint32_t now) {
  (void)now;
  // Цвет из программы; если его нет — тёплый белый 0xFFD696 (Q-04).
  uint32_t color = settings.color & 0xFFFFFF;
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    strip.setPixelColor(i, color);
  }
}

static void RenderEffect(uint32_t now) {
  if (transitionActive) {
    uint32_t elapsed = now - transitionStartMs;
    uint32_t half = settings.transitionMs / 2;
    if (elapsed >= half && settings.effect != transitionTarget) {
      settings.effect = transitionTarget;
    }
    if (elapsed >= settings.transitionMs) {
      transitionActive = false;
      settings.effect = transitionTarget;
      MarkDirty();
    }
  }

  switch (settings.effect) {
    case EFF_BREATH: RenderBreath(now); break;
    case EFF_WAVE: RenderWave(now); break;
    case EFF_RAINBOW: RenderRainbow(now); break;
    case EFF_STARS: RenderStars(now); break;
    case EFF_FIRE: RenderFire(now); break;
    case EFF_SNOW: RenderSnow(now); break;
    case EFF_STROBE: RenderStrobe(now); break;
    case EFF_SOLID: RenderSolid(now); break;
    default: RenderSolid(now); break;
  }
  lastEffectFrameMs = now;
}

// ─────────────────────────── Яркость кадра ───────────────────────────

static uint8_t FrameBrightnessPercent(uint32_t now) {
  uint8_t base = settings.brightness;
  if (transitionActive) {
    uint32_t elapsed = now - transitionStartMs;
    uint32_t half = settings.transitionMs / 2;
    float k = elapsed < half
                  ? 1.0f - (float)elapsed / (float)half
                  : (float)(elapsed - half) / (float)half;
    if (k < 0.0f) k = 0.0f;
    if (k > 1.0f) k = 1.0f;
    base = (uint8_t)(base * (0.12f + 0.88f * k));
  }
  if (autoOffFading) {
    uint32_t elapsed = now - autoOffFadeStartMs;
    base = elapsed >= 2500 ? 0 : (uint8_t)(base * (1.0f - (float)elapsed / 2500.0f));
  }
  if (!settings.on) {
    base = 0;
  }
  return ClampBrightness(base);
}

// ─────────────────────────── Автовыключение ───────────────────────────

static void UpdateAutoOff(uint32_t now) {
  if (!settings.on || settings.autoOffWait || autoOffFading) {
    return;
  }
  uint32_t limitMs = settings.autoOffSeconds * 1000UL;
  if (limitMs == 0) {
    return;
  }
  if (now - runningSinceMs >= limitMs) {
    autoOffFading = true;
    autoOffFadeStartMs = now;
  }
}

static void FinishAutoOff(uint32_t now) {
  if (!autoOffFading || (now - autoOffFadeStartMs) < 2600) {
    return;
  }
  autoOffFading = false;
  settings.on = false;
  settings.autoOffWait = true;
  strip.clear();
  strip.show();
  MarkDirty();
  Serial.println("Автовыключение: лента погашена, жду кнопку");
}

// ─────────────────────────── Wi-Fi ───────────────────────────

static void StartAccessPoint() {
  if (apActive) {
    return;
  }
  WiFi.softAP(AP_SSID, AP_PASS);
  apActive = true;
  Serial.printf("AP: %s · http://192.168.4.1/\n", AP_SSID);
}

static void UpdateWifi(uint32_t now) {
  if (!apActive) {
    StartAccessPoint();
  }

  if (staSsid.length() == 0) {
    return;
  }

  if (WiFi.status() == WL_CONNECTED) {
    if (!wifiLogged) {
      wifiLogged = true;
      Serial.printf("STA подключено: %s · http://%s/\n", staSsid.c_str(), WiFi.localIP().toString().c_str());
    }
    return;
  }

  wifiLogged = false;
  if (now - wifiLastTryMs >= 15000) {
    wifiLastTryMs = now;
    WiFi.begin(staSsid.c_str(), staPass.c_str());
  }
}

static String WifiText() {
  if (WiFi.status() == WL_CONNECTED) {
    return staSsid;
  }
  if (staSsid.length() > 0) {
    return staSsid + " · нет связи";
  }
  return "не настроена";
}

static String WifiHint() {
  if (WiFi.status() == WL_CONNECTED) {
    return "домашняя сеть";
  }
  if (apActive) {
    return "точка доступа " + String(AP_SSID);
  }
  return "нет сети";
}

static String IpText() {
  if (WiFi.status() == WL_CONNECTED) {
    return WiFi.localIP().toString();
  }
  if (apActive) {
    return WiFi.softAPIP().toString();
  }
  return "—";
}

// ─────────────────────────── Статусный светодиод ───────────────────────────

static void SetStatusPattern(StatusPattern pattern) {
  statusPattern = pattern;
}

static void FlashFault(uint32_t now, uint32_t durationMs) {
  statusFaultUntilMs = now + durationMs;
  SetStatusPattern(STATUS_FAULT);
}

static void UpdateStatusLed(uint32_t now) {
  if (statusFaultUntilMs != 0 && now > statusFaultUntilMs) {
    statusFaultUntilMs = 0;
    statusPattern = (WiFi.status() == WL_CONNECTED)
                        ? STATUS_ONLINE
                        : (apActive ? STATUS_AP : STATUS_CONNECTING);
  }

  uint32_t period = 500;
  switch (statusPattern) {
    case STATUS_CONNECTING: period = 600; break;
    case STATUS_ONLINE: period = 2000; break;
    case STATUS_AP: period = 1200; break;
    case STATUS_FAULT: period = 120; break;
    case STATUS_OFF: period = 4000; break;
  }
  if (now - lastStatusFrameMs < 20) {
    return;
  }
  lastStatusFrameMs = now;
  bool on = ((now % period) < (period / 2));
  if (statusPattern == STATUS_OFF) {
    on = false;
  }
  uint32_t color = 0;
  switch (statusPattern) {
    case STATUS_CONNECTING: color = statusLed.Color(0, 0, 200); break;
    case STATUS_ONLINE: color = statusLed.Color(0, 180, 40); break;
    case STATUS_AP: color = statusLed.Color(220, 160, 0); break;
    case STATUS_FAULT: color = statusLed.Color(255, 0, 0); break;
    case STATUS_OFF: color = 0; break;
  }
  statusLed.setBrightness(40);
  statusLed.setPixelColor(0, on ? color : 0);
  statusLed.show();
}

// ─────────────────────────── HMI: состояние и команды ───────────────────────────

static String StateJson(uint32_t now) {
  uint8_t currentBrightness = FrameBrightnessPercent(now);
  uint32_t currentMa = WorstMilliamps(currentBrightness);
  bool on = settings.on || autoOffFading;
  String body = "{";
  body += "\"ok\":true";
  body += ",\"project\":\"" + String(PROJECT_NAME) + "\"";
  body += ",\"source\":\"прошивка\"";
  body += ",\"values\":{";
  body += "\"on\":";
  body += on ? "true" : "false";
  body += ",\"effect\":";
  body += String(settings.effect);
  body += ",\"effectName\":\"";
  body += EFFECT_NAMES[settings.effect % EFF_COUNT];
  body += "\"";
  body += ",\"activeProgram\":\"";
  body += activeProgram;
  body += "\"";
  body += ",\"color\":\"";
  body += HexColor(settings.color);
  body += "\"";
  body += ",\"brightness\":";
  body += String(settings.brightness);
  body += ",\"speed\":";
  body += String(settings.speed);
  body += ",\"powerLabel\":\"";
  body += on ? "ВЫКЛЮЧИТЬ" : "ВКЛЮЧИТЬ";
  body += "\"";
  body += ",\"powerKind\":\"";
  body += on ? "danger" : "primary";
  body += "\"";
  body += ",\"wifiText\":\"";
  body += WifiText();
  body += "\"";
  body += ",\"wifiConfigured\":";
  body += staSsid.length() > 0 ? "true" : "false";
  body += ",\"wifiSsid\":\"";
  body += staSsid;
  body += "\"";
  body += ",\"wifiAp\":\"";
  body += AP_SSID;
  body += "\"";
  body += ",\"wifiSetupHint\":\"";
  body += staSsid.length() > 0 ? "Сохранена домашняя сеть. Чтобы сменить — введите новую и сохраните." : "Подключитесь к точке доступа Elka-2027 (пароль elka2027), откройте 192.168.4.1 и сохраните домашнюю сеть.";
  body += "\"";
  body += ",\"wifiTextPrev\":\"";
  body += WifiText();
  body += "\"";
  body += ",\"ip\":\"";
  body += IpText();
  body += "\"";
  body += ",\"currentText\":\"";
  body += String(currentMa / 1000) + "." + String((currentMa % 1000) / 100);
  body += " А\"";
  body += ",\"currentHint\":\"расчёт · бюджет ";
  body += String(MAX_MILLIAMPS / 1000) + " А\"";
  body += ",\"wifiHint\":\"";
  body += WifiHint();
  body += "\"";
  body += ",\"hint\":\"";
  body += on ? "Короткое нажатие — следующий эффект, удержание 2 с — выключить." : "Лента выключена. Нажмите кнопку или «ВКЛЮЧИТЬ».";
  body += "\"";
  body += ",\"autoOff\":";
  body += settings.autoOffWait ? "true" : "false";
  body += "}";
  body += ",\"settingsSchema\":";
  body += SETTINGS_SCHEMA_JSON;
  body += ",\"settings\":{";
  body += "\"effect\":" + String(settings.effect);
  body += ",\"brightness\":" + String(settings.brightness);
  body += ",\"speed\":" + String(settings.speed);
  body += ",\"colorText\":\"" + HexColor(settings.color) + "\"";
  body += ",\"autoOffSeconds\":" + String(settings.autoOffSeconds);
  body += ",\"transitionMs\":" + String(settings.transitionMs);
  body += ",\"holdMs\":" + String(settings.holdMs);
  body += ",\"debounceMs\":" + String(settings.debounceMs);
  body += ",\"wifiFallbackMs\":" + String(settings.wifiFallbackMs);
  body += "}";
  body += ",\"programsData\":";
  body += PROGRAMS_DATA_JSON;
  body += ",\"presets\":[]";
  body += ",\"log\":[]";
  body += ",\"bench\":{\"enabled\":false}";
  body += "}";
  return body;
}

static void SendJson(int status, const String& body) {
  server.send(status, "application/json; charset=utf-8", body);
}

static void HandleState() {
  SendJson(200, StateJson(millis()));
}

static void HandlePage() {
  server.send_P(200, "text/html; charset=utf-8", HMI_DEVICE_HTML);
}

static String JsonText(const String& source, const char* key) {
  String pattern = String("\"") + key + "\"";
  int at = source.indexOf(pattern);
  if (at < 0) {
    return "";
  }
  int colon = source.indexOf(':', at + pattern.length());
  if (colon < 0) {
    return "";
  }
  int first = source.indexOf('"', colon + 1);
  if (first < 0) {
    return "";
  }
  int second = source.indexOf('"', first + 1);
  if (second < 0) {
    return "";
  }
  return source.substring(first + 1, second);
}

static long JsonNumber(const String& source, const char* key, long fallback) {
  String pattern = String("\"") + key + "\"";
  int at = source.indexOf(pattern);
  if (at < 0) {
    return fallback;
  }
  int colon = source.indexOf(':', at + pattern.length());
  if (colon < 0) {
    return fallback;
  }
  int index = colon + 1;
  while (index < (int)source.length() && isspace((unsigned char)source[index])) {
    index++;
  }
  bool negative = false;
  if (index < (int)source.length() && source[index] == '-') {
    negative = true;
    index++;
  }
  long value = 0;
  bool any = false;
  while (index < (int)source.length() && isdigit((unsigned char)source[index])) {
    value = value * 10 + (source[index] - '0');
    any = true;
    index++;
  }
  if (!any) {
    return fallback;
  }
  return negative ? -value : value;
}

static void HandleCommand() {
  String body = server.arg("plain");
  String action = JsonText(body, "action");
  if (action.length() == 0) {
    SendJson(400, "{\"ok\":false,\"error\":\"action\"}");
    return;
  }
  if (action == "effect") {
    int index = (int)JsonNumber(body, "index", JsonNumber(body, "value", 0));
    if (index < 0 || index >= EFF_COUNT) {
      SendJson(400, "{\"ok\":false,\"error\":\"index\"}");
      return;
    }
    SetEffect((uint8_t)index);
  } else if (action == "brightness") {
    int value = (int)JsonNumber(body, "value", settings.brightness);
    if (value < 0) value = 0;
    if (value > 100) value = 100;
    uint8_t clamped = ClampBrightness((uint8_t)value);
    if (clamped < (uint8_t)value) {
      FlashFault(millis(), 2500);
    }
    settings.brightness = clamped;
    MarkDirty();
  } else if (action == "speed") {
    int value = (int)JsonNumber(body, "value", settings.speed);
    if (value < 1) value = 1;
    if (value > 10) value = 10;
    settings.speed = (uint8_t)value;
    MarkDirty();
  } else if (action == "program") {
    // Программа из programs.json: сразу применяем её эффект, яркость и скорость.
    // Названия и состав программ живут в JSON, прошивка их не придумывает.
    String program = JsonText(body, "id");
    int effectIndex = (int)JsonNumber(body, "effect", settings.effect);
    if (effectIndex < 0 || effectIndex >= EFF_COUNT) {
      SendJson(400, "{\"ok\":false,\"error\":\"effect\"}");
      return;
    }
    settings.effect = (uint8_t)effectIndex;
    transitionTarget = settings.effect;
    settings.brightness = ClampBrightness((uint8_t)constrain((long)JsonNumber(body, "brightness", settings.brightness), 0L, 100L));
    settings.speed = (uint8_t)constrain((long)JsonNumber(body, "speed", settings.speed), 1L, 10L);
    String colorText = JsonText(body, "color");
    uint32_t parsedColor = ParseHexColor(colorText);
    if (colorText.length() == 0 || parsedColor == COLOR_INVALID) {
      // Цвет не задан программой — тёплый белый по умолчанию.
      settings.color = 0xFFD696;
      settings.colorFromProgram = false;
    } else {
      settings.color = parsedColor;
      settings.colorFromProgram = true;
    }
    activeProgram = program;
    if (!settings.on) {
      SetOn(true);
    } else {
      MarkDirty();
    }
    SaveSettings();
    Serial.printf("PROGRAM: %s (эффект %d)\n", program.c_str(), effectIndex);
    SendJson(200, StateJson(millis()));
    return;
  } else if (action == "power.toggle") {
    SetOn(!settings.on);
  } else if (action == "wifi.save") {
    String ssid = JsonText(body, "ssid");
    String pass = JsonText(body, "pass");
    ssid.trim();
    if (ssid.length() == 0 || ssid.length() > 32 || pass.length() > 64 ||
        (pass.length() > 0 && pass.length() < 8)) {
      SendJson(400, "{\"ok\":false,\"error\":\"ssid/pass\"}");
      return;
    }
    SaveWifiCreds(ssid, pass);
    Serial.printf("Wi-Fi сохранён в NVS: %s\n", ssid.c_str());
    SendJson(200, "{\"ok\":true,\"restart\":true}");
    delay(300);
    ESP.restart();
    return;
  } else if (action == "wifi.forget") {
    SaveWifiCreds("", "");
    SendJson(200, "{\"ok\":true,\"restart\":true}");
    delay(300);
    ESP.restart();
    return;
  } else if (action == "settings.save") {
    // Настройки формы HMI: сохраняем в NVS и применяем сразу, без перезапуска.
    settings.autoOffSeconds = (uint32_t)constrain((long)JsonNumber(body, "autoOffSeconds", settings.autoOffSeconds), 3600L, 43200L);
    settings.transitionMs = (uint16_t)constrain((long)JsonNumber(body, "transitionMs", settings.transitionMs), 100L, 3000L);
    settings.holdMs = (uint16_t)constrain((long)JsonNumber(body, "holdMs", settings.holdMs), 500L, 10000L);
    settings.debounceMs = (uint16_t)constrain((long)JsonNumber(body, "debounceMs", settings.debounceMs), 5L, 200L);
    settings.wifiFallbackMs = (uint32_t)constrain((long)JsonNumber(body, "wifiFallbackMs", settings.wifiFallbackMs), 30000L, 600000L);
    int effectIndex = (int)JsonNumber(body, "effect", settings.effect);
    if (effectIndex >= 0 && effectIndex < EFF_COUNT) {
      settings.effect = (uint8_t)effectIndex;
      transitionTarget = settings.effect;
    }
    settings.brightness = ClampBrightness((uint8_t)constrain((long)JsonNumber(body, "brightness", settings.brightness), 0L, 100L));
    settings.speed = (uint8_t)constrain((long)JsonNumber(body, "speed", settings.speed), 1L, 10L);
    SaveSettings();
    Serial.println("SETTINGS: сохранены в NVS");
    SendJson(200, "{\"ok\":true}");
    return;
  } else if (action == "power") {
    int value = (int)JsonNumber(body, "value", JsonNumber(body, "on", 0));
    SetOn(value != 0);
  } else {
    SendJson(400, "{\"ok\":false,\"error\":\"action\"}");
    return;
  }

  SendJson(200, "{\"ok\":true}");
}

static void HandleNotFound() {
  SendJson(404, "{\"ok\":false,\"error\":\"not found\"}");
}

// JSON проекта с платы: список файлов и текст одного файла (вкладка «JSON»).
static void HandleTemplates() {
  String body = "{\"ok\":true,\"folder\":\"LittleFS:/templates\",\"source\":\"LittleFS\",\"files\":[";
  bool first = true;
  int count = 0;
  File root = LittleFS.open("/templates");
  if (root && root.isDirectory()) {
    File entry = root.openNextFile();
    while (entry) {
      if (!entry.isDirectory()) {
        String name = String(entry.name());
        int slash = name.lastIndexOf('/');
        if (slash >= 0) {
          name = name.substring(slash + 1);
        }
        if (!first) {
          body += ",";
        }
        first = false;
        count++;
        body += "{\"name\":\"" + name + "\",\"path\":\"/templates/" + name +
                "\",\"size\":" + String((uint32_t)entry.size()) + ",\"source\":\"LittleFS\"}";
      }
      entry.close();
      entry = root.openNextFile();
    }
    root.close();
  } else {
    body += "";
  }
  body += "],\"count\":" + String(count) + "}";
  SendJson(200, body);
}

static void HandleTemplateFile() {
  String file = server.arg("file");
  file.trim();
  if (file.length() == 0 || file.indexOf("..") >= 0 || file.indexOf('/') >= 0) {
    SendJson(400, "{\"ok\":false,\"error\":\"file\"}");
    return;
  }
  File handle = LittleFS.open(String("/templates/") + file, "r");
  if (!handle) {
    SendJson(404, "{\"ok\":false,\"error\":\"нет файла в LittleFS\"}");
    return;
  }
  String text = handle.readString();
  handle.close();
  server.send(200, "text/plain; charset=utf-8", text);
}

static void SetupWeb() {
  server.on("/", HTTP_GET, HandlePage);
  server.on("/panel.html", HTTP_GET, HandlePage);
  server.on("/api/state", HTTP_GET, HandleState);
  server.on("/api/templates", HTTP_GET, HandleTemplates);
  server.on("/api/template", HTTP_GET, HandleTemplateFile);
  server.on("/api/health", HTTP_GET, []() { server.send(200, "text/plain", "ok"); });
  server.on("/api/command", HTTP_POST, HandleCommand);
  server.on("/favicon.ico", HTTP_GET, []() { server.send(204); });
  server.onNotFound(HandleNotFound);
  server.begin();
}

}  // namespace

// ─────────────────────────── Arduino entry points ───────────────────────────

void setup() {
  // Образ LittleFS с JSON проекта: без него вкладка «JSON» пустая.
  if (!LittleFS.begin(true)) {
    Serial.println("LittleFS: не смонтирован");
  }
  Serial.begin(115200);
  delay(80);

  pinMode(PIN_BUTTON, INPUT_PULLUP);
  btnRaw = digitalRead(PIN_BUTTON) == LOW;
  btnStable = btnRaw;
  btnPressStartMs = millis();

  strip.begin();
  strip.clear();
  strip.show();
  statusLed.begin();
  statusLed.clear();
  statusLed.show();

  nvsReady = prefs.begin("elka2027", false);
  if (nvsReady) {
    LoadSettings();
  }
  settings.brightness = ClampBrightness(settings.brightness);

  randomSeed(esp_random());
  for (uint16_t i = 0; i < LED_COUNT; i++) {
    heat[i] = (uint8_t)random(0, 80);
    snow[i] = 0;
    stars[i] = 0;
  }

  if (esp_reset_reason() == ESP_RST_BROWNOUT) {
    Serial.println("Питание просело (brownout) — проверьте блок питания и провод");
    statusFaultUntilMs = millis() + 5000;
    statusPattern = STATUS_FAULT;
  }

  WiFi.mode(WIFI_AP_STA);
  WiFi.setSleep(false);
  wifiStartMs = millis();
  wifiLastTryMs = millis();
  StartAccessPoint();
  if (staSsid.length() > 0) {
    WiFi.begin(staSsid.c_str(), staPass.c_str());
    SetStatusPattern(STATUS_CONNECTING);
  } else {
    SetStatusPattern(STATUS_AP);
  }

  SetupWeb();

  if (settings.on) {
    runningSinceMs = millis();
  }
  autoOffFading = false;
  lastEffectFrameMs = millis();

#if defined(ESP_ARDUINO_VERSION_MAJOR) && ESP_ARDUINO_VERSION_MAJOR >= 3
  esp_task_wdt_config_t twdt_config = {
      .timeout_ms = 20000,
      .idle_core_mask = 0,
      .trigger_panic = true,
  };
  esp_task_wdt_init(&twdt_config);
#else
  esp_task_wdt_init(20, true);
#endif
  esp_task_wdt_add(NULL);

  Serial.printf("\n%s · %s · %s\n", PROJECT_NAME, BOARD_NAME, CASE_ID);
  Serial.printf("Диодов: %u · лента GPIO%d · кнопка GPIO%d · статус GPIO%d\n",
                LED_COUNT, PIN_STRIP, PIN_BUTTON, PIN_STATUS_LED);
  if (staSsid.length() > 0) {
    Serial.printf("Сеть из NVS: %s (ожидаю подключение)\n", staSsid.c_str());
  } else {
    Serial.println("Сеть не настроена: подключитесь к точке доступа и сохраните её в панели");
  }
  Serial.printf("Точка доступа: %s · http://192.168.4.1/\n", AP_SSID);
  Serial.println("Панель: / (device.html из виджетов студии)");
}

void loop() {
  esp_task_wdt_reset();
  server.handleClient();
  PollSerialProvisioning();

  uint32_t now = millis();
  UpdateButton(now);
  UpdateWifi(now);
  UpdateAutoOff(now);
  FinishAutoOff(now);

  if (now - lastEffectFrameMs >= FRAME_INTERVAL_MS) {
    if (settings.on || autoOffFading || transitionActive) {
      RenderEffect(now);
      strip.setBrightness((uint8_t)(FrameBrightnessPercent(now) * 255UL / 100UL));
      strip.show();
    } else {
      strip.clear();
      strip.show();
    }
  }

  if (WiFi.status() == WL_CONNECTED) {
    if (statusPattern == STATUS_CONNECTING || statusPattern == STATUS_AP) {
      SetStatusPattern(STATUS_ONLINE);
    }
  } else if (statusPattern == STATUS_ONLINE) {
    SetStatusPattern(staSsid.length() > 0 ? STATUS_CONNECTING : STATUS_AP);
  }
  if (!settings.on && statusPattern != STATUS_FAULT) {
    SetStatusPattern(settings.autoOffWait ? STATUS_AP : STATUS_OFF);
  }
  UpdateStatusLed(now);

  if (dirty && (now - dirtyAtMs) >= 600) {
    SaveSettings();
  }
}
