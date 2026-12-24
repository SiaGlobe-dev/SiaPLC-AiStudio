/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Точка входа: связывает события UI, состояние и рендер
import {
  panel, sanitizePanel, setPanel, setIdCounter, savePanel, serializePanel, setRemoteSaver,
  ensureValidSettings,
  getPages, getPage, getActivePage, countAllWidgets,
  addPage, renamePage, deletePage, switchActivePage, syncNavMenuItems
} from "./state.js";
import * as api from "./api.js";
import { startLive, refreshLive } from "./live.js";
import { isEditMode, setupRuntimeListeners, setNavigateHandler } from "./runtime.js";
import {
  selection, getEffectiveSelection, setSelection, syncSelectionFromPanel
} from "./selection.js";
import {
  initCanvas, applySettingsUI, applyDeviceMode, renderAllWidgets,
  applyModeChange, renderPalette, syncNavigationState, removeWidget
} from "./canvas.js";
import { initInspector, renderInspector, syncInspectorGeometry } from "./inspector.js";

if (window.location.protocol === "file:") {
  const warn = document.getElementById("file-warning");
  if (warn) warn.style.display = "block";
}

const device = document.getElementById("device");
const canvas = document.getElementById("canvas");
const inspector = document.getElementById("inspector");
const paletteEl = document.getElementById("palette");
const editModeToggle = document.getElementById("edit-mode-toggle");
const gridToggle = document.getElementById("grid-toggle");
const snapToggle = document.getElementById("snap-toggle");
const gridStepInput = document.getElementById("grid-step");
const autoSaveToggle = document.getElementById("autosave-toggle");
const boardIpToggle = document.getElementById("board-ip-toggle");
const boardIpInput = document.getElementById("board-ip-input");
const fileInput = document.getElementById("file-input");

const pageTabsEl = document.getElementById("page-tabs");
const pageAddBtn = document.getElementById("page-add");
const pageRenameBtn = document.getElementById("page-rename");
const pageDeleteBtn = document.getElementById("page-delete");

// Панель проекта сохраняется на диск через локальный API SiaPLC-AiStudio.
setRemoteSaver((data) => api.queueSave(data));

initInspector(inspector);
initCanvas({
  canvas, device, paletteEl, gridToggle, snapToggle, gridStepInput, editModeToggle,
  renderInspector, syncInspectorGeometry
});

function renderPageTabs() {
  const active = getActivePage();
  const current = document.getElementById("page-current");
  if (current) current.textContent = active ? active.name : "—";
  if (!pageTabsEl) {
    const lockedTop = !isEditMode();
    if (pageAddBtn) pageAddBtn.disabled = lockedTop;
    if (pageRenameBtn) pageRenameBtn.disabled = lockedTop;
    if (pageDeleteBtn) pageDeleteBtn.disabled = lockedTop || getPages().length <= 1;
    return;
  }
  pageTabsEl.innerHTML = "";
  const activeId = getActivePage() ? getActivePage().id : null;
  getPages().forEach((pg) => {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "page-tab" + (pg.id === activeId ? " active" : "");
    btn.textContent = pg.name;
    btn.title = pg.id;
    btn.addEventListener("click", () => goToPage(pg.id));
    pageTabsEl.appendChild(btn);
  });
  const locked = !isEditMode();
  if (pageAddBtn) pageAddBtn.disabled = locked;
  if (pageRenameBtn) pageRenameBtn.disabled = locked;
  if (pageDeleteBtn) pageDeleteBtn.disabled = locked || getPages().length <= 1;
}

function goToPage(id) {
  if (!getPage(id)) return;
  setSelection([], null);
  switchActivePage(id);
  syncNavigationState(id); // обновить props до монтирования, чтобы iframe инициализировался с верным active
  renderAllWidgets();
  renderPageTabs();
  renderInspector();
  savePanel();
  refreshLive();
}

