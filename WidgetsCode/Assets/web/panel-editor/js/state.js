/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Состояние проекта (sia-panel/2): страницы + общий слой виджетов
const CASE_ID = (new URLSearchParams(window.location.search || "").get("case") || "demo").trim();
export const STORAGE_KEY = "sia_panel_editor_v1:" + CASE_ID;
export const FORMAT = "sia-panel/2";

export const MODES = {
  tablet: { label: "Планшет", width: 1024, height: 700 },
  phone: { label: "Смартфон", width: 390, height: 844 },
  // Квадрат — настенная панель с экраном 480×480 (ESP32-S3 4"): раскладка своя,
  // потому что уменьшенная планшетная в квадрат не влезает.
  square: { label: "Квадрат 480", width: 480, height: 480 }
};

export const WIDGET_TYPES = {
  segclock_small: {
    name: "7 сег Часы (секунды маленькие)",
    dir: "widgets/segclock_small",
    defaultSize: { w: 340, h: 120 },
    defaultProps: { type: "segclock", format: "HH:MM:SS", seconds_small: true, blink: true, size: 150, color: "#ffd166" },
    schema: [
      { key: "format", label: "Формат", type: "text" },
      { key: "seconds_small", label: "Секунды мелкие", type: "boolean" },
      { key: "blink", label: "Мигают точки", type: "boolean" },
      { key: "size", label: "Размер цифры", type: "number", min: 24, max: 240, step: 1 },
      { key: "color", label: "Цвет цифр", type: "text" }
    ]
  },
  matrix_64x8: {
    name: "Матрица 64×8",
    dir: "widgets/matrix_64x8",
    defaultSize: { w: 720, h: 150 },
    defaultProps: { title: "ЧАСЫ NTP", bind: "", text: "--:--:--" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "bind", label: "Источник", type: "text" }
    ]
  },
  temperature_big: {
    name: "Температура (крупно)",
    dir: "widgets/temperature_big",
    defaultSize: { w: 200, h: 92 },
    defaultProps: { title: "ТЕМПЕРАТУРА", value: 24.5, unit: "°C", decimals: 1, warnHigh: 125, alarmHigh: 140, card: true },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 },
      { key: "warnHigh", label: "Порог предупреждения", type: "number", step: 1 },
      { key: "alarmHigh", label: "Порог аварии", type: "number", step: 1 },
      { key: "card", label: "Карточка", type: "boolean" }
    ]
  },
  status_lamp: {
    name: "Лампа состояния",
    dir: "widgets/status_lamp",
    defaultSize: { w: 170, h: 80 },
    defaultProps: { title: "Состояние", on: false, colorOn: "#34d399", colorOff: "#334155" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "on", label: "Включен", type: "boolean" },
      { key: "colorOn", label: "Цвет (вкл)", type: "text" },
      { key: "colorOff", label: "Цвет (выкл)", type: "text" }
    ]
  },
  value_meter: {
    name: "Шкала значения",
    dir: "widgets/value_meter",
    defaultSize: { w: 230, h: 96 },
    defaultProps: { title: "Давление", value: 42, unit: "%", min: 0, max: 100, decimals: 0 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  info_value: {
    name: "Инфо-значение",
    dir: "widgets/info_value",
    defaultSize: { w: 150, h: 70 },
    defaultProps: { label: "Параметр", value: "--", unit: "", hint: "", tone: "normal", padding: 6, paddingLeft: 6, sensitive: false },
    schema: [
      { key: "label", label: "Метка", type: "text" },
      { key: "value", label: "Значение", type: "text" },
      { key: "unit", label: "Единица", type: "text" },
      { key: "hint", label: "Подсказка", type: "text" },
      { key: "tone", label: "Тон", type: "select", options: [
        { value: "normal", label: "Обычный" },
        { value: "accent", label: "Акцент" },
        { value: "ok", label: "OK (зелёный)" },
        { value: "warn", label: "Предупреждение" },
        { value: "bad", label: "Ошибка" }
      ] },
      { key: "padding", label: "Внутр. отступ (px)", type: "number", min: 0, max: 20, step: 1 },
      { key: "paddingLeft", label: "Отступ слева (px)", type: "number", min: 0, max: 40, step: 1 },
      { key: "sensitive", label: "Скрывать в режиме скриншота", type: "boolean" }
    ]
  },
  json_view: {
    name: "JSON проекта",
    dir: "widgets/json_view",
    defaultSize: { w: 992, h: 520 },
    defaultProps: { title: "JSON проекта" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" }
    ]
  },  bench_panel: {
    name: "Стенд",
    dir: "widgets/bench_panel",
    defaultSize: { w: 992, h: 520 },
    defaultProps: { title: "Стенд" },
    schema: []
  },  programs_board: {
    name: "Программы и очередь",
    dir: "widgets/programs_board",
    defaultSize: { w: 992, h: 520 },
    defaultProps: { title: "Программы" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" }
    ]
  },  progress_bar: {
    name: "Прогресс",
    dir: "widgets/progress_bar",
    defaultSize: { w: 360, h: 86 },
    defaultProps: { title: "Прогресс", value: 0, max: 100, unit: "%", hint: "" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "unit", label: "Суффикс", type: "text" },
      { key: "hint", label: "Подсказка", type: "text" }
    ]
  },
  step_timeline: {
    name: "Шкала этапов",
    dir: "widgets/step_timeline",
    defaultSize: { w: 520, h: 76 },
    defaultProps: { steps: "Ожидание|Нагрев|Работа|Готово", active: "Ожидание", fault: false },
    schema: [
      { key: "steps", label: "Этапы (через |)", type: "text" },
      { key: "active", label: "Активный этап", type: "text" },
      { key: "fault", label: "Ошибка", type: "boolean" }
    ]
  },
  action_button: {
    name: "Кнопка действия",
    dir: "widgets/action_button",
    defaultSize: { w: 160, h: 46 },
    defaultProps: { label: "Кнопка", kind: "ghost", disabled: false, action: "", can: "" },
    schema: [
      { key: "label", label: "Надпись", type: "text" },
      { key: "kind", label: "Стиль", type: "select", options: [
        { value: "primary", label: "Основная (зелёная)" },
        { value: "danger", label: "Опасная (красная)" },
        { value: "ghost", label: "Обычная" }
      ] },
      { key: "action", label: "Команда HMI (start / stop / reset)", type: "text" },
      { key: "can", label: "Доступность (canStart / canStop / canReset)", type: "text" },
      { key: "disabled", label: "Отключена", type: "boolean" }
    ]
  },
  tab_menu: {
    name: "Меню (вкладки)",
    dir: "widgets/tab_menu",
    defaultSize: { w: 520, h: 44 },
    defaultProps: {},
    schema: []
  },
  settings_menu: {
    name: "Меню настроек (список)",
    dir: "widgets/settings_menu",
    defaultSize: { w: 220, h: 220 },
    defaultProps: { title: "Настройки" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" }
    ]
  },
  gauge_bar: {
    name: "Прибор-бар (шкала)",
    dir: "widgets/gauge_bar",
    defaultSize: { w: 320, h: 96 },
    defaultProps: { title: "Температура", value: 45, unit: "°C", min: 0, max: 100, decimals: 0, warn: 70, alarm: 90 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 },
      { key: "warn", label: "Порог предупреждения", type: "number", step: 1 },
      { key: "alarm", label: "Порог аварии", type: "number", step: 1 }
    ]
  },
  thermometer: {
    name: "Термометр (столбик)",
    dir: "widgets/thermometer",
    defaultSize: { w: 180, h: 220 },
    defaultProps: { title: "Температура", value: 22, unit: "°C", min: 0, max: 140, decimals: 1 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  pressure_dial: {
    name: "Манометр (циферблат 270°)",
    dir: "widgets/pressure_dial",
    defaultSize: { w: 280, h: 320 },
    defaultProps: { title: "Давление", value: 3.5, unit: "бар", min: 0, max: 10, warn: 6, alarm: 8, decimals: 1 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "warn", label: "Порог предупреждения", type: "number", step: 0.1 },
      { key: "alarm", label: "Порог аварии", type: "number", step: 0.1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  pressure_led: {
    name: "Манометр (цифровой LED)",
    dir: "widgets/pressure_led",
    defaultSize: { w: 320, h: 180 },
    defaultProps: { title: "Давление", value: 5.0, unit: "бар", min: 0, max: 10, lo: 2, warn: 8, alarm: 9, decimals: 1 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "lo", label: "Нижний порог", type: "number", step: 0.1 },
      { key: "warn", label: "Верх. предупреждение", type: "number", step: 0.1 },
      { key: "alarm", label: "Верх. авария", type: "number", step: 0.1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  pressure_arc: {
    name: "Манометр (дуга с зонами)",
    dir: "widgets/pressure_arc",
    defaultSize: { w: 280, h: 240 },
    defaultProps: { title: "Давление", value: 4.2, unit: "бар", min: 0, max: 10, warn: 6, alarm: 8.2, decimals: 1 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "warn", label: "Порог предупреждения", type: "number", step: 0.1 },
      { key: "alarm", label: "Порог аварии", type: "number", step: 0.1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  pressure_vacuum: {
    name: "Манометр (вакуум, 2 шкалы)",
    dir: "widgets/pressure_vacuum",
    defaultSize: { w: 280, h: 340 },
    defaultProps: { title: "Вакуум / Давление", value: 3.9, unit: "бар", unit2: "МПа", min: -1, max: 9, warnHigh: 7.5, decimals: 1 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "value", label: "Значение", type: "number", step: 0.1 },
      { key: "unit", label: "Единица (осн.)", type: "text" },
      { key: "unit2", label: "Единица (доп.)", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "warnHigh", label: "Верх. авария", type: "number", step: 0.1 },
      { key: "decimals", label: "Знаков после запятой", type: "number", min: 0, max: 3, step: 1 }
    ]
  },
  autoclave_settings: {
    name: "Автоклав: настройки",
    dir: "widgets/autoclave_settings",
    defaultSize: { w: 520, h: 360 },
    defaultProps: { title: "Настройки автоклава", targetTemp: 121, holdMinutes: 20, kp: 2.0, ki: 0.1, kd: 0.5, tempOffset: 0, wifiSsid: "", wifiMode: "STA", benchMode: false },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "targetTemp", label: "Целевая температура, °C", type: "number", step: 0.5 },
      { key: "holdMinutes", label: "Выдержка, мин", type: "number", step: 1 },
      { key: "kp", label: "Kp", type: "number", step: 0.1 },
      { key: "ki", label: "Ki", type: "number", step: 0.01 },
      { key: "kd", label: "Kd", type: "number", step: 0.1 },
      { key: "tempOffset", label: "Смещение датчика, °C", type: "number", step: 0.1 },
      { key: "wifiSsid", label: "WiFi SSID", type: "text" },
      { key: "wifiMode", label: "Режим WiFi", type: "select", options: [
        { value: "STA", label: "STA (клиент)" }, { value: "AP", label: "AP (точка доступа)" }
      ] },
      { key: "benchMode", label: "Стендовый режим", type: "boolean" }
    ]
  },
  hmi_list: {
    name: "Список HMI (программы / журнал)",
    dir: "widgets/hmi_list",
    defaultSize: { w: 520, h: 360 },
    defaultProps: { kind: "presets", limit: 0 },
    schema: [
      { key: "kind", label: "Содержимое", type: "select", options: [
        { value: "presets", label: "Программы" },
        { value: "events", label: "Журнал" }
      ] },
      { key: "limit", label: "Строк (0 — все)", type: "number", min: 0, max: 40, step: 1 }
    ]
  },
  hmi_table: {
    name: "Таблица HMI (журнал / очередь)",
    dir: "widgets/hmi_table",
    defaultSize: { w: 420, h: 240 },
    defaultProps: { title: "Журнал", source: "log", bind: "", columns: "time,level,text", limit: 5 },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "source", label: "Источник", type: "select", options: [
        { value: "log", label: "Журнал (log)" },
        { value: "queue", label: "Очередь запуска" },
        { value: "presets", label: "Программы/пресеты" },
        { value: "bind", label: "JSON по ключу (bind)" }
      ] },
      { key: "bind", label: "JSON-ключ (для source=bind)", type: "text" },
      { key: "columns", label: "Колонки через запятую", type: "text" },
      { key: "limit", label: "Строк (0 — все)", type: "number", min: 0, max: 40, step: 1 }
    ]
  },
  hmi_form: {
    name: "Форма HMI (настройки / WiFi / стенд)",    dir: "widgets/hmi_form",
    defaultSize: { w: 620, h: 480 },
    defaultProps: { section: "settings" },
    schema: [
      { key: "section", label: "Раздел", type: "select", options: [
        { value: "settings", label: "Настройки (ПИД, продувка, безопасность, стенд)" },
        { value: "wifi", label: "WiFi" }
      ] }
    ]
  },
  mode_selector: {
    name: "Выбор режима",
    dir: "widgets/mode_selector",
    defaultSize: { w: 360, h: 200 },
    defaultProps: { title: "РЕЖИМ", options: ["Режим 1", "Режим 2", "Режим 3"], value: 0, columns: 2, bind: "", action: "mode" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "options", label: "Варианты (через | или запятую)", type: "text" },
      { key: "columns", label: "Колонок", type: "number", min: 1, max: 4, step: 1 },
      { key: "bind", label: "Привязка значения", type: "text" },
      { key: "action", label: "Команда", type: "text" }
    ]
  },
  slider_control: {
    name: "Ползунок",
    dir: "widgets/slider_control",
    defaultSize: { w: 360, h: 80 },
    defaultProps: { title: "ЗНАЧЕНИЕ", value: 50, min: 0, max: 100, step: 1, unit: "%", bind: "", action: "value" },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "min", label: "Минимум", type: "number", step: 1 },
      { key: "max", label: "Максимум", type: "number", step: 1 },
      { key: "step", label: "Шаг", type: "number", step: 1 },
      { key: "unit", label: "Единица", type: "text" },
      { key: "bind", label: "Привязка значения", type: "text" },
      { key: "action", label: "Команда", type: "text" }
    ]
  },
  wifi_setup: {
    name: "Настройка Wi-Fi",
    dir: "widgets/wifi_setup",
    defaultSize: { w: 360, h: 300 },
    defaultProps: { title: "ДОМАШНЯЯ СЕТЬ", apName: "Elka-2027", buttonSave: "Сохранить", buttonForget: "Забыть сеть", sensitive: true },
    schema: [
      { key: "title", label: "Заголовок", type: "text" },
      { key: "apName", label: "Имя точки доступа", type: "text" },
      { key: "buttonSave", label: "Надпись «Сохранить»", type: "text" },
      { key: "buttonForget", label: "Надпись «Забыть»", type: "text" },
      { key: "sensitive", label: "Скрывать в режиме скриншота", type: "boolean" }
    ]
  }
};

