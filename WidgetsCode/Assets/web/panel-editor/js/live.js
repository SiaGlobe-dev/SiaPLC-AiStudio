/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Живой режим панели: данные HMI-симулятора SiaPLC-AiStudio и команды оператора.
// Редактор — проектирование; выключили «Режим редактирования» — панель живая,
// как старый HMI. Данные и команды идут через /hmi/api/* (тот же симулятор).
import { getCurrentWidgets, panel } from "./state.js";
import { frameMap } from "./canvas.js";
import { isEditMode } from "./runtime.js";

const CASE_ID = new URLSearchParams(window.location.search || "").get("case") || "";
const CASE_QUERY = CASE_ID ? "?case=" + encodeURIComponent(CASE_ID) : "";
const STATE_URL = "/hmi/api/state" + CASE_QUERY;
const UI_URL = "/hmi/operator.json" + CASE_QUERY;
const COMMAND_URL = "/hmi/api/command" + CASE_QUERY;

// Режим «Плата»: тумблер в тулбаре + IP. Превью читает реальное состояние ESP
// через прокси студии и шлёт команды на плату — первая страница совпадает.
function boardHost() {
  const settings = (panel && panel.settings) || {};
  if (settings.useBoardIp !== true) return "";
  return String(settings.boardIp || "").trim();
}

function useBoardData() {
  return boardHost().length > 0;
}

function boardUrl(kind) {
  return "/api/board/" + kind + "?host=" + encodeURIComponent(boardHost());
}

let ui = null;
let state = null;
let timer = null;
let busy = false;

function val(key) {
  return state && state.values ? state.values[key] : undefined;
}

// Реальный IP платы для предпросмотра: симулятор отдаёт demo-DHCP.
// Тумблер «IP платы» в редакторе подменяет ip/wifiText в живом состоянии.
function applyBoardIpOverride() {
  if (!state || !state.values || useBoardData()) return;
  const settings = (panel && panel.settings) || {};
  const ip = String(settings.boardIp || "").trim();
  if (settings.useBoardIp !== true || ip.length === 0) return;
  state.values.ip = ip;
  state.values.wifiText = "STA · " + ip;
  state.values.wifiStatus = "STA";
  state.values.wifi = true;
  state.values.wifiTone = "ok";
}

function tone(value) {
  return value === "ok" || value === "warn" || value === "bad" ? value : "normal";
}

function fmtTime(seconds) {
  const total = Math.max(0, Math.round(Number(seconds) || 0));
  const m = Math.floor(total / 60);
  const s = total % 60;
  return (m < 10 ? "0" : "") + m + ":" + (s < 10 ? "0" : "") + s;
}

function fmtNum(value) {
  if (value == null || value === "") return "—";
  const number = Number(value);
  if (!Number.isFinite(number)) return String(value);
  return Math.abs(number % 1) < 0.000001 ? String(Math.round(number)) : String(number);
}

const lastSent = new Map();

// Перезагрузка iframe виджета сбрасывает дедупликацию: первый пакет мог уйти
// до готовности документа и потеряться, виджет оставался с демо-данными.
window.addEventListener("sia-frame-loaded", (event) => {
  const id = event && event.detail ? event.detail.id : "";
  if (id) lastSent.delete(id);
});

function send(w, values) {
  const frame = frameMap.get(w.id);
  if (!frame || !frame.contentWindow) return;
  // Дедупликация: без неё виджеты (tab_menu и др.) перерисовывают DOM
  // каждый секундный опрос, и около кнопок видна пульсация.
  let payload = null;
  try { payload = JSON.stringify(values); } catch (error) { payload = null; }
  if (payload !== null && lastSent.get(w.id) === payload) return;
  lastSent.set(w.id, payload);
  frame.contentWindow.postMessage({ source: "sia-scene", type: "values", values }, "*");
}

/** Данные HMI для виджета-списка. */
function listValues(w) {
  const embeddedPresets = (ui && ui.presets && ui.presets.items) || [];
  const presets = state && state.presets && state.presets.length ? state.presets : embeddedPresets;
  return {
    kind: w.props.kind || "presets",
    presets: presets,
    log: state.log || [],
    canStop: !!(state.values && state.values.canStop),
    limit: w.props.limit == null ? 0 : Number(w.props.limit)
  };
}

/** Данные HMI для виджета-формы (настройки, WiFi, стенд). */
function formValues(w) {
  return {
    section: w.props.section || "settings",
    ui: ui,
    settings: state.settings || {},
    bench: state.bench || {},
    values: state.values || {}
  };
}

/** Живые значения для обычного виджета по props.bind / props.can. */
function liveProps(w) {
  const p = Object.assign({}, w.props || {});
  const bind = String(p.bind || "");

  if (w.type === "action_button") {
    if (p.can) {
      const can = val(p.can);
      if (can !== undefined && can !== null) p.disabled = !can;
    }
    return p;
  }

  if (w.type === "status_lamp") {
    if (bind) p.on = !!val(bind);
    return p;
  }

  if (w.type === "matrix_64x8") {
    const value = bind ? val(bind) : undefined;
    p.text = value == null ? (p.text || "--:--:--") : String(value);
    return p;
  }

  if (w.type === "step_timeline") {
    if (val("stageText")) p.active = val("stageText");
    p.fault = !!val("fault");
    return p;
  }

  if (w.type === "progress_bar") {
    if (val("progress") != null) p.value = val("progress");
    if (val("hint")) p.hint = val("hint");
    return p;
  }

  if (!bind) return p;

  const value = val(bind);
  switch (String(p.format || "")) {
    case "time":
      p.value = value == null ? "--:--" : fmtTime(value);
      break;
    case "bool":
      p.on = !!value;
      break;
    case "num":
      p.value = fmtNum(value);
      break;
    default:
      p.value = value == null ? "—" : String(value);
      break;
  }

  if (p.bindHint && val(p.bindHint) != null) p.hint = String(val(p.bindHint));
  if (p.bindTone && val(p.bindTone)) p.tone = tone(val(p.bindTone));

  if (bind === "programName") {
    p.hint = fmtNum(val("programTemp")) + " °C · " + fmtTime(val("programDuration"));
  } else if (bind === "sensorText") {
    p.hint = fmtNum(val("temperature")) + " °C";
  } else if (bind === "wifiText") {
    p.hint = val("ip") || p.hint;
  }

  return p;
}

