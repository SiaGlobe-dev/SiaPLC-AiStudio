/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Сгенерировано BlockComposer: статическая композиция паспортных блоков.
// Проект: @@PROJECT_TITLE@@ · кейс @@CASE_ID@@ · плата @@BOARD_NAME@@
// @@GENERATED_AT@@

#include <Arduino.h>
#include <WiFi.h>
#include <WebServer.h>
#include <Wire.h>
#include <ArduinoJson.h>
#include <Preferences.h>
#include <math.h>
#include <time.h>
#include "hmi_assets.h"

#if __has_include(<ESP32Servo.h>)
#include <ESP32Servo.h>
#define SIA_HAS_SERVO 1
#else
#define SIA_HAS_SERVO 0
#endif

// ─────────────── Единый слой железа IHal: EspHal / BenchHal ───────────────
class IHal {
 public:
  virtual ~IHal() {}
  // Единый источник времени: стенд подменяет его виртуальными часами.
  virtual uint32_t millis() = 0;
  virtual uint32_t micros() = 0;
  virtual int64_t epoch() = 0;
  // Задержка только для протоколов бит-бэнга (TM1637, 74HC595 и т.п.).
  // В Bench виртуальное время сдвигается, чтобы стенд не зависал.
  virtual void delayMicroseconds(uint32_t value) = 0;
  virtual void pinModeInput(int pin, bool pullup) = 0;
  virtual void pinModeOutput(int pin) = 0;
  virtual int digitalRead(int pin) = 0;
  virtual void digitalWrite(int pin, bool value) = 0;
  virtual int analogRead(int pin) = 0;
  virtual int touchRead(int pin) = 0;
  virtual void analogReadResolution(int bits) = 0;
  virtual void pwmSetup(int channel, uint32_t frequency, uint8_t resolution) = 0;
  virtual void pwmAttach(int pin, int channel) = 0;
  virtual void pwmWrite(int channel, uint32_t duty) = 0;
  virtual void i2cBegin() = 0;
  virtual void uartBegin(int port, int rxPin, int txPin, uint32_t baud) = 0;
  virtual int uartAvailable(int port) = 0;
  virtual int uartRead(int port) = 0;
  virtual void uartWrite(int port, uint8_t value) = 0;
  virtual void oneWireBegin(int pin) = 0;
  virtual void servoAttach(int pin, int minUs, int maxUs) = 0;
  virtual void servoWrite(int pin, int angle) = 0;
};

class EspHal : public IHal {
 public:
  uint32_t millis() override { return ::millis(); }
  uint32_t micros() override { return ::micros(); }
  int64_t epoch() override { return static_cast<int64_t>(time(nullptr)); }
  void delayMicroseconds(uint32_t value) override { ::delayMicroseconds(value); }
  void pinModeInput(int pin, bool pullup) override { pinMode(pin, pullup ? INPUT_PULLUP : INPUT); }
  void pinModeOutput(int pin) override { pinMode(pin, OUTPUT); }
  int digitalRead(int pin) override { return ::digitalRead(pin); }
  void digitalWrite(int pin, bool value) override { ::digitalWrite(pin, value ? HIGH : LOW); }
  int analogRead(int pin) override { return ::analogRead(pin); }
  int touchRead(int pin) override { return ::touchRead(pin); }
  void analogReadResolution(int bits) override { ::analogReadResolution(bits); }
  void pwmSetup(int channel, uint32_t frequency, uint8_t resolution) override { ledcSetup(channel, frequency, resolution); }
  void pwmAttach(int pin, int channel) override {
    ledcAttachPin(pin, channel);
    // Маска каналов, реально подключённых к пинам. При входе в стенд гасим
    // только их: каналы библиотеки Servo трогать нельзя (дёрнется привод).
    if (channel >= 0 && channel < 16) { attachedPwm_ |= static_cast<uint16_t>(1u << channel); }
  }
  void pwmWrite(int channel, uint32_t duty) override { ledcWrite(channel, duty); }
  uint16_t attachedPwmChannels() const { return attachedPwm_; }
  void i2cBegin() override { Wire.begin(); }
  void uartBegin(int port, int rxPin, int txPin, uint32_t baud) override {
    if (port == 0) { Serial.begin(baud); return; }
    if (port == 1) { Serial1.begin(baud, SERIAL_8N1, rxPin, txPin); return; }
    Serial2.begin(baud, SERIAL_8N1, rxPin, txPin);
  }
  int uartAvailable(int port) override {
    if (port == 0) { return Serial.available(); }
    if (port == 1) { return Serial1.available(); }
    return Serial2.available();
  }
  int uartRead(int port) override {
    if (port == 0) { return Serial.read(); }
    if (port == 1) { return Serial1.read(); }
    return Serial2.read();
  }
  void uartWrite(int port, uint8_t value) override {
    if (port == 0) { Serial.write(value); return; }
    if (port == 1) { Serial1.write(value); return; }
    Serial2.write(value);
  }
  void oneWireBegin(int) override {}
  void servoAttach(int pin, int minUs, int maxUs) override {
#if SIA_HAS_SERVO
    for (int i = 0; i < 8; i++) {
      if (!servoUsed_[i] || servoPin_[i] == pin) {
        servoUsed_[i] = true;
        servoPin_[i] = pin;
        servo_[i].setPeriodHertz(50);
        servo_[i].attach(pin, minUs, maxUs);
        return;
      }
    }
#endif
    (void)pin; (void)minUs; (void)maxUs;
  }
  void servoWrite(int pin, int angle) override {
#if SIA_HAS_SERVO
    for (int i = 0; i < 8; i++) if (servoUsed_[i] && servoPin_[i] == pin) { servo_[i].write(angle); return; }
#endif
    (void)pin; (void)angle;
  }
 private:
  uint16_t attachedPwm_ = 0;
#if SIA_HAS_SERVO
  Servo servo_[8];
  int servoPin_[8] = {-1, -1, -1, -1, -1, -1, -1, -1};
  bool servoUsed_[8] = {false, false, false, false, false, false, false, false};
#endif
};

