/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Режим редактирования/просмотра и взаимодействие с виджетами
import { panel, getPage, getPages } from "./state.js";

let navigateHandler = null;

export function isEditMode() { return !!(panel.settings && panel.settings.editMode); }

export function setNavigateHandler(fn) { navigateHandler = typeof fn === "function" ? fn : null; }

export function snapValue(value) {
  if (!panel.settings.snap) return value;
  const step = Math.max(2, panel.settings.gridSize || 10);
  return Math.round(value / step) * step;
}

export function sendValuesToWidget(w, frameMap) {
  const iframe = frameMap.get(w.id);
  if (!iframe || !iframe.contentWindow) return;
  const values = Object.assign({}, w.props);
  if (w.type === "tab_menu" || w.type === "settings_menu") {
    // Единственный источник пунктов — реальный список страниц проекта.
    values.items = getPages().map(pg => pg.id + ":" + pg.name).join("|");
    values.active = panel.activePageId;
  }
  iframe.contentWindow.postMessage({ source: "sia-scene", type: "values", values }, "*");
}

export function setupRuntimeListeners() {
  window.addEventListener("message", (event) => {
    const msg = event.data;
    if (!msg || msg.source !== "sia-widget") return;
    if (msg.type !== "navigate") return;

    const id = String(msg.page || msg.active || "");
    if (!id || !getPage(id) || !navigateHandler) return;
    navigateHandler(id, msg);
  });
}
