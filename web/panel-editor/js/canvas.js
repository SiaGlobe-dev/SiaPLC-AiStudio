/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Холст: отрисовка виджетов активной страницы + общего слоя, сетка, перемещение/своп
import {
  panel, MODES, WIDGET_TYPES, deepClone, savePanel,
  getWidget, findWidgetEverywhere, getLayout, genId, ensureValidSettings, ensureModeLayout,
  getActivePage, getCurrentWidgets, getSharedWidgets
} from "./state.js";
import { isEditMode, sendValuesToWidget, snapValue } from "./runtime.js";
import { selection, getEffectiveSelection, updateSelectionUI, setSelection, setupMarquee, attachDragHandlers } from "./selection.js";

export const frameMap = new Map();
export const boxMap = new Map();
export const badgeMap = new Map();

let canvasEl, deviceEl, stageEl, centerEl, paletteEl, gridToggle, snapToggle, gridStepInput, editModeToggle;
let ro = null;

export function initCanvas(dom) {
  canvasEl = dom.canvas;
  deviceEl = dom.device;
  stageEl = dom.stage || document.getElementById("device-stage");
  centerEl = dom.center || document.querySelector("main.center") || (stageEl ? stageEl.parentElement : deviceEl.parentElement);
  paletteEl = dom.paletteEl;
  gridToggle = dom.gridToggle;
  snapToggle = dom.snapToggle;
  gridStepInput = dom.gridStepInput;
  editModeToggle = dom.editModeToggle;

  selection.boxMap = boxMap;
  selection.updateBoxPosition = updateBoxPosition;
  selection.renderInspector = () => { if (dom.renderInspector) dom.renderInspector(); };
  selection.syncInspectorGeometry = (w) => { if (dom.syncInspectorGeometry) dom.syncInspectorGeometry(w); };

  setupMarquee(canvasEl);

  if (centerEl && typeof ResizeObserver !== "undefined") {
    ro = new ResizeObserver(() => fitDeviceToViewport());
    ro.observe(centerEl);
  }
  window.addEventListener("resize", fitDeviceToViewport);
}

function applyHeaderSettings() {
  const h = (panel.settings && panel.settings.header) || { show: true, showClock: true, showStatus: true };
  const header = document.querySelector("#device > .hmi-header") || document.querySelector(".hmi-header");
  if (header) header.style.display = h.show === false ? "none" : "";
  const canvasNode = document.getElementById("canvas");
  if (canvasNode) canvasNode.style.top = h.show === false ? "0px" : "";
  const clock = document.querySelector("#device .clock-wrap") || document.querySelector(".clock-wrap");
  if (clock) clock.style.display = h.showClock === false ? "none" : "";
  const chip = document.getElementById("linkChip");
  if (chip) chip.style.display = h.showStatus === false ? "none" : "";
  const bench = document.getElementById("benchBadge");
  if (bench) bench.style.display = h.showStatus === false ? "none" : "";
}

export function applySettingsUI() {
  ensureValidSettings();
  const step = panel.settings.gridSize;
  canvasEl.classList.toggle("show-grid", !!panel.settings.grid);
  canvasEl.style.backgroundSize = step + "px " + step + "px";
  canvasEl.classList.toggle("edit-mode", isEditMode());
  if (editModeToggle) editModeToggle.checked = isEditMode();
  if (gridToggle) gridToggle.checked = !!panel.settings.grid;
  if (snapToggle) snapToggle.checked = !!panel.settings.snap;
  if (gridStepInput && document.activeElement !== gridStepInput) gridStepInput.value = String(step);
  document.getElementById("mode-tablet").classList.toggle("active", panel.mode === "tablet");
  document.getElementById("mode-phone").classList.toggle("active", panel.mode === "phone");
  // Кнопки «Квадрат» может не быть в старой странице редактора — не падаем.
  const squareBtn = document.getElementById("mode-square");
  if (squareBtn) squareBtn.classList.toggle("active", panel.mode === "square");
  document.getElementById("panelName").textContent = panel.name || "Панель оператора";
  applyHeaderSettings();
  const autoSaveEl = document.getElementById("autosave-toggle");
  if (autoSaveEl) autoSaveEl.checked = panel.settings.autoSave !== false;
  const clearBtn = document.getElementById("btn-clear");
  if (clearBtn) clearBtn.disabled = !isEditMode();
  Array.from(paletteEl.querySelectorAll("button.palette-item")).forEach((b) => { b.disabled = !isEditMode(); });
}