class BenchHal : public IHal {
 public:
  explicit BenchHal(IHal& real) : real_(real) {
    for (int i = 0; i < 64; i++) { digitalSet_[i] = false; analogSet_[i] = false; touchSet_[i] = false; touchValue_[i] = 100000; }
    ms_ = real.millis();
    micros_ = real.micros();
    epoch_ = real.epoch();
  }
  // Виртуальные часы стенда: при включении синхронизируются с реальными,
  // дальше двигаются только командами bench.time.*
  void syncClockFrom(IHal& real) { ms_ = real.millis(); micros_ = real.micros(); epoch_ = real.epoch(); }
  void advanceTime(uint32_t ms) { ms_ += ms; micros_ += ms * 1000UL; epoch_ += ms / 1000; }
  void setEpoch(int64_t epoch) { epoch_ = epoch; }
  uint32_t millis() override { return ms_; }
  uint32_t micros() override { return micros_; }
  int64_t epoch() override { return epoch_; }
  void delayMicroseconds(uint32_t value) override {
    micros_ += value;
    ms_ += value / 1000UL;
    epoch_ += static_cast<int64_t>(value / 1000000UL);
  }
  void setDigital(int pin, bool value) { if (pin >= 0 && pin < 64) { digitalSet_[pin] = true; digitalValue_[pin] = value; } }
  void setAnalog(int pin, int value) { if (pin >= 0 && pin < 64) { analogSet_[pin] = true; analogValue_[pin] = value; } }
  void setTouch(int pin, int value) { if (pin >= 0 && pin < 64) { touchSet_[pin] = true; touchValue_[pin] = value; } }
  // Гасит ШИМ, подключённый к пинам, нулевой скважностью. Вызывается при входе
  // в стенд, пока каналы ещё принадлежат блокам, а не симуляции.
  void zeroPwm(uint16_t channels) {
    for (int channel = 0; channel < 16; channel++) {
      if ((channels & static_cast<uint16_t>(1u << channel)) != 0) {
        real_.pwmWrite(channel, 0);
      }
    }
  }
  void pinModeInput(int pin, bool pullup) override { real_.pinModeInput(pin, pullup); }
  void pinModeOutput(int pin) override { real_.pinModeOutput(pin); }
  int digitalRead(int pin) override { return (pin >= 0 && pin < 64 && digitalSet_[pin]) ? (digitalValue_[pin] ? 1 : 0) : real_.digitalRead(pin); }
  // Стенд в железо не пишет. Физические выходы уже переведены в безопасное
  // состояние при входе в режим; дальше запись блоков только запоминается,
  // иначе симуляция включает ТЭН на живой плате.
  void digitalWrite(int pin, bool value) override {
    if (pin >= 0 && pin < 64) { digitalValue_[pin] = value; }
  }
  int analogRead(int pin) override { return (pin >= 0 && pin < 64 && analogSet_[pin]) ? analogValue_[pin] : real_.analogRead(pin); }
  int touchRead(int pin) override { return (pin >= 0 && pin < 64 && touchSet_[pin]) ? touchValue_[pin] : 100000; }
  void analogReadResolution(int bits) override { real_.analogReadResolution(bits); }
  void pwmSetup(int channel, uint32_t frequency, uint8_t resolution) override { real_.pwmSetup(channel, frequency, resolution); }
  void pwmAttach(int pin, int channel) override { real_.pwmAttach(pin, channel); }
  // ШИМ в стенде тоже не трогает железо: скважность выставляется в ноль при
  // входе в режим, а расчёт блоков остаётся видимым в /api/state.
  void pwmWrite(int channel, uint32_t duty) override { (void)channel; (void)duty; }
  void i2cBegin() override { real_.i2cBegin(); }
  void uartBegin(int, int, int, uint32_t) override {}
  int uartAvailable(int port) override {
    if (port < 0 || port > 2) { return 0; }
    return uartCount_[port];
  }
  int uartRead(int port) override {
    if (port < 0 || port > 2 || uartCount_[port] <= 0) { return -1; }
    int value = uartBuffer_[port][uartHead_[port]];
    uartHead_[port] = (uartHead_[port] + 1) % 64;
    uartCount_[port]--;
    return value;
  }
  void uartWrite(int, uint8_t value) override { uartLastTx_ = value; uartTxCount_++; }
  void pushUart(int port, uint8_t value) {
    if (port < 0 || port > 2 || uartCount_[port] >= 64) { return; }
    uartBuffer_[port][(uartHead_[port] + uartCount_[port]) % 64] = value;
    uartCount_[port]++;
  }
  void oneWireBegin(int pin) override { real_.oneWireBegin(pin); }
  void servoAttach(int pin, int minUs, int maxUs) override { real_.servoAttach(pin, minUs, maxUs); }
  // Привод в стенде не двигается: последняя позиция удерживается механикой,
  // а новая команда блока в железо не уходит.
  void servoWrite(int pin, int angle) override { (void)pin; (void)angle; }
 private:
  IHal& real_;
  uint32_t ms_ = 0;
  uint32_t micros_ = 0;
  int64_t epoch_ = 0;
  bool digitalSet_[64];
  bool digitalValue_[64];
  bool analogSet_[64];
  int analogValue_[64];
  bool touchSet_[64];
  int touchValue_[64];
  uint8_t uartBuffer_[3][64];
  int uartHead_[3] = {0, 0, 0};
  int uartCount_[3] = {0, 0, 0};
  int uartLastTx_ = 0;
  int uartTxCount_ = 0;
};

