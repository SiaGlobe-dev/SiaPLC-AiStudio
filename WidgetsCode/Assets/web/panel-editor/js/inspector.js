/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Правая колонка «Параметры» и отправка postMessage во фреймы
import {
  panel, MODES, WIDGET_TYPES, getLayout, getSelected, savePanel,
  getCurrentWidgets, getActivePage, isPinned, setPinned
} from "./state.js";
import { isEditMode, sendValuesToWidget } from "./runtime.js";
import { selection, getEffectiveSelection, setSelection } from "./selection.js";
import { applySettingsUI, frameMap, updateBoxPosition, removeWidget, duplicateWidget, renderAllWidgets } from "./canvas.js";

let inspectorEl;

// Название режима для подписей: «планшет», «смартфон», «квадрат 480».
function modeWord() {
  const label = (MODES[panel.mode] && MODES[panel.mode].label) || panel.mode;
  return label.toLowerCase();
}

export function initInspector(el) {
  inspectorEl = el;
  selection.syncInspectorGeometry = syncInspectorGeometry;
  selection.renderInspector = renderInspector;
}

function escapeHtml(s) {
  return String(s == null ? "" : s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

function createField(id, labelText, inputEl) {
  const wrap = document.createElement("div");
  wrap.className = "field";
  const label = document.createElement("label");
  label.setAttribute("for", id);
  label.textContent = labelText;
  inputEl.id = id;
  wrap.append(label, inputEl);
  return wrap;
}

function parseValue(input, type) {
  if (type === "boolean") return !!input.checked;
  if (type === "number") {
    const raw = input.value;
    if (raw === "" || raw == null) return undefined;
    const n = Number(String(raw).replace(",", "."));
    return Number.isFinite(n) ? n : undefined;
  }
  return input.value;
}

export function syncInspectorGeometry(w) {
  const g = inspectorEl._geom;
  if (!g || g.id !== w.id) return;
  const l = getLayout(w);
  g.xInput.value = l.x; g.yInput.value = l.y; g.wInput.value = l.w; g.hInput.value = l.h;
}

function updateGeometryFromInspector(w) {
  if (!isEditMode()) return;
  const g = inspectorEl._geom;
  if (!g || g.id !== w.id) return;
  const l = getLayout(w);
  const nx = Number(g.xInput.value), ny = Number(g.yInput.value), nw = Number(g.wInput.value), nh = Number(g.hInput.value);
  if (Number.isFinite(nx)) l.x = Math.max(0, Math.round(nx));
  if (Number.isFinite(ny)) l.y = Math.max(0, Math.round(ny));
  if (Number.isFinite(nw)) l.w = Math.max(40, Math.round(nw));
  if (Number.isFinite(nh)) l.h = Math.max(30, Math.round(nh));
  updateBoxPosition(w);
  savePanel();
}

function updatePropFromInspector(w, field, input) {
  const value = parseValue(input, field.type);
  if (value === undefined) return;
  w.props = w.props || {};
  w.props[field.key] = value;
  sendValuesToWidget(w, frameMap);
  savePanel();
}

export function renderInspector() {
  const effective = getEffectiveSelection();
  const w = getSelected();
  inspectorEl.innerHTML = "";
  const h2 = document.createElement("h2"); h2.textContent = "Параметры"; inspectorEl.appendChild(h2);

  // Настройки панели
  const panelBlock = document.createElement("div"); panelBlock.className = "panel-block";
  const pbt = document.createElement("h3"); pbt.textContent = "Панель"; panelBlock.appendChild(pbt);
  const nameInput = document.createElement("input"); nameInput.type = "text"; nameInput.value = panel.name || "";
  nameInput.placeholder = "Название панели";
  nameInput.addEventListener("input", () => {
    panel.name = nameInput.value || "Панель оператора";
    document.getElementById("panelName").textContent = panel.name;
    savePanel();
  });
  panelBlock.appendChild(createField("f-panel-name", "Название", nameInput));

  const headerTitle = document.createElement("h4");
  headerTitle.textContent = "Системная шапка";
  const headerNote = document.createElement("div");
  headerNote.className = "note";
  headerNote.textContent = "Рамка устройства, а не виджет: не перетаскивается и не входит в панель как элемент.";
  panelBlock.append(headerTitle, headerNote);
  panel.settings = panel.settings || {};
  panel.settings.header = Object.assign({ show: true, showClock: true, showStatus: true }, panel.settings.header || {});
  [["show", "Показывать шапку"], ["showClock", "Часы и дата"], ["showStatus", "Статус связи и СТЕНД"]]
    .forEach(([key, label]) => {
      const input = document.createElement("input");
      input.type = "checkbox";
      input.checked = panel.settings.header[key] !== false;
      input.addEventListener("change", () => {
        panel.settings.header[key] = input.checked;
        applySettingsUI();
        savePanel();
      });
      panelBlock.appendChild(createField("f-header-" + key, label, input));
    });

  const activePage = getActivePage();
  const modeInfo = document.createElement("div"); modeInfo.className = "note";
  modeInfo.textContent = "Страница: " + (activePage ? activePage.name : "—") +
    " · Виджетов: " + getCurrentWidgets().length +
    " · Режим: " + modeWord() +
    (effective.length > 1 ? " · Выделено: " + effective.length : "");
  panelBlock.appendChild(modeInfo);
  inspectorEl.appendChild(panelBlock);

  if (effective.length === 0) {
    const sub = document.createElement("p"); sub.className = "sub"; sub.textContent = "Выберите виджет на холсте";
    const empty = document.createElement("div"); empty.className = "empty";
    empty.textContent = isEditMode()
      ? "Ничего не выбрано. Добавьте виджет слева, нажмите на виджет или выделите несколько рамкой на холсте (Ctrl/Shift+клик — добавить/убрать из выделения)."
      : "Режим редактирования выключен. Включите тумблер «Режим редактирования» сверху, чтобы добавлять, перемещать или удалять виджеты.";
    inspectorEl.append(sub, empty);
    inspectorEl._geom = null;
    return;
  }

  if (effective.length > 1) {
    const sub = document.createElement("p"); sub.className = "sub";
    sub.textContent = "Выделено элементов: " + effective.length;
    inspectorEl.appendChild(sub);

    if (isEditMode()) {
      const actions = document.createElement("div"); actions.className = "actions-row";
      const del = document.createElement("button"); del.type = "button"; del.className = "btn danger"; del.textContent = "Удалить выбранные";
      del.addEventListener("click", () => { if (confirm("Удалить выбранные виджеты (" + effective.length + ")?")) removeWidget(effective.slice()); });
      actions.append(del);
      inspectorEl.appendChild(actions);
    }

    const info = document.createElement("div"); info.className = "panel-block";
    const it = document.createElement("h3"); it.textContent = "Групповое выделение"; info.appendChild(it);
    const list = document.createElement("div"); list.className = "note";
    list.textContent = isEditMode()
      ? "Перетащите любой из выделенных виджетов, чтобы переместить группу целиком. Параметры и точные координаты редактируются при выделении одного виджета."
      : "Включите «Режим редактирования», чтобы перемещать, добавлять или удалять виджеты.";
    info.appendChild(list);
    inspectorEl.appendChild(info);
    inspectorEl._geom = null;
    return;
  }

  const typeDef = WIDGET_TYPES[w.type] || { name: w.type, schema: [] };
  const l = getLayout(w);
  const sub = document.createElement("p"); sub.className = "sub";
  sub.textContent = typeDef.name + " · " + w.id + " · режим: " + modeWord();
  inspectorEl.appendChild(sub);

  if (isEditMode()) {
    const actions = document.createElement("div"); actions.className = "actions-row";
    const dup = document.createElement("button"); dup.type = "button"; dup.className = "btn"; dup.textContent = "Дублировать";
    dup.addEventListener("click", () => duplicateWidget(w.id));
    const del = document.createElement("button"); del.type = "button"; del.className = "btn danger"; del.textContent = "Удалить";
    del.addEventListener("click", () => { if (confirm("Удалить виджет «" + w.id + "»?")) removeWidget(w.id); });
    actions.append(dup, del);
    inspectorEl.appendChild(actions);

    const pinWrap = document.createElement("label"); pinWrap.className = "check";
    const pin = document.createElement("input");
    pin.type = "checkbox";
    pin.checked = isPinned(w.id);
    pin.disabled = !isEditMode();
    pin.title = "Виджет будет отображаться на всех страницах панели";
    pin.addEventListener("change", () => {
      if (!isEditMode()) return;
      setPinned(w.id, pin.checked);
      renderAllWidgets();
      setSelection([w.id], w.id);
      savePanel(true);
    });
    pinWrap.append(pin, document.createTextNode(" Закрепить на всех страницах"));
    inspectorEl.appendChild(pinWrap);
  }

  const geom = document.createElement("div"); geom.className = "panel-block";
  const gt = document.createElement("h3"); gt.textContent = "Размещение (" + modeWord() + ")"; geom.appendChild(gt);

  const idInput = document.createElement("input"); idInput.type = "text"; idInput.value = w.id; idInput.disabled = true;
  geom.appendChild(createField("f-id", "ID", idInput));

  const rowXY = document.createElement("div"); rowXY.className = "row2";
  const xInput = document.createElement("input"); xInput.type = "number"; xInput.step = "1"; xInput.value = l.x; xInput.disabled = !isEditMode();
  const yInput = document.createElement("input"); yInput.type = "number"; yInput.step = "1"; yInput.value = l.y; yInput.disabled = !isEditMode();
  xInput.addEventListener("input", () => updateGeometryFromInspector(w));
  yInput.addEventListener("input", () => updateGeometryFromInspector(w));
  rowXY.append(createField("f-x", "X, px", xInput), createField("f-y", "Y, px", yInput));
  geom.appendChild(rowXY);

  const rowWH = document.createElement("div"); rowWH.className = "row2";
  const wInput = document.createElement("input"); wInput.type = "number"; wInput.step = "1"; wInput.min = "40"; wInput.value = l.w; wInput.disabled = !isEditMode();
  const hInput = document.createElement("input"); hInput.type = "number"; hInput.step = "1"; hInput.min = "30"; hInput.value = l.h; hInput.disabled = !isEditMode();
  wInput.addEventListener("input", () => updateGeometryFromInspector(w));
  hInput.addEventListener("input", () => updateGeometryFromInspector(w));
  rowWH.append(createField("f-w", "Ширина, px", wInput), createField("f-h", "Высота, px", hInput));
  geom.appendChild(rowWH);
  inspectorEl.appendChild(geom);

  const propsPanel = document.createElement("div"); propsPanel.className = "panel-block";
  const pt = document.createElement("h3"); pt.textContent = "Параметры виджета"; propsPanel.appendChild(pt);

  if (!typeDef.schema || !typeDef.schema.length) {
    const empty = document.createElement("div"); empty.className = "empty"; empty.textContent = "Нет настраиваемых параметров."; propsPanel.appendChild(empty);
  } else {
    typeDef.schema.forEach((field) => {
      const current = (w.props || {})[field.key];
      if (field.type === "boolean") {
        const wrap = document.createElement("label"); wrap.className = "check";
        const input = document.createElement("input"); input.type = "checkbox"; input.checked = !!current;
        input.addEventListener("change", () => updatePropFromInspector(w, field, input));
        wrap.append(input, document.createTextNode(field.label));
        propsPanel.appendChild(wrap);
      } else if (field.type === "select") {
        const select = document.createElement("select");
        (field.options || []).forEach((opt) => {
          const o = document.createElement("option"); o.value = String(opt.value); o.textContent = opt.label || String(opt.value);
          if (String(current) === String(opt.value)) o.selected = true;
          select.appendChild(o);
        });
        select.addEventListener("change", () => updatePropFromInspector(w, field, select));
        propsPanel.appendChild(createField("f-" + field.key, field.label, select));
      } else {
        const input = document.createElement("input");
        input.type = field.type === "number" ? "number" : "text";
        if (field.step != null) input.step = String(field.step);
        if (field.min != null) input.min = String(field.min);
        if (field.max != null) input.max = String(field.max);
        input.value = current == null ? "" : current;
        input.addEventListener("input", () => updatePropFromInspector(w, field, input));
        propsPanel.appendChild(createField("f-" + field.key, field.label, input));
      }
    });
  }
  inspectorEl.appendChild(propsPanel);

  const note = document.createElement("div"); note.className = "note";
  note.textContent = isEditMode()
    ? "Позиция сохраняется отдельно для планшета и смартфона. Виджеты добавляются на активную страницу; закреплённые виджеты видны на всех страницах. Несколько виджетов можно выделить рамкой или Ctrl/Shift+клик и перетащить группой. Для изменения размера потяните за угол выделенного виджета."
    : "Режим редактирования выключен. Позиция и параметры просмотра доступны, изменение компоновки отключено.";
  inspectorEl.appendChild(note);

  inspectorEl._geom = { xInput, yInput, wInput, hInput, id: w.id };
}
