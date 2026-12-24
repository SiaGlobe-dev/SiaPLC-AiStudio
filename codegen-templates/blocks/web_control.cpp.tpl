/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
#include <Preferences.h>

class WebControl {
 public:
  explicit WebControl(const char* key) : key_(key) {}
  void begin() {
    prefs_.begin("blockcomp", false);
    value_ = prefs_.getBool(key_.c_str(), false);
    number_ = prefs_.getFloat((String(key_) + "_n").c_str(), 0);
  }
  void update(uint32_t now) {
    if (!dirty_) return;
    if (dirtyAt_ == 0) dirtyAt_ = now;
    if (now - dirtyAt_ < 1500) return;
    prefs_.putBool(key_.c_str(), value_);
    prefs_.putFloat((String(key_) + "_n").c_str(), number_);
    dirty_ = false;
    dirtyAt_ = 0;
  }
  void set(bool value) { value_ = value; dirty_ = true; }
  void toggle() { value_ = !value_; dirty_ = true; }
  void setNumber(float value) { number_ = value; dirty_ = true; }
  bool value() const { return value_; }
  float number() const { return number_; }
 private:
  String key_;
  Preferences prefs_;
  bool value_ = false;
  float number_ = 0;
  bool dirty_ = false;
  uint32_t dirtyAt_ = 0;
};