extern IHal* g_hal;

// Журнал событий прошивки: кольцевой буфер, отдаётся в /api/state как log[].
// HMI-таблица и список событий на устройстве читают именно его.
constexpr uint8_t FIRMWARE_LOG_CAPACITY = 24;
struct FirmwareLogEntry {
  char time[9] = "--:--:--";
  char level[8] = "info";
  // Русский текст в UTF-8 — 2 байта на букву: 80 байт обрезали сообщения
  // вроде «Стенд ВКЛ: выходы выключены, датчики сброшены» на середине слова.
  char text[128] = "";
};
FirmwareLogEntry firmwareLog[FIRMWARE_LOG_CAPACITY];
uint8_t firmwareLogHead = 0;
uint8_t firmwareLogCount = 0;

void firmwareLogAdd(const char* level, const char* text) {
  FirmwareLogEntry& entry = firmwareLog[firmwareLogHead];
  int64_t epoch = g_hal != nullptr ? g_hal->epoch() : 0;
  if (epoch > 1577836800LL) {
    uint32_t seconds = static_cast<uint32_t>(epoch % 86400LL);
    snprintf(entry.time, sizeof(entry.time), "%02u:%02u:%02u",
             static_cast<unsigned>(seconds / 3600UL),
             static_cast<unsigned>((seconds / 60UL) % 60UL),
             static_cast<unsigned>(seconds % 60UL));
  } else {
    uint32_t seconds = g_hal != nullptr ? static_cast<uint32_t>(g_hal->millis() / 1000UL) : 0;
    snprintf(entry.time, sizeof(entry.time), "%02u:%02u",
             static_cast<unsigned>((seconds / 60UL) % 100UL),
             static_cast<unsigned>(seconds % 60UL));
  }
  strncpy(entry.level, level == nullptr ? "info" : level, sizeof(entry.level) - 1);
  entry.level[sizeof(entry.level) - 1] = '\0';
  strncpy(entry.text, text == nullptr ? "" : text, sizeof(entry.text) - 1);
  entry.text[sizeof(entry.text) - 1] = '\0';
  firmwareLogHead = static_cast<uint8_t>((firmwareLogHead + 1U) % FIRMWARE_LOG_CAPACITY);
  if (firmwareLogCount < FIRMWARE_LOG_CAPACITY) { firmwareLogCount++; }
}

