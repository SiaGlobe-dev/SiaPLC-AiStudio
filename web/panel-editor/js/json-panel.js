/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Контрольная страница «JSON» в редакторе интерфейса.
// Показывает, какие живые JSON есть у проекта, их формат/схему и содержимое —
// чтобы видеть, что данные из SiaPLC-AiStudio-TemplateBuilder доходят без потерь.
import { caseId } from "./api.js";

const button = document.getElementById("btn-json");
const panel = document.getElementById("json-panel");
const body = document.getElementById("json-panel-body");
const status = document.getElementById("json-panel-status");
const refresh = document.getElementById("json-refresh");
const close = document.getElementById("json-close");

function esc(value) {
  return String(value == null ? "" : value)
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;");
}

function summary(file) {
  const parts = [];
  if (!file.exists) {
    parts.push("не найден");
    return parts.join(" · ");
  }

  if (file.format) parts.push(file.format);
  if (file.schemaVersion) parts.push("схема v" + file.schemaVersion);
  if (file.error) parts.push("ошибка: " + file.error);

  const counts = file.counts || {};
  const labels = {
    programs: "программ",
    groups: "групп",
    queue: "очередь",
    purgeProfiles: "продувок",
    settings: "настроек",
    fields: "полей",
    steps: "этапов"
  };
  for (const [key, label] of Object.entries(labels)) {
    if (counts[key]) parts.push(counts[key] + " " + label);
  }

  if (file.modified) parts.push(file.modified);
  return parts.join(" · ");
}

function card(file, text) {
  const state = file.exists ? "ok" : "no";
  return '<section class="json-card ' + state + '">' +
    '<div class="json-card-head"><strong>' + esc(file.name) + "</strong>" +
    '<span class="json-badge ' + state + '">' + (file.exists ? "найден" : "нет файла") + "</span></div>" +
    '<div class="json-card-sub">' + esc(summary(file)) + "</div>" +
    '<div class="json-card-path" title="' + esc(file.path) + '">' + esc(file.path) + "</div>" +
    (text ? '<pre class="json-text">' + esc(text) + "</pre>" : "") +
    "</section>";
}

async function load() {
  if (status) status.textContent = "Загрузка…";
  if (body) body.innerHTML = "";

  if (!caseId) {
    if (status) status.textContent = "Проект не открыт";
    if (body) body.innerHTML = '<div class="json-empty">Откройте проект в студии — тогда появятся JSON проекта.</div>';
    return;
  }

  try {
    const response = await fetch("/api/external-json/status?case=" + encodeURIComponent(caseId), {
      cache: "no-store"
    });
    const data = await response.json();

    if (status) {
      status.textContent = data.source
        ? (data.sandbox ? "источник: песочница TemplateBuilder" : "источник: проект студии") + " · " + data.source
        : "файлы не найдены";
    }

    const files = Array.isArray(data.files) ? data.files : [];
    if (files.length === 0) {
      if (body) {
        body.innerHTML = '<div class="json-empty">У проекта пока нет JSON. Положите их в SiaPLC-AiStudio-TemplateBuilder' +
          " → Templates/projects/" + esc(caseId) + ".</div>";
      }
      return;
    }

    let html = "";
    for (const file of files) {
      let text = "";
      if (file.exists) {
        try {
          const raw = await fetch("/api/external-json/raw?case=" + encodeURIComponent(caseId) +
            "&file=" + encodeURIComponent(file.name), { cache: "no-store" });
          text = raw.ok ? await raw.text() : "не удалось прочитать: HTTP " + raw.status;
        } catch (e) {
          text = "не удалось прочитать: " + e.message;
        }
      }

      html += card(file, text);
    }

    if (body) body.innerHTML = html;
  } catch (e) {
    if (status) status.textContent = "API не отвечает: " + e.message;
  }
}

function openPanel() {
  if (!panel) return;
  panel.hidden = false;
  load();
}

function closePanel() {
  if (panel) panel.hidden = true;
}

// Диагностическая ссылка: panel-editor.html?case=<id>&json=1 сразу открывает вкладку.
const autoOpen = new URLSearchParams(location.search).get("json");
if (autoOpen) {
  openPanel();
}
button?.addEventListener("click", openPanel);
// Страница «JSON» в навигации панели: выбрали её в «Страницах» — открываем просмотр JSON.
document.addEventListener("click", function (event) {
  var tab = event.target && event.target.closest ? event.target.closest("#page-tabs button") : null;
  if (!tab) return;
  var label = String(tab.textContent || "").trim().toUpperCase();
  if (label === "JSON") {
    openPanel();
  }
});
refresh?.addEventListener("click", load);
close?.addEventListener("click", closePanel);