export function deepClone(v) { return JSON.parse(JSON.stringify(v)); }
export function num(v, fb) { const n = Number(v); return Number.isFinite(n) ? n : fb; }

export function defaultPanel() {
  return {
    format: FORMAT,
    name: "Панель оператора",
    mode: "tablet",
    settings: { grid: true, snap: true, gridSize: 10, editMode: true, autoSave: true, header: { show: true, showClock: true, showStatus: true } },
    activePageId: "status",
    pageOrder: ["status"],
    pages: {
      status: { id: "status", name: "Состояние", widgets: [] }
    },
    sharedWidgets: [],
    selectedId: null
  };
}

function sanitizeWidget(w, i, used) {
  if (!w || typeof w !== "object") return null;
  const type = typeof w.type === "string" && w.type ? w.type : null;
  if (!type) return null;
  // Неизвестный тип не выбрасываем: иначе автосохранение «съедает» новые виджеты.
  const known = !!WIDGET_TYPES[type];
  const def = known ? WIDGET_TYPES[type] : { defaultProps: {}, defaultSize: { w: 200, h: 80 } };
  let id = (typeof w.id === "string" && w.id) ? w.id : (type + "_" + (i + 1));
  let suffix = 1;
  while (used.has(id)) { id = type + "_" + (i + 1) + "_" + (suffix++); }
  used.add(id);
  const props = Object.assign({}, deepClone(def.defaultProps), w.props || {});
  const defSize = def.defaultSize;
  const lt = (w.layout && w.layout.tablet) ? w.layout.tablet : { x: 20 + i * 10, y: 20 + i * 10, w: defSize.w, h: defSize.h };
  const lp = (w.layout && w.layout.phone) ? w.layout.phone : { x: 12, y: 12 + i * 10, w: Math.min(defSize.w, 366), h: defSize.h };
  const normalized = {
    tablet: { x: num(lt.x, 20), y: num(lt.y, 20), w: Math.max(40, num(lt.w, defSize.w)), h: Math.max(30, num(lt.h, defSize.h)) },
    phone: { x: num(lp.x, 12), y: num(lp.y, 12), w: Math.max(40, num(lp.w, Math.min(defSize.w, 366))), h: Math.max(30, num(lp.h, defSize.h)) }
  };
  // Квадратную раскладку не выдумываем: она появляется только у панели, которую
  // действительно открывали на квадратном экране, иначе в чужой panel.json поехали бы лишние поля.
  if (w.layout && w.layout.square) {
    const ls = w.layout.square;
    normalized.square = { x: num(ls.x, 10), y: num(ls.y, 10), w: Math.max(40, num(ls.w, defSize.w)), h: Math.max(30, num(ls.h, defSize.h)) };
  }
  return {
    id, type, props,
    layout: normalized
  };
}