export function fitDeviceToViewport() {
  if (!deviceEl) return;
  const m = MODES[panel.mode];
  const dw = parseFloat(deviceEl.style.width) || m.width;
  const dh = parseFloat(deviceEl.style.height) || m.height;
  const fit = panel.mode !== "phone";

  // В режиме планшета холст подгоняется по размеру области — отключаем прокрутку,
  // чтобы появление/исчезновение скроллбаров не создавало цикл пересчёта масштаба.
  if (centerEl) centerEl.style.overflow = fit ? "hidden" : "auto";

  let scale = 1;
  if (fit && centerEl) {
    const cs = window.getComputedStyle(centerEl);
    const padX = (parseFloat(cs.paddingLeft) || 0) + (parseFloat(cs.paddingRight) || 0);
    const padY = (parseFloat(cs.paddingTop) || 0) + (parseFloat(cs.paddingBottom) || 0);
    const availW = Math.max(0, centerEl.clientWidth - padX - 8);
    const availH = Math.max(0, centerEl.clientHeight - padY - 8);
    if (dw > 0 && dh > 0 && availW > 0 && availH > 0) {
      scale = Math.min(1, availW / dw, availH / dh);
    }
  }

  const newTransform = scale < 0.999 ? "scale(" + scale + ")" : "";
  const newW = Math.round(dw * scale) + "px";
  const newH = Math.round(dh * scale) + "px";
  if (deviceEl.style.transform === newTransform && stageEl && stageEl.style.width === newW && stageEl.style.height === newH) return;

  deviceEl.style.transform = newTransform;
  if (stageEl) {
    stageEl.style.width = newW;
    stageEl.style.height = newH;
  }
}

export function applyDeviceMode() {
  const m = MODES[panel.mode];
  deviceEl.style.width = m.width + "px";
  deviceEl.style.height = m.height + "px";
  applySettingsUI();
  fitDeviceToViewport();
}

export function updateBoxPosition(w) {
  const box = boxMap.get(w.id);
  const badge = badgeMap.get(w.id);
  const l = getLayout(w);
  if (box) {
    box.style.left = l.x + "px";
    box.style.top = l.y + "px";
    box.style.width = l.w + "px";
    box.style.height = l.h + "px";
  }
  if (badge) badge.textContent = "x:" + l.x + " y:" + l.y;
}

function mountWidget(w) {
  const typeDef = WIDGET_TYPES[w.type];
  if (!typeDef) return;
  const l = getLayout(w);
  const box = document.createElement("div");
  box.className = "widget-box";
  box.dataset.id = w.id;
  box.style.left = l.x + "px";
  box.style.top = l.y + "px";
  box.style.width = l.w + "px";
  box.style.height = l.h + "px";

  const params = new URLSearchParams();
  Object.keys(w.props || {}).forEach((k) => {
    const v = w.props[k];
    if (v === undefined || v === null) return;
    params.set(k, typeof v === "boolean" ? (v ? "1" : "0") : String(v));
  });

  const iframe = document.createElement("iframe");
  iframe.setAttribute("allowtransparency", "true");
  iframe.title = w.id;
  // src ставим после frameMap.set и обработчика load: иначе локальный кадр
  // успевает загрузиться раньше, чем появится регистрация, и первое сообщение
  // со значениями (пункты tab_menu, активная страница) теряется.
  iframe.addEventListener("load", () => {
    sendValuesToWidget(w, frameMap);
    // Сообщаем live.js: кадр перезагрузился, дедупликацию первого пакета
    // надо сбросить, иначе виджет остаётся с демо-значениями до смены данных.
    try {
      window.dispatchEvent(new CustomEvent("sia-frame-loaded", { detail: { id: w.id } }));
    } catch (e) {}
  });

  const shield = document.createElement("div");
  shield.className = "drag-shield";
  shield.title = "Перетащите для перемещения (группой, если выделено несколько).";

  const badge = document.createElement("div");
  badge.className = "coords-badge";
  badge.textContent = "x:" + l.x + " y:" + l.y;

  const handleSE = document.createElement("div");
  handleSE.className = "resize-handle se";
  handleSE.title = "Изменить размер";

  box.append(iframe, shield, badge, handleSE);
  canvasEl.appendChild(box);
  frameMap.set(w.id, iframe);
  boxMap.set(w.id, box);
  badgeMap.set(w.id, badge);
  iframe.src = typeDef.dir + "/widget.html?" + params.toString();
  // Первое сообщение сразу после монтирования; load-обработчик повторит его,
  // когда документ кадра будет готов.
  sendValuesToWidget(w, frameMap);

  attachDragHandlers(w, { box, shield });
  attachResizeHandler(w, box, handleSE);
}