/** Данные HMI для виджета-таблицы (массив объектов). */
function tableValues(w) {
  const p = w.props || {};
  const source = String(p.source || "bind");
  let rows = [];
  const embeddedPresets = (ui && ui.presets && ui.presets.items) || [];
  if (source === "presets") {
    rows = state && state.presets && state.presets.length ? state.presets : embeddedPresets;
  } else if (source === "queue") {
    rows = state && state.queue && state.queue.length
      ? state.queue
      : embeddedPresets.map((item, index) => Object.assign({ position: index + 1 }, item));
  } else if (source === "log") {
    rows = state && state.log ? state.log : [];
  } else if (p.bind) {
    const current = val(p.bind);
    if (Array.isArray(current)) {
      rows = current;
    } else if (typeof current === "string" && current.length > 0) {
      try {
        const parsed = JSON.parse(current);
        if (Array.isArray(parsed)) rows = parsed;
      } catch (error) {
        rows = [];
      }
    }
  }
  return {
    title: p.title || "",
    columns: p.columns || "",
    limit: p.limit == null ? 0 : Number(p.limit),
    rows
  };
}

function updateChrome() {
  const link = document.getElementById("linkText");
  const hint = document.getElementById("hintBar");
  const bench = document.getElementById("benchBadge");
  const dev = document.querySelector(".brand-dev");

  if (isEditMode()) {
    if (link) link.textContent = "редактор";
    if (hint) hint.textContent = "Режим редактирования: добавляйте виджеты сверху, настраивайте справа.";
    if (bench) bench.hidden = true;
  } else {
    const fault = !!val("fault");
    const running = !!val("canStop");
    if (link) {
      link.textContent = useBoardData()
        ? (fault ? "связь: плата · авария" : "связь: плата")
        : (fault ? "связь: авария" : running ? "связь: цикл" : "связь: демо");
    }
    if (hint) hint.textContent = val("hint") || "Панель оператора: данные HMI-сервера.";
    if (bench) bench.hidden = !(state && state.bench && state.bench.enabled);
  }

  if (dev && ui && ui.device) dev.textContent = ui.device;
}

function apply() {
  if (!state) return;
  const editing = isEditMode();
  getCurrentWidgets().forEach((w) => {
    if (w.type === "hmi_list") {
      send(w, listValues(w));
      return;
    }

    if (w.type === "hmi_form") {
      send(w, formValues(w));
      return;
    }

    if (w.type === "hmi_table") {
      send(w, tableValues(w));
      return;
    }

    send(w, editing ? w.props : liveProps(w));
  });
  updateChrome();
}

export function refreshLive() {
  if (useBoardData()) { poll(); return; }
  applyBoardIpOverride();
  apply();
}

async function poll() {
  if (busy) return;
  busy = true;
  try {
    const url = useBoardData()
      ? boardUrl("state") + "&t=" + Date.now()
      : STATE_URL + (STATE_URL.includes("?") ? "&" : "?") + "t=" + Date.now();
    const response = await fetch(url, { cache: "no-store" });
    if (response.ok) {
      state = await response.json();
      applyBoardIpOverride();
      apply();
    }
  } catch (e) {
    // HMI-сервер ещё поднимается или плата недоступна — панель остаётся в редакторе.
  } finally {
    busy = false;
  }
}

export async function startLive() {
  if (!CASE_ID) {
    // Демо-папка без ?case=: проекта нет, HMI-симулятор опрашивать нечего.
    // Раньше отсюда уходил /hmi/api/state без case и получал 503 каждую секунду.
    return;
  }
  if (timer) return;
  try {
    const response = await fetch(UI_URL, { cache: "no-store" });
    if (response.ok) ui = await response.json();
  } catch (e) {
    ui = null;
  }
  await poll();
  timer = setInterval(poll, 1000);
}

function sendCommand(message) {
  const action = String(message.action || "").trim();
  if (!action) return;
  const payload = message.payload && typeof message.payload === "object" ? message.payload : {};
  const body = Object.assign({ action }, payload);
  const url = useBoardData() ? boardUrl("command") : COMMAND_URL;
  fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body)
  })
    .then((response) => response.json())
    .then((answer) => {
      if (answer && answer.ok) {
        if (answer.state) {
          state = answer.state;
          apply();
        } else {
          poll();
        }
      } else if (answer && answer.error) {
        const hint = document.getElementById("hintBar");
        if (hint) hint.textContent = answer.error;
      }
    })
    .catch(() => {});
}

window.addEventListener("message", (event) => {
  const message = event.data;
  if (!message || message.source !== "sia-widget") return;
  if (message.type !== "action" || isEditMode()) return;
  sendCommand(message);
});