function sanitizeWidgetList(list, used) {
  const out = [];
  (Array.isArray(list) ? list : []).forEach((w, i) => {
    const sw = sanitizeWidget(w, i, used);
    if (sw) out.push(sw);
  });
  return out;
}

function visibleIn(pl) {
  const shared = Array.isArray(pl.sharedWidgets) ? pl.sharedWidgets : [];
  const page = pl.pages && pl.activePageId ? pl.pages[pl.activePageId] : null;
  return shared.concat(page && Array.isArray(page.widgets) ? page.widgets : []);
}

function normalizeHeader(input) {
  const h = Object.assign({ show: true, showClock: true, showStatus: true }, input || {});
  h.show = h.show !== false;
  h.showClock = h.showClock !== false;
  h.showStatus = h.showStatus !== false;
  return h;
}

function normalizeSettings(input, base) {
  const s = Object.assign({}, base.settings, input || {});
  s.header = normalizeHeader(s.header);
  const gs = Number(s.gridSize);
  s.gridSize = (Number.isFinite(gs) && gs >= 2) ? Math.min(100, Math.round(gs)) : 10;
  s.grid = !!s.grid;
  s.snap = !!s.snap;
  s.editMode = s.editMode !== false;
  s.autoSave = s.autoSave !== false;
  return s;
}