// Массивы фиксированной ёмкости для блоков логики. Это не HMI-состояние:
// массивы живут только внутри прошивки и передаются по проводам по ссылке.
struct IntArray {
  int values[16];
  uint8_t count = 0;
};
struct RealArray {
  float values[16];
  uint8_t count = 0;
};
struct StringArray {
  String values[16];
  uint8_t count = 0;
};

// Структура-запись: разнотипные поля передаются по значению.
// В паспортах порт типа "record"; поля — общий набор, именованные
// структуры проектов появятся поверх этого же механизма.
struct SiaRecord {
  float valueA = 0;
  float valueB = 0;
  int32_t count = 0;
  bool flag = false;
  String label;
};

@@BLOCK_INCLUDES@@

IHal* g_hal = nullptr;

namespace {

WebServer server(80);
EspHal espHal;
BenchHal benchHal(espHal);
bool benchMode = false;
constexpr char WIFI_SSID[] = "@@WIFI_SSID@@";
constexpr char WIFI_PASSWORD[] = "@@WIFI_PASSWORD@@";
constexpr char WIFI_AP_SSID[] = "@@WIFI_AP_SSID@@";
constexpr char WIFI_AP_PASSWORD[] = "@@WIFI_AP_PASSWORD@@";
constexpr char NVS_NAMESPACE[] = "@@NVS_NAMESPACE@@";

@@BLOCK_INSTANCES@@

// Вход и выход из режима «Стенд».
// Вход: сначала выходы принудительно переводятся в безопасное состояние
// (реле/зуммер/GPIO — командой «выключить» из паспорта, ШИМ — нулевой
// скважностью), и только потом весь I/O уходит в BenchHal, который в железо
// не пишет. Порядок важен: гарантию безопасности даёт реальный HAL, а не
// заглушка, поэтому «выключить» нельзя делать после переключения.
void applyBenchMode(bool enable) {
  benchMode = enable;
  if (benchMode) {
    benchHal.syncClockFrom(espHal);
    g_hal = &espHal;
@@BENCH_SAFE@@
    benchHal.zeroPwm(espHal.attachedPwmChannels());
    // Датчики тоже начинают с чистого листа: подмена/обрыв, выставленные
    // в прошлый заход, не должны переезжать в новый стенд.
@@BENCH_SENSOR_RESET@@
    // Событие видно в журнале панели и в logMini — чтобы вход в стенд был
    // заметен, а не «незаметно включился».
    firmwareLogAdd("warn", "Стенд ВКЛ: выходы выключены, датчики сброшены");
  } else {
    firmwareLogAdd("info", "Стенд ВЫКЛ: управление вернулось программе");
  }
  g_hal = benchMode ? static_cast<IHal*>(&benchHal) : static_cast<IHal*>(&espHal);
}

void sendJson(int code, const String& body) {
  server.sendHeader("Cache-Control", "no-store");
  server.send(code, "application/json; charset=utf-8", body);
}

void handleState() {
  JsonDocument doc;
  doc["ok"] = true;
  JsonObject values = doc["values"].to<JsonObject>();
@@BLOCK_STATES@@
@@HMI_ALIASES@@
  // Общие HMI-значения, которые симулятор редактора уже отдаёт: Wi-Fi.
  bool hmiWifiConnected = WiFi.status() == WL_CONNECTED;
  values["wifi"] = hmiWifiConnected;
  values["ip"] = hmiWifiConnected ? WiFi.localIP().toString() : "—";
  values["wifiText"] = hmiWifiConnected
      ? String("STA · ") + WiFi.localIP().toString()
      : "нет связи";
  values["wifiTone"] = hmiWifiConnected ? "ok" : "bad";
  values["wifiStatus"] = hmiWifiConnected ? "STA" : "нет связи";
  values["rssi"] = hmiWifiConnected ? WiFi.RSSI() : 0;
  // События прошивки (свежие первыми) — для hmi_list/hmi_table на устройстве.
  JsonArray logArray = doc["log"].to<JsonArray>();
  for (uint8_t offset = 0; offset < firmwareLogCount; ++offset) {
    uint8_t index = static_cast<uint8_t>(
        (firmwareLogHead + FIRMWARE_LOG_CAPACITY - 1U - offset) % FIRMWARE_LOG_CAPACITY);
    const FirmwareLogEntry& entry = firmwareLog[index];
    JsonObject item = logArray.add<JsonObject>();
    item["time"] = entry.time;
    item["level"] = entry.level;
    item["text"] = entry.text;
  }
  doc["firmware"] = true;
  doc["source"] = "прошивка";
  doc["benchMode"] = benchMode;
  // HMI-форма стенда читает state.bench.enabled (чип и кнопка), поэтому
  // отдаём объект, а не только верхнеуровневый benchMode.
  JsonObject bench = doc["bench"].to<JsonObject>();
  bench["enabled"] = benchMode;
  JsonArray benchSensors = bench["sensors"].to<JsonArray>();
@@BENCH_SENSORS@@
  doc["uptime"] = static_cast<uint32_t>(millis() / 1000UL);
  doc["heap"] = ESP.getFreeHeap();
  String out;
  serializeJson(doc, out);
  sendJson(200, out);
}

void handleCommand() {
  JsonDocument doc;
  DeserializationError error = deserializeJson(doc, server.arg("plain"));
  if (error) {
    sendJson(400, "{\"ok\":false,\"error\":\"bad json\"}");
    return;
  }

  String action = doc["action"] | "";
  if (action.length() > 0) {
    char commandText[80];
    snprintf(commandText, sizeof(commandText), "Команда: %s", action.c_str());
    firmwareLogAdd("info", commandText);
  }

  if (action == "bench.set") {
    // HMI-форма присылает enabled, старые страницы/API — value.
    // Принимаем оба поля, иначе кнопка «Включить стенд» молча выключала режим.
    bool enable = doc["enabled"] | false;
    if (!doc["value"].isNull()) { enable = doc["value"] | enable; }
    applyBenchMode(enable);
  } else if (action == "bench.toggle") {
    applyBenchMode(!benchMode);
  } else if (action == "bench.digital") {
    benchHal.setDigital(doc["pin"] | 0, doc["value"] | false);
  } else if (action == "bench.analog") {
    benchHal.setAnalog(doc["pin"] | 0, doc["value"] | 0);
  } else if (action == "bench.touch") {
    benchHal.setTouch(doc["pin"] | 0, doc["value"] | 0);
  } else if (action == "bench.uart.rx") {
    benchHal.pushUart(doc["port"] | 1, static_cast<uint8_t>(doc["value"] | 0));
  } else if (action == "bench.time.advance") {
    benchHal.advanceTime(static_cast<uint32_t>(doc["ms"] | 0));
  } else if (action == "bench.time.set") {
    benchHal.setEpoch(static_cast<int64_t>(doc["epoch"] | 0));
  }

  if (action == "bench.set" || action == "bench.toggle") {
    // Выключили стенд — вернуть датчики к реальным показаниям.
@@BENCH_RESET@@
  }

@@BLOCK_COMMANDS@@
@@BENCH_COMMANDS@@

  sendJson(200, "{\"ok\":true}");
}

void setupWifi() {
  WiFi.mode(WIFI_STA);

  // Берём сохранённые сетевые реквизиты из NVS, чтобы BlockComposer-прошивка
  // могла использовать уже провизионенную плату. Значения не попадают в API.
  String ssid = WIFI_SSID;
  String password = WIFI_PASSWORD;
  Preferences prefs;
  if (prefs.begin(NVS_NAMESPACE, true)) {
    String savedSsid = prefs.getString("staSsid", "");
    String savedPass = prefs.getString("staPass", "");
    if (savedSsid.length() > 0) {
      ssid = savedSsid;
      password = savedPass;
    }
    prefs.end();
  }

  if (ssid.length() > 0) {
    WiFi.begin(ssid.c_str(), password.c_str());
    uint32_t until = millis() + 20000;
    while (WiFi.status() != WL_CONNECTED && millis() < until) {
      delay(250);
    }
  }
  if (WiFi.status() != WL_CONNECTED) {
    WiFi.mode(WIFI_AP);
    WiFi.softAP(WIFI_AP_SSID, WIFI_AP_PASSWORD);
  }
}

// Провизор Wi-Fi по serial: студия отправляет "wifi ssid|pass\n", плата
// сохраняет значения в NVS (ключи staSsid/staPass) и перезагружается.
// Без этого BlockComposer-прошивку нельзя было провизионить из «Прошивки».
void handleSerialProvision() {
  static char line[96];
  static size_t length = 0;
  while (Serial.available() > 0) {
    char ch = static_cast<char>(Serial.read());
    if (ch == '\n' || ch == '\r') {
      if (length == 0) { continue; }
      line[length] = '\0';
      length = 0;
      if (strncmp(line, "wifi ", 5) != 0) { continue; }

      const char* rest = line + 5;
      const char* pipe = strchr(rest, '|');
      String ssid = pipe ? String(rest).substring(0, pipe - rest) : String(rest);
      String password = pipe ? String(pipe + 1) : String();
      if (ssid.length() == 0) {
        Serial.println("wifi ОШИБКА: пустой SSID");
        continue;
      }

      Preferences prefs;
      if (!prefs.begin(NVS_NAMESPACE, false)) {
        Serial.println("wifi ОШИБКА: NVS недоступен");
        continue;
      }
      prefs.putString("staSsid", ssid);
      prefs.putString("staPass", password);
      prefs.end();
      Serial.println("wifi сохранён, перезапуск");
      delay(150);
      ESP.restart();
    } else if (length < sizeof(line) - 1) {
      line[length++] = ch;
    }
  }
}

}  // namespace

