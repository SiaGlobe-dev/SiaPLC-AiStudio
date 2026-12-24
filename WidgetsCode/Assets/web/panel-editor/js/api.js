/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Связь редактора с проектом SiaPLC-AiStudio: панель живёт в projects-work\<case>\panel.json.
// В демо-папке (без ?case=) сеть не трогаем — работает только localStorage.
const params = new URLSearchParams(window.location.search || "");
export const caseId = (params.get("case") || "").trim();

let timer = 0;

function statusEl() {
  return document.getElementById("save-state");
}

export function setStatus(text, tone) {
  const el = statusEl();
  if (!el) return;
  el.textContent = text;
  el.className = "save-state" + (tone ? " " + tone : "");
}

function shortTime() {
  const now = new Date();
  const p2 = (n) => (n < 10 ? "0" + n : String(n));
  return p2(now.getHours()) + ":" + p2(now.getMinutes());
}

/** Подпись «путь и имя файла» слева от кнопки «Сохранить». */
export function setFileInfo(info) {
  const el = document.getElementById("file-path");
  if (!el) return;
  if (!info) {
    el.textContent = "—";
    el.title = "";
    return;
  }

  function shorten(file) {
    const text = String(file || "");
    const at = text.toLowerCase().indexOf("projects-work");
    return at >= 0 ? text.slice(at) : text;
  }

  const text = info.relative || shorten(info.file);
  el.textContent = info.exists === false ? text + " · черновик" : text;
  el.title = info.file ? (info.file + (info.savedAt ? " · сохранено " + info.savedAt : "")) : text;
  const save = document.getElementById("btn-save");
  if (save) save.title = info.file ? "Сохранить в " + info.file : "Сохранить панель в проект";
}

export async function loadInfo() {
  if (!caseId) {
    setFileInfo(null);
    return null;
  }

  try {
    const response = await fetch("/api/panel-editor/info?case=" + encodeURIComponent(caseId), {
      cache: "no-store"
    });
    if (!response.ok) {
      setFileInfo({ relative: "projects-work\\" + caseId + "\\panel.json", exists: true });
      return null;
    }
    const info = await response.json();
    setFileInfo(info);
    const brandDev = document.getElementById("brandDev");
    if (brandDev && info && info.device) {
      brandDev.textContent = info.device;
      brandDev.title = info.device;
    }
    return info;
  } catch (e) {
    setFileInfo({ relative: "projects-work\\" + caseId + "\\panel.json", exists: true });
    return null;
  }
}

async function post(data) {
  if (!caseId) {
    setStatus("демо без проекта", "");
    return false;
  }

  try {
    setStatus("Сохранение…", "");
    const response = await fetch("/api/panel-editor?case=" + encodeURIComponent(caseId), {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(data)
    });
    const answer = await response.json().catch(() => ({}));
    if (!response.ok) {
      setStatus("Не сохранено: " + (answer.error || response.status), "bad");
      return false;
    }

    setStatus("Сохранено " + shortTime(), "ok");
    setFileInfo({ relative: answer.relative, file: answer.file, exists: true, savedAt: answer.savedAt });
    return true;
  } catch (e) {
    setStatus("Нет связи с программой", "bad");
    return false;
  }
}

/** Сохранить сразу: кнопка «Сохранить» и закрытие вкладки. */
export function saveNow(data) {
  clearTimeout(timer);
  timer = 0;
  return post(data);
}

/** Автосохранение: одна запись через 700 мс после последней правки. */
export function queueSave(data) {
  if (!caseId) return;
  clearTimeout(timer);
  setStatus("Есть изменения…", "");
  timer = setTimeout(() => {
    timer = 0;
    post(data);
  }, 700);
}

/** Панель проекта или шаблон {format, name} для нового проекта. */
export async function loadPanel() {
  if (!caseId) {
    setStatus("демо без проекта", "");
    return null;
  }

  try {
    const response = await fetch("/api/panel-editor?case=" + encodeURIComponent(caseId), {
      cache: "no-store"
    });
    if (!response.ok) {
      setStatus("Панель не загружена: " + response.status, "bad");
      return null;
    }

    return await response.json();
  } catch (e) {
    setStatus("Нет связи с программой", "bad");
    return null;
  }
}