export function sanitizePanel(data) {
  const base = defaultPanel();
  if (!data || typeof data !== "object") return base;

  const p = {
    format: FORMAT,
    name: typeof data.name === "string" ? data.name : base.name,
    mode: (data.mode === "phone" || data.mode === "tablet" || data.mode === "square") ? data.mode : "tablet",
    settings: normalizeSettings(data.settings, base),
    activePageId: typeof data.activePageId === "string" ? data.activePageId : "",
    pageOrder: [],
    pages: {},
    sharedWidgets: [],
    selectedId: typeof data.selectedId === "string" ? data.selectedId : null
  };

  const used = new Set();
  p.sharedWidgets = sanitizeWidgetList(data.sharedWidgets, used);

  const pagesIn = (data.pages && typeof data.pages === "object" && !Array.isArray(data.pages)) ? data.pages : null;
  if (pagesIn) {
    const order = Array.isArray(data.pageOrder) ? data.pageOrder.slice() : Object.keys(pagesIn);
    order.forEach((key, idx) => {
      const raw = pagesIn[key];
      if (!raw || typeof raw !== "object") return;
      const id = (typeof raw.id === "string" && raw.id) ? raw.id : String(key || ("page_" + (idx + 1)));
      if (!id || p.pages[id]) return;
      const name = (typeof raw.name === "string" && raw.name) ? raw.name : ("Страница " + (idx + 1));
      p.pages[id] = { id: id, name: name, widgets: sanitizeWidgetList(raw.widgets, used) };
      p.pageOrder.push(id);
    });
  }

  // Совместимость со старыми файлами: плоский список widgets -> первая страница
  if (!p.pageOrder.length && Array.isArray(data.widgets)) {
    const legacyId = "main";
    p.pages[legacyId] = { id: legacyId, name: "Основная", widgets: sanitizeWidgetList(data.widgets, used) };
    p.pageOrder.push(legacyId);
  }

  if (!p.pageOrder.length) {
    const fallback = base;
    fallback.name = p.name;
    fallback.mode = p.mode;
    fallback.settings = p.settings;
    return fallback;
  }

  if (!p.pages[p.activePageId]) p.activePageId = p.pageOrder[0];
  if (p.selectedId && !visibleIn(p).some(w => w.id === p.selectedId)) p.selectedId = null;
  return p;
}