void setup() {
  g_hal = &espHal;
  Serial.begin(115200);
  firmwareLogAdd("info", "Загрузка прошивки");
@@BLOCK_SETUP@@

  setupWifi();
  firmwareLogAdd(WiFi.status() == WL_CONNECTED ? "ok" : "warn",
                 WiFi.status() == WL_CONNECTED ? "Wi-Fi подключён" : "Wi-Fi: точка доступа");
  server.on("/", HTTP_GET, []() {
    // Страница HMI может быть больше 100 КБ: отдаём потоком, без единой String-аллокации.
    // no-store: иначе браузер держит старую панель после перепрошивки и в старой
    // версии могли оставаться устаревшие/дублированные виджеты.
    server.sendHeader("Cache-Control", "no-store, max-age=0");
    server.sendHeader("Pragma", "no-cache");
    const size_t htmlBytes = strlen(HMI_DEVICE_HTML);
    server.setContentLength(htmlBytes);
    server.send(200, "text/html; charset=utf-8", "");
    const char* cursor = HMI_DEVICE_HTML;
    size_t left = htmlBytes;
    while (left > 0) {
      const size_t chunk = left > 2048 ? 2048 : left;
      server.sendContent(cursor, chunk);
      cursor += chunk;
      left -= chunk;
    }
  });
  server.on("/api/state", HTTP_GET, handleState);
  server.on("/api/command", HTTP_POST, handleCommand);
  server.on("/api/health", HTTP_GET, []() {
    JsonDocument doc;
    doc["ok"] = true;
    doc["project"] = "@@PROJECT_TITLE@@";
    doc["uptime"] = static_cast<uint32_t>(millis() / 1000UL);
    doc["heap"] = ESP.getFreeHeap();
    String out;
    serializeJson(doc, out);
    sendJson(200, out);
  });
  server.onNotFound([]() { sendJson(404, "{\"ok\":false,\"error\":\"not found\"}"); });
  server.begin();
}

void loop() {
  handleSerialProvision();
  server.handleClient();
  static int8_t lastWifiConnected = -1;
  bool wifiConnected = WiFi.status() == WL_CONNECTED;
  if (lastWifiConnected < 0) {
    // Первый проход только синхронизирует флаг: событие уже записано в setup().
    lastWifiConnected = wifiConnected ? 1 : 0;
  } else if (wifiConnected != (lastWifiConnected == 1)) {
    lastWifiConnected = wifiConnected ? 1 : 0;
    firmwareLogAdd(wifiConnected ? "ok" : "bad",
                   wifiConnected ? "Wi-Fi подключён" : "Wi-Fi потерян");
  }
  // В стенде подменяется только чтение датчиков; часы должны идти реально,
  // иначе программа стоит на 0 % и не переходит по этапам.
  if (benchMode) { benchHal.syncClockFrom(espHal); }
  uint32_t now = g_hal->millis();
@@DELAYED_WIRES@@
@@BLOCK_UPDATES@@
@@BLOCK_EVENTS@@
@@DELAYED_SAMPLING@@
  delay(2);
}