function unmountWidget(id) {
  const box = boxMap.get(id);
  if (box && box.parentNode) box.parentNode.removeChild(box);
  frameMap.delete(id); boxMap.delete(id); badgeMap.delete(id);
}

function attachResizeHandler(w, box, handle) {
  let resizing = false, startX = 0, startY = 0, start = null;

  function onMove(e) {
    if (!resizing || !start) return;
    const scale = (canvasEl && canvasEl.clientWidth) ? (canvasEl.getBoundingClientRect().width / canvasEl.clientWidth) : 1;
    const dx = (e.clientX - startX) / scale;
    const dy = (e.clientY - startY) / scale;
    let right = start.x + start.w + dx;
    let bottom = start.y + start.h + dy;
    if (panel.settings.snap) {
      right = snapValue(right);
      bottom = snapValue(bottom);
    }
    let nw = right - start.x;
    let nh = bottom - start.y;
    const canvasW = canvasEl ? canvasEl.clientWidth : MODES[panel.mode].width;
    const canvasH = canvasEl ? canvasEl.clientHeight : MODES[panel.mode].height;
    const maxW = Math.max(40, canvasW - start.x);
    const maxH = Math.max(30, canvasH - start.y);
    nw = Math.max(40, Math.min(maxW, nw));
    nh = Math.max(30, Math.min(maxH, nh));
    const l = getLayout(w);
    l.w = Math.round(nw);
    l.h = Math.round(nh);
    updateBoxPosition(w);
    if (selection.syncInspectorGeometry) selection.syncInspectorGeometry(w);
  }

  function finish(e) {
    if (!resizing) return;
    resizing = false;
    start = null;
    box.classList.remove("resizing");
    try { handle.releasePointerCapture(e.pointerId); } catch (_) {}
    window.removeEventListener("pointermove", onMove);
    window.removeEventListener("pointerup", finish);
    window.removeEventListener("pointercancel", finish);
    savePanel();
  }

  handle.addEventListener("pointerdown", (e) => {
    if (e.button !== 0) return;
    if (!isEditMode()) return;
    const effective = getEffectiveSelection();
    if (effective.length !== 1 || effective[0] !== w.id) return;
    e.preventDefault();
    e.stopPropagation();
    resizing = true;
    startX = e.clientX; startY = e.clientY;
    const l = getLayout(w);
    start = { x: l.x, y: l.y, w: l.w, h: l.h };
    box.classList.add("resizing");
    try { handle.setPointerCapture(e.pointerId); } catch (_) {}
    window.addEventListener("pointermove", onMove);
    window.addEventListener("pointerup", finish);
    window.addEventListener("pointercancel", finish);
  });

  handle.addEventListener("click", (e) => { e.stopPropagation(); });
}

export function renderAllWidgets() {
  const marquee = canvasEl.querySelector(".selection-marquee");
  canvasEl.innerHTML = "";
  if (marquee) canvasEl.appendChild(marquee);
  frameMap.clear(); boxMap.clear(); badgeMap.clear();
  // сначала общий слой, затем виджеты активной страницы
  getCurrentWidgets().forEach(mountWidget);
  updateSelectionUI();
}

export function applyModeChange() {
  applyDeviceMode();
  // У панели, собранной под другой экран, раскладки для этого режима может не быть:
  // заводим её копией ближайшей, иначе виджеты прыгают в левый верхний угол.
  getCurrentWidgets().forEach((w) => { ensureModeLayout(w); updateBoxPosition(w); });
  if (selection.syncInspectorGeometry) {
    const sel = getWidget(panel.selectedId);
    if (sel) selection.syncInspectorGeometry(sel);
  }
  // В карточке панели и в размещении подписан режим: после переключения он должен
  // смениться сразу, иначе справа остаётся «планшет», а холст уже квадратный.
  if (selection.renderInspector) selection.renderInspector();
}