export function loadPanel() {
  try {
    const saved = JSON.parse(localStorage.getItem(STORAGE_KEY));
    if (saved && (saved.pages || Array.isArray(saved.widgets))) return sanitizePanel(saved);
  } catch (e) {}
  return defaultPanel();
}

export let panel = loadPanel();
export let idCounter = 1;

let remoteSaver = null;
export function setRemoteSaver(fn) { remoteSaver = typeof fn === "function" ? fn : null; }

export function setPanel(next) { panel = next; }
export function setIdCounter(v) { idCounter = v; }

export function getPages() {
  if (!panel.pageOrder || !panel.pages) return [];
  return panel.pageOrder.map(id => panel.pages[id]).filter(Boolean);
}
export function getPage(id) { return (panel.pages && panel.pages[id]) || null; }
export function getActivePage() { return getPage(panel.activePageId) || getPages()[0] || null; }
export function getSharedWidgets() {
  if (!Array.isArray(panel.sharedWidgets)) panel.sharedWidgets = [];
  return panel.sharedWidgets;
}
export function getCurrentWidgets() {
  const active = getActivePage();
  return getSharedWidgets().concat(active && Array.isArray(active.widgets) ? active.widgets : []);
}
export function countAllWidgets() {
  let n = getSharedWidgets().length;
  getPages().forEach(pg => { n += (pg.widgets || []).length; });
  return n;
}
export function switchActivePage(id) {
  if (!getPage(id) || panel.activePageId === id) return false;
  panel.activePageId = id;
  return true;
}