function loadFromObject(obj) {
  setPanel(sanitizePanel(obj));
  syncBoardIpControls();
  syncSelectionFromPanel();
  setIdCounter(countAllWidgets() + 5);
  syncNavigationState(panel.activePageId);
  applyDeviceMode();
  renderAllWidgets();
  renderPalette();
  renderPageTabs();
  renderInspector();
  savePanel(true);
  refreshLive();
}

// UI events
[["mode-tablet", "tablet"], ["mode-phone", "phone"], ["mode-square", "square"]].forEach(([buttonId, mode]) => {
  const button = document.getElementById(buttonId);
  if (button) button.addEventListener("click", () => { panel.mode = mode; applyModeChange(); savePanel(); });
});

editModeToggle.addEventListener("change", () => {
  panel.settings.editMode = editModeToggle.checked;
  if (!isEditMode()) setSelection([], null);
  applySettingsUI();
  renderPalette();
  renderPageTabs();
  renderInspector();
  savePanel();
  refreshLive();
});

gridToggle.addEventListener("change", () => { panel.settings.grid = gridToggle.checked; applySettingsUI(); savePanel(); });
snapToggle.addEventListener("change", () => { panel.settings.snap = snapToggle.checked; savePanel(); });

// Предпросмотр: подставить реальный IP платы вместо demo-DHCP симулятора.
function syncBoardIpControls() {
  const settings = panel.settings || {};
  if (boardIpToggle) boardIpToggle.checked = settings.useBoardIp === true;
  if (boardIpInput) boardIpInput.value = settings.boardIp || "";
}

if (boardIpToggle) {
  boardIpToggle.addEventListener("change", () => {
    panel.settings.useBoardIp = boardIpToggle.checked;
    savePanel(true);
    refreshLive();
  });
}
if (boardIpInput) {
  boardIpInput.addEventListener("change", () => {
    panel.settings.boardIp = boardIpInput.value.trim();
    savePanel(true);
    refreshLive();
  });
  boardIpInput.addEventListener("keydown", (event) => {
    if (event.key === "Enter") {
      panel.settings.boardIp = boardIpInput.value.trim();
      savePanel(true);
      refreshLive();
    }
  });
}
if (autoSaveToggle) {
  autoSaveToggle.addEventListener("change", () => {
    panel.settings.autoSave = autoSaveToggle.checked;
    savePanel(true); // сохраняем флаг и текущее состояние (снимок при выключении/включении)
  });
}
gridStepInput.addEventListener("input", () => {
  const v = Number(gridStepInput.value);
  if (!Number.isFinite(v)) return;
  panel.settings.gridSize = Math.max(2, Math.min(100, Math.round(v)));
  applySettingsUI();
  savePanel();
});
gridStepInput.addEventListener("change", () => {
  let v = Number(gridStepInput.value);
  if (!Number.isFinite(v)) v = 10;
  panel.settings.gridSize = Math.max(2, Math.min(100, Math.round(v)));
  gridStepInput.value = String(panel.settings.gridSize);
  applySettingsUI();
  savePanel();
});

if (pageAddBtn) {
  pageAddBtn.addEventListener("click", () => {
    if (!isEditMode()) return;
    const name = prompt("Название новой страницы:", "Страница " + (getPages().length + 1));
    if (!name) return;
    const pg = addPage(name.trim());
    syncNavMenuItems();
    goToPage(pg.id);
  });
}
if (pageRenameBtn) {
  pageRenameBtn.addEventListener("click", () => {
    if (!isEditMode()) return;
    const active = getActivePage();
    if (!active) return;
    const name = prompt("Новое название страницы:", active.name);
    if (!name) return;
    renamePage(active.id, name.trim());
    syncNavMenuItems();
    syncNavigationState(panel.activePageId);
    renderPageTabs();
    renderInspector();
    savePanel();
  });
}
if (pageDeleteBtn) {
  pageDeleteBtn.addEventListener("click", () => {
    if (!isEditMode()) return;
    if (getPages().length <= 1) { alert("Нельзя удалить последнюю страницу."); return; }
    const active = getActivePage();
    if (!active) return;
    if (!confirm("Удалить страницу «" + active.name + "»? Её виджеты будут удалены.")) return;
    deletePage(active.id);
    syncNavMenuItems();
    goToPage(panel.activePageId);
  });
}

