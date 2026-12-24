/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Выделение: клик, рамка, групповое перетаскивание и привязка
import { panel, getWidget, getLayout, getCurrentWidgets, savePanel } from "./state.js";
import { isEditMode, snapValue } from "./runtime.js";

export const selection = {
  selectedIds: new Set(),
  boxMap: null,
  renderInspector: () => {},
  syncInspectorGeometry: () => {},
  updateBoxPosition: () => {},
};

export function getEffectiveSelection() {
  if (selection.selectedIds.size) return Array.from(selection.selectedIds);
  return panel.selectedId ? [panel.selectedId] : [];
}

export function updateSelectionUI() {
  const effective = getEffectiveSelection();
  if (!selection.boxMap) return;
  const single = effective.length === 1;
  selection.boxMap.forEach((box, id) => {
    const sel = effective.indexOf(id) !== -1;
    box.classList.toggle("selected", sel);
    box.classList.toggle("single-selected", sel && single);
  });
}

export function setSelection(ids, primaryId) {
  selection.selectedIds.clear();
  (ids || []).forEach((id) => { if (getWidget(id)) selection.selectedIds.add(id); });
  if (primaryId && selection.selectedIds.has(primaryId)) panel.selectedId = primaryId;
  else if (selection.selectedIds.size) panel.selectedId = Array.from(selection.selectedIds)[selection.selectedIds.size - 1];
  else panel.selectedId = null;
  updateSelectionUI();
  selection.renderInspector();
  savePanel();
}

export function setSelected(id) {
  if (!id) { setSelection([], null); return; }
  setSelection([id], id);
}

export function syncSelectionFromPanel() {
  selection.selectedIds.clear();
  if (panel.selectedId && getWidget(panel.selectedId)) selection.selectedIds.add(panel.selectedId);
  else panel.selectedId = null;
}

export function setupMarquee(canvas) {
  const marquee = document.createElement("div");
  marquee.className = "selection-marquee";
  canvas.appendChild(marquee);

  let selecting = false, startX = 0, startY = 0, additive = false;

  function getScale() {
    const r = canvas.getBoundingClientRect();
    return (r.width / (canvas.clientWidth || 1)) || 1;
  }

  function rectFromEvent(e) {
    const r = canvas.getBoundingClientRect();
    const scale = getScale();
    const x = Math.max(0, Math.min(canvas.clientWidth, (e.clientX - r.left) / scale));
    const y = Math.max(0, Math.min(canvas.clientHeight, (e.clientY - r.top) / scale));
    const left = Math.min(startX, x);
    const top = Math.min(startY, y);
    const width = Math.abs(x - startX);
    const height = Math.abs(y - startY);
    return { left, top, width, height, right: left + width, bottom: top + height };
  }

  canvas.addEventListener("pointerdown", (e) => {
    if (e.button !== 0) return;
    if (e.target !== canvas) return;
    if (!isEditMode()) { setSelection([], null); return; }
    e.preventDefault();
    selecting = true;
    additive = e.shiftKey || e.ctrlKey || e.metaKey;
    const r = canvas.getBoundingClientRect();
    const scale = getScale();
    startX = (e.clientX - r.left) / scale;
    startY = (e.clientY - r.top) / scale;
    marquee.style.display = "block";
    marquee.style.left = startX + "px";
    marquee.style.top = startY + "px";
    marquee.style.width = "0px";
    marquee.style.height = "0px";
    try { canvas.setPointerCapture(e.pointerId); } catch (_) {}
  });

  canvas.addEventListener("pointermove", (e) => {
    if (!selecting) return;
    const rect = rectFromEvent(e);
    marquee.style.left = rect.left + "px";
    marquee.style.top = rect.top + "px";
    marquee.style.width = rect.width + "px";
    marquee.style.height = rect.height + "px";
  });

  function finish(e) {
    if (!selecting) return;
    selecting = false;
    const rect = rectFromEvent(e);
    marquee.style.display = "none";
    try { canvas.releasePointerCapture(e.pointerId); } catch (_) {}

    if (rect.width < 4 && rect.height < 4) {
      if (!additive) setSelection([], null);
      return;
    }

    const picked = [];
    getCurrentWidgets().forEach((w) => {
      const l = getLayout(w);
      const wl = l.x, wt = l.y, wr = l.x + l.w, wb = l.y + l.h;
      const hit = !(wr < rect.left || wl > rect.right || wb < rect.top || wt > rect.bottom);
      if (hit) picked.push(w.id);
    });
    if (additive) {
      const merged = new Set(getEffectiveSelection());
      picked.forEach((id) => merged.add(id));
      setSelection(Array.from(merged), picked.length ? picked[picked.length - 1] : panel.selectedId);
    } else {
      setSelection(picked, picked.length ? picked[picked.length - 1] : null);
    }
  }

  canvas.addEventListener("pointerup", finish);
  canvas.addEventListener("pointercancel", (e) => { selecting = false; marquee.style.display = "none"; try { canvas.releasePointerCapture(e.pointerId); } catch (_) {} });

  return marquee;
}