export function syncNavigationState(pageId) {
  getCurrentWidgets().forEach((w) => {
    if (w.type !== "tab_menu" && w.type !== "settings_menu") return;
    // Активная страница и список пунктов вычисляются в runtime.sendValuesToWidget
    // из pages[] — в props ничего не пишем, чтобы не было второго источника.
    sendValuesToWidget(w, frameMap);
  });
}

export function addWidget(type) {
  if (!isEditMode()) return;
  const def = WIDGET_TYPES[type];
  const page = getActivePage();
  if (!def || !page) return;
  if (!Array.isArray(page.widgets)) page.widgets = [];

  const id = genId(type);
  const idx = getCurrentWidgets().length;
  const offset = (idx % 6) * 16;
  // Раскладку считаем сразу для каждого режима: новый виджет должен появляться
  // и на планшете, и на телефоне, и на квадратном экране — по границам своего экрана.
  const layout = {};
  Object.keys(MODES).forEach((mode) => {
    const m = MODES[mode];
    const w = Math.min(def.defaultSize.w, m.width - 24);
    const h = Math.min(def.defaultSize.h, m.height - 90);
    layout[mode] = {
      x: Math.min(20 + offset, Math.max(0, m.width - w - 20)),
      y: Math.min(20 + offset, Math.max(0, m.height - 58 - 30 - h - 10)),
      w: Math.max(40, w),
      h: Math.max(30, h)
    };
  });

  const w = { id, type, props: deepClone(def.defaultProps), layout };
  page.widgets.push(w);
  mountWidget(w);
  setSelection([id], id);
  savePanel();
}

export function removeWidget(id) {
  if (!isEditMode()) return;
  const ids = Array.isArray(id) ? id : [id];
  if (!ids.length) return;
  ids.forEach((wid) => {
    const loc = findWidgetEverywhere(wid);
    if (loc) loc.list.splice(loc.index, 1);
    unmountWidget(wid);
    selection.selectedIds.delete(wid);
  });
  if (!selection.selectedIds.size) {
    const visible = getCurrentWidgets();
    panel.selectedId = visible.length ? visible[visible.length - 1].id : null;
    if (panel.selectedId) selection.selectedIds.add(panel.selectedId);
  } else if (!selection.selectedIds.has(panel.selectedId)) {
    panel.selectedId = Array.from(selection.selectedIds).slice(-1)[0] || null;
  }
  updateSelectionUI();
  selection.renderInspector();
  savePanel();
}

export function duplicateWidget(id) {
  if (!isEditMode()) return;
  const loc = findWidgetEverywhere(id);
  if (!loc) return;
  const nid = genId(loc.widget.type);
  const copy = deepClone(loc.widget);
  copy.id = nid;
  // Копию сдвигаем во всех раскладках, которые у виджета реально есть.
  Object.keys(copy.layout).forEach(m => {
    if (!MODES[m]) return;
    copy.layout[m].x = Math.min(copy.layout[m].x + 20, Math.max(0, MODES[m].width - copy.layout[m].w - 10));
    copy.layout[m].y = Math.min(copy.layout[m].y + 20, Math.max(0, MODES[m].height - 100));
  });
  loc.list.splice(loc.index + 1, 0, copy);
  mountWidget(copy);
  setSelection([nid], nid);
  savePanel();
}

export function renderPalette(onAdd) {
  paletteEl.innerHTML = "";
  Object.keys(WIDGET_TYPES).forEach((type) => {
    const def = WIDGET_TYPES[type];
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "palette-item";
    btn.innerHTML = '<span class="name">' + escapeHtml(def.name) + '</span>' +
      '<span class="meta">' + escapeHtml(type) + '</span>' +
      '<span class="add" title="Добавить на холст">+</span>';
    btn.title = def.name + " — добавить на холст";
    btn.addEventListener("click", () => { if (isEditMode()) (onAdd || addWidget)(type); });
    btn.disabled = !isEditMode();
    paletteEl.appendChild(btn);
  });
}

function escapeHtml(s) {
  return String(s == null ? "" : s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}