let pageCounter = 1;
export function addPage(name) {
  let id = "page_" + (pageCounter++);
  while (getPage(id)) id = "page_" + (pageCounter++);
  const pg = { id: id, name: (name || ("Страница " + (getPages().length + 1))), widgets: [] };
  if (!panel.pages) panel.pages = {};
  if (!Array.isArray(panel.pageOrder)) panel.pageOrder = [];
  panel.pages[id] = pg;
  panel.pageOrder.push(id);
  return pg;
}
export function renamePage(id, name) {
  const pg = getPage(id);
  if (!pg || !name) return false;
  pg.name = name;
  return true;
}
export function deletePage(id) {
  if (getPages().length <= 1 || !getPage(id)) return false;
  delete panel.pages[id];
  panel.pageOrder = panel.pageOrder.filter(pid => pid !== id);
  if (panel.activePageId === id) panel.activePageId = panel.pageOrder[0];
  return true;
}

export function syncNavMenuItems() {
  // Меню вкладок строит пункты само из pages[] (runtime/device), а не из строки
  // props.items. Старую ручную строку вычищаем, чтобы не было двух источников.
  function patchList(list) {
    (list || []).forEach(w => {
      if (w.type !== "tab_menu" && w.type !== "settings_menu") return;
      w.props = w.props || {};
      delete w.props.items;
      delete w.props.active;
    });
  }
  patchList(getSharedWidgets());
  getPages().forEach(pg => patchList(pg.widgets));
}

export function getWidget(id) { return getCurrentWidgets().find(w => w.id === id) || null; }
export function findWidgetEverywhere(id) {
  const shared = getSharedWidgets();
  let idx = shared.findIndex(w => w.id === id);
  if (idx !== -1) return { widget: shared[idx], list: shared, kind: "shared", pageId: null, index: idx };
  const pages = getPages();
  for (let pi = 0; pi < pages.length; pi++) {
    const pg = pages[pi];
    idx = (pg.widgets || []).findIndex(w => w.id === id);
    if (idx !== -1) return { widget: pg.widgets[idx], list: pg.widgets, kind: "page", pageId: pg.id, index: idx };
  }
  return null;
}
export function getSelected() { return getWidget(panel.selectedId); }
export function getLayout(w) {
  // Раскладка под текущий режим; если её ещё нет — ближайшая из имеющихся,
  // чтобы панель, собранная под планшет, открывалась и в квадрате без пустого холста.
  if (!w || !w.layout) return { x: 10, y: 10, w: 200, h: 80 };
  return w.layout[panel.mode] || w.layout.tablet || w.layout.phone || w.layout.square || { x: 10, y: 10, w: 200, h: 80 };
}