document.getElementById("btn-save").addEventListener("click", async () => {
  savePanel(true);
  await api.saveNow(serializePanel());
});
document.getElementById("btn-load").addEventListener("click", async () => {
  const data = await api.loadPanel();
  if (data && (data.pages || Array.isArray(data.widgets))) {
    loadFromObject(data);
    api.setStatus("Загружено из проекта", "ok");
  } else if (data && data.name) {
    panel.name = data.name;
    document.getElementById("panelName").textContent = panel.name;
    savePanel(true);
    api.setStatus("В проекте ещё нет панели", "");
  }
});
const importBtn = document.getElementById("btn-import");
if (importBtn) importBtn.addEventListener("click", () => fileInput.click());
fileInput.addEventListener("change", () => {
  const file = fileInput.files && fileInput.files[0];
  if (!file) return;
  const reader = new FileReader();
  reader.onload = () => {
    try {
      const obj = JSON.parse(reader.result);
      loadFromObject(obj);
    } catch (e) {
      alert("Не удалось загрузить файл: неверный JSON.");
    }
    fileInput.value = "";
  };
  reader.readAsText(file, "utf-8");
});

document.getElementById("btn-clear").addEventListener("click", () => {
  if (!isEditMode()) return;
  const active = getActivePage();
  if (!active) return;
  if (!confirm("Очистить текущую страницу «" + active.name + "»? Закреплённые виджеты останутся.")) return;
  active.widgets = [];
  panel.selectedId = null;
  selection.selectedIds.clear();
  renderAllWidgets();
  renderInspector();
  savePanel();
});

document.addEventListener("keydown", (e) => {
  const tag = (e.target && e.target.tagName) ? e.target.tagName.toLowerCase() : "";
  if (tag === "input" || tag === "textarea" || tag === "select" || e.target.isContentEditable) return;
  if ((e.key === "Delete" || e.key === "Backspace") && isEditMode() && (panel.selectedId || selection.selectedIds.size)) {
    e.preventDefault();
    const ids = getEffectiveSelection();
    if (!ids.length) return;
    const msg = ids.length > 1 ? ("Удалить выбранные виджеты (" + ids.length + ")?") : ("Удалить виджет «" + ids[0] + "»?");
    if (confirm(msg)) removeWidget(ids.length > 1 ? ids : ids[0]);
  }
});

function tickClock() {
  const now = new Date();
  const p2 = (n) => (n < 10 ? "0" + n : String(n));
  document.getElementById("clock").textContent = p2(now.getHours()) + ":" + p2(now.getMinutes());
  document.getElementById("clockDate").textContent = p2(now.getDate()) + "." + p2(now.getMonth() + 1) + "." + now.getFullYear();
}

// Init
ensureValidSettings();
syncBoardIpControls();
syncSelectionFromPanel();
renderPalette();
renderPageTabs();
applyDeviceMode();
renderAllWidgets();
renderInspector();
tickClock();
setInterval(tickClock, 1000);

setupRuntimeListeners();
setNavigateHandler((pageId) => { goToPage(pageId); });
startLive();

// Панель проекта: если в projects-work уже есть panel.json — показываем его,
// если нет — берём имя проекта и раскладываем стартовый шаблон.
api.loadInfo();
(async () => {
  const data = await api.loadPanel();
  if (data && (data.pages || Array.isArray(data.widgets))) {
    loadFromObject(data);
  } else if (data && data.name) {
    panel.name = data.name;
    document.getElementById("panelName").textContent = panel.name;
    savePanel(true);
  }
})();