export function attachDragHandlers(w, { box, shield }) {
  let dragging = false, moved = false, startX = 0, startY = 0;
  let activeDragIds = [], origins = {};

  shield.addEventListener("pointerdown", (e) => {
    if (e.button !== 0) return;
    if (!isEditMode()) return;
    e.preventDefault();
    const additive = e.shiftKey || e.ctrlKey || e.metaKey;

    if (additive) {
      const next = new Set(getEffectiveSelection());
      if (next.has(w.id)) next.delete(w.id); else next.add(w.id);
      setSelection(Array.from(next), next.has(w.id) ? w.id : (Array.from(next).slice(-1)[0] || null));
      return;
    }

    let effective = getEffectiveSelection();
    if (effective.indexOf(w.id) === -1) {
      setSelection([w.id], w.id);
      effective = [w.id];
    } else {
      panel.selectedId = w.id;
      updateSelectionUI();
      selection.renderInspector();
      savePanel();
    }

    dragging = true; moved = false; activeDragIds = effective.slice(); origins = {};
    box.classList.add("dragging");
    try { shield.setPointerCapture(e.pointerId); } catch (_) {}
    startX = e.clientX; startY = e.clientY;
    activeDragIds.forEach((id) => {
      const ww = getWidget(id);
      if (!ww) return;
      const cur = getLayout(ww);
      origins[id] = { x: cur.x, y: cur.y, w: cur.w, h: cur.h };
    });
  });

  shield.addEventListener("pointermove", (e) => {
    if (!dragging) return;
    const scale = (box.offsetWidth && box.getBoundingClientRect().width) ? (box.getBoundingClientRect().width / box.offsetWidth) : 1;
    const dx = (e.clientX - startX) / scale;
    const dy = (e.clientY - startY) / scale;
    if (Math.abs(dx) > 2 || Math.abs(dy) > 2) moved = true;

    const primaryOrigin = origins[w.id] || origins[activeDragIds[0]];
    let sdx = dx, sdy = dy;
    if (primaryOrigin) {
      sdx = snapValue(primaryOrigin.x + dx) - primaryOrigin.x;
      sdy = snapValue(primaryOrigin.y + dy) - primaryOrigin.y;
    }
    let minOx = Infinity, minOy = Infinity;
    activeDragIds.forEach((id) => {
      const o = origins[id];
      if (!o) return;
      if (o.x < minOx) minOx = o.x;
      if (o.y < minOy) minOy = o.y;
    });
    if (minOx !== Infinity) sdx = Math.max(sdx, -minOx);
    if (minOy !== Infinity) sdy = Math.max(sdy, -minOy);
    activeDragIds.forEach((id) => {
      const ww = getWidget(id); const o = origins[id];
      if (!ww || !o) return;
      const cur = getLayout(ww);
      cur.x = Math.max(0, o.x + sdx);
      cur.y = Math.max(0, o.y + sdy);
      selection.updateBoxPosition(ww);
    });

    if (panel.selectedId) {
      const sw = getWidget(panel.selectedId);
      if (sw) selection.syncInspectorGeometry(sw);
    }
  });

  function finishDrag(e) {
    if (!dragging) return;
    dragging = false;
    box.classList.remove("dragging");
    try { shield.releasePointerCapture(e.pointerId); } catch (_) {}

    if (panel.selectedId) {
      const sw = getWidget(panel.selectedId);
      if (sw) selection.syncInspectorGeometry(sw);
    }
    activeDragIds = []; origins = {};
    savePanel();
  }

  shield.addEventListener("pointerup", finishDrag);
  shield.addEventListener("pointercancel", finishDrag);
  shield.addEventListener("click", (e) => { e.stopPropagation(); });
}