/// Раскладка для текущего режима: если её нет, кладём копию ближайшей и вписываем в экран.
export function ensureModeLayout(w) {
  const m = MODES[panel.mode];
  if (!w || !w.layout || !m || w.layout[panel.mode]) return;
  const src = w.layout.tablet || w.layout.phone || w.layout.square || { x: 10, y: 10, w: 200, h: 80 };
  const width = Math.max(40, Math.min(num(src.w, 200), m.width - 20));
  const height = Math.max(30, Math.min(num(src.h, 80), m.height - 20));
  w.layout[panel.mode] = {
    x: Math.min(Math.max(0, num(src.x, 10)), Math.max(0, m.width - width - 10)),
    y: Math.min(Math.max(0, num(src.y, 10)), Math.max(0, m.height - height - 10)),
    w: width,
    h: height
  };
}

export function isPinned(id) {
  const loc = findWidgetEverywhere(id);
  return !!(loc && loc.kind === "shared");
}
export function setPinned(id, pinned) {
  const loc = findWidgetEverywhere(id);
  if (!loc) return null;
  if (pinned && loc.kind === "page") {
    loc.list.splice(loc.index, 1);
    getSharedWidgets().push(loc.widget);
    return "shared";
  }
  if (!pinned && loc.kind === "shared") {
    loc.list.splice(loc.index, 1);
    const pg = getActivePage();
    if (!pg) return null;
    if (!Array.isArray(pg.widgets)) pg.widgets = [];
    pg.widgets.push(loc.widget);
    return "page";
  }
  return loc.kind;
}

export function serializePanel() {
  const out = deepClone(panel);
  out.format = FORMAT;
  out.widgets = deepClone(getCurrentWidgets()); // совместимость со старыми читателями
  return out;
}

export function savePanel(force = false) {
  if (!force && panel.settings && panel.settings.autoSave === false) return;
  const data = serializePanel();
  try { localStorage.setItem(STORAGE_KEY, JSON.stringify(data)); } catch (e) {}
  if (remoteSaver) remoteSaver(data, !!force);
}

export function ensureValidSettings() {
  panel.settings = panel.settings || {};
  if (typeof panel.settings.grid !== "boolean") panel.settings.grid = true;
  if (typeof panel.settings.snap !== "boolean") panel.settings.snap = true;
  if (typeof panel.settings.editMode !== "boolean") panel.settings.editMode = true;
  if (typeof panel.settings.autoSave !== "boolean") panel.settings.autoSave = true;
  panel.settings.gridSize = Math.max(2, Math.min(100, Math.round(num(panel.settings.gridSize, 10))));
  if (!panel.pages || typeof panel.pages !== "object" || !Array.isArray(panel.pageOrder) || !panel.pageOrder.length) {
    const base = defaultPanel();
    panel.pages = base.pages;
    panel.pageOrder = base.pageOrder;
    panel.sharedWidgets = base.sharedWidgets;
    panel.activePageId = base.activePageId;
  }
  if (!getPage(panel.activePageId)) panel.activePageId = panel.pageOrder[0];
}

export function genId(type) {
  let n = idCounter + 1;
  idCounter = n;
  const used = new Set();
  getSharedWidgets().forEach(w => used.add(w.id));
  getPages().forEach(pg => (pg.widgets || []).forEach(w => used.add(w.id)));
  let id = type + "_" + n;
  while (used.has(id)) { n++; idCounter = n; id = type + "_" + n; }
  return id;
}

export function downloadPanel() {
  savePanel(true);
  const data = JSON.stringify(serializePanel(), null, 2);
  const blob = new Blob([data], { type: "application/json" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  const safeName = (panel.name || "operator-panel").replace(/[^\w\u0400-\u04FF-]+/g, "_");
  a.href = url;
  a.download = safeName + ".json";
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
