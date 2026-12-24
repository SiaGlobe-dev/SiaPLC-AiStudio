/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
'use strict';

// Страница работает в WebView2 внутри студии. Данные — JSON с локального
// сервера студии: шаблоны Standards/Templates/*.json и выбор проекта
// Projects/<id>/programs.json. Никакого кода генерации здесь нет.

let S = null;            // состояние с сервера
let error = '';
let busy = false;
let openTemplate = '';   // раскрытый «пример целиком»
let W = null;            // редактируемая копия artifact для вкладки «Рабочая»
let newFieldId = 1;
let newPurgeId = 1;

const $ = (selector) => document.querySelector(selector);
const esc = (value) => String(value ?? '')
  .replaceAll('&', '&amp;')
  .replaceAll('<', '&lt;')
  .replaceAll('>', '&gt;')
  .replaceAll('"', '&quot;');

const fmt = (value) => {
  const n = Number(value);
  return Number.isFinite(n) ? String(Math.round(n * 1000) / 1000) : String(value ?? '');
};

const statusLabel = () => {
  const status = (S && S.status) || '';
  if (status === 'approved') return 'Утверждено';
  if (status === 'stale') return 'Устарело — нужно утверждение';
  if (status === 'cancelled') return 'Выбор отменён';
  if (status === 'draft') return 'Черновик';
  return 'Не утверждено';
};

const statusClass = () => {
  const status = (S && S.status) || '';
  if (status === 'approved') return 'ok';
  if (status === 'stale') return 'stale';
  if (status === 'draft') return 'draft';
  return '';
};

const currentTab = () => (location.hash === '#working' ? 'working' : 'templates');

async function apiGet(url) {
  const response = await fetch(url, { cache: 'no-store' });
  const json = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(json.error || ('HTTP ' + response.status));
  return json;
}

async function apiPost(url, body) {
  busy = true;
  try {
    const response = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body || {})
    });
    const json = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(json.error || ('HTTP ' + response.status));
    S = json;
    W = null;
    error = '';
  } catch (exception) {
    error = exception.message;
  } finally {
    busy = false;
  }

  render();
}

async function load() {
  try {
    S = await apiGet('/api/programs/state');
    W = null;
    error = '';
  } catch (exception) {
    error = exception.message;
  }

  render();
}

// ─────────────────────────── общие блоки ───────────────────────────

function renderShell() {
  const tab = currentTab();
  document.querySelectorAll('.tab').forEach((button) => {
    button.classList.toggle('active', button.dataset.tab === tab);
  });

  const title = S ? S.title : '';
  $('#pageTitle').textContent = tab === 'working'
    ? 'Рабочие программы' + (title ? ' — ' + title : '')
    : 'Примеры программ' + (title ? ' для проекта «' + title + '»' : '');

  $('#pageSubtitle').textContent = S
    ? 'Тип устройства: ' + S.kindLabel +
      ' · шаблоны берутся из Standards/Templates/*.json, выбор хранится в ' + S.choiceFile
    : (error || 'загрузка…');

  const pill = $('#statusPill');
  pill.textContent = statusLabel();
  pill.className = 'status-pill ' + statusClass();

  $('#sourceLine').textContent = S && S.artifact
    ? 'programs.json · статус: ' + (S.status || '—') +
      (S.artifact.approvedAt ? ' · утверждён ' + S.artifact.approvedAt : '')
    : 'programs.json ещё не создан';

  const banner = $('#banner');
  if (error) {
    banner.hidden = false;
    banner.className = 'banner';
    banner.textContent = error;
  } else {
    banner.hidden = true;
  }
}

// ─────────────────────────── вкладка «Демонстрация примеров» ───────────────────────────

function templatePreview(template) {
  const lines = [];
  (template.programs || []).slice(0, 2).forEach((program) => {
    lines.push(esc(program.no) + '. ' + esc(program.name) + ' — ' + fmt(program.temp) + ' °C · ' + fmt(program.holdMin) + ' мин');
  });
  if ((template.programs || []).length > 2) {
    lines.push('… ещё ' + (template.programs.length - 2));
  }
  if ((template.purgeProfiles || []).length > 0) {
    lines.push('продувка: ' + template.purgeProfiles.map((p) => esc(p.name)).join(' · '));
  }
  return '<div class="preview">' + lines.join('<br>') + '</div>';
}

function templateCard(template) {
  const approved = S.approved && S.templateId === template.id;
  const bullets = (template.bullets || []).length > 0
    ? '<ul class="bullets">' + template.bullets.map((b) => '<li>' + esc(b) + '</li>').join('') + '</ul>'
    : '';

  const actions = [];
  actions.push('<button class="ghost" data-act="open" data-id="' + esc(template.id) + '">Смотреть пример целиком</button>');
  if (template.match) {
    actions.push(approved
      ? '<button class="ghost" data-act="cancel" data-id="' + esc(template.id) + '">Снять «Хочу такой»</button>'
      : '<button class="primary" data-act="approve" data-id="' + esc(template.id) + '"' + (busy ? ' disabled' : '') + '>Хочу такой (форма и список)</button>');
  }

  return '<article class="card' + (template.match ? '' : ' other') + '">' +
    '<div class="badges">' +
      '<span class="badge level">' + esc(template.level) + '</span>' +
      '<span class="badge">для: ' + esc(template.devicesLabel) + '</span>' +
      (approved ? '<span class="badge ok">утверждён</span>' : '') +
      (template.match ? '' : '<span class="badge no">не для этого проекта</span>') +
    '</div>' +
    '<h3>' + esc(template.name) + '</h3>' +
    '<p class="desc">' + esc(template.description) + '</p>' +
    bullets +
    templatePreview(template) +
    '<div class="json">JSON: <code>Standards/Templates/' + esc(template.sourceFile) + '</code> · v' + esc(template.version) +
      ' · templateId: <code>' + esc(template.id) + '</code></div>' +
    '<div class="actions">' + actions.join('') + '</div>' +
    '</article>';
}

function templateDetail(template) {
  const approved = S.approved && S.templateId === template.id;
  const purgeName = (id) => id === 'default'
    ? 'как по умолчанию'
    : ((template.purgeProfiles || []).find((p) => p.id === id) || {}).name || id;

  let html = '<div class="detail">' +
    '<h2>Пример целиком · ' + esc(template.name) + '</h2>' +
    '<p class="subtitle">JSON: <code>Standards/Templates/' + esc(template.sourceFile) + '</code> · версия v' + esc(template.version) +
      ' · устройства: ' + esc(template.devicesLabel) + ' · templateId: <code>' + esc(template.id) + '</code></p>';

  if (!template.match) {
    html += '<div class="banner" style="margin:12px 0">Этот шаблон предназначен для другого устройства (' +
      esc(template.devicesLabel) + ') — в проекте «' + esc(S.title) + '» его нельзя утвердить.</div>';
  }

  html += '<div class="section-title">Пресеты программ</div>';
  html += '<table class="kv"><tr><th>№</th><th>Название</th><th>Температура</th><th>Выдержка</th><th>Продувка</th></tr>';
  (template.programs || []).forEach((program) => {
    html += '<tr><td>' + esc(program.no) + '</td><td>' + esc(program.name) + '</td>' +
      '<td>' + fmt(program.temp) + ' °C</td><td>' + fmt(program.holdMin) + ' мин</td>' +
      '<td>' + esc(purgeName(program.purge)) + '</td></tr>';
  });
  html += '</table>';

  if ((template.purgeProfiles || []).length > 0) {
    html += '<div class="section-title">Пресеты продувки</div><table class="kv"><tr><th>Профиль</th><th>Отсечка</th><th>Пар</th><th>Клапан</th></tr>';
    template.purgeProfiles.forEach((purge) => {
      html += '<tr><td>' + esc(purge.name) + '</td><td>' + fmt(purge.cutoff) + ' °C</td>' +
        '<td>' + fmt(purge.holdMin) + ' мин</td><td>' + (purge.valve ? 'да' : 'нет') + '</td></tr>';
    });
    html += '</table>';
  }

  if ((template.groups || []).length > 0) {
    html += '<div class="section-title">Группы</div><table class="kv"><tr><th>Группа</th><th>Программ</th><th>Состав</th></tr>';
    template.groups.forEach((group) => {
      const names = groupProgramNames(template, group);
      html += '<tr><td>' + esc(group.name) + '</td><td>' + names.length + '</td><td>' +
        esc(names.join(' → ') || '—') + '</td></tr>';
    });
    html += '</table>';
  }

  if ((template.fields || []).length > 0) {
    html += '<div class="section-title">Поля программы</div><table class="kv"><tr><th>id</th><th>Поле</th><th>Тип</th><th>Единица</th><th>Подсказка</th></tr>';
    template.fields.forEach((field) => {
      html += '<tr><td><code>' + esc(field.id) + '</code></td><td>' + esc(field.label) + '</td>' +
        '<td>' + esc(field.type) + '</td><td>' + esc(field.unit) + '</td><td>' + esc(field.hint) + '</td></tr>';
    });
    html += '</table>';
  }

  if ((template.settings || []).length > 0) {
    html += '<div class="section-title">Настройки устройства</div><table class="kv"><tr><th>Настройка</th><th>Значение</th></tr>';
    template.settings.forEach((setting) => {
      html += '<tr><td>' + esc(setting.label) + '</td><td>' + esc(valueText(setting.value)) +
        (setting.unit ? ' ' + esc(setting.unit) : '') + '</td></tr>';
    });
    html += '</table>';
  }

  if ((template.steps || []).length > 0) {
    html += '<div class="section-title">Этапы цикла</div><p>' +
      template.steps.map((step) => esc(step.name) + ' <span class="subtitle">(' + esc(step.desc) + ')</span>').join(' → ') + '</p>';
  }

  const queueSteps = Array.isArray(template.queue) ? template.queue : (template.queueExample || []);
  if (queueSteps.length > 0) {
    html += '<div class="section-title">Очередь · пример</div><ol>';
    queueSteps.forEach((step) => {
      const name = step.kind === 'purge'
        ? 'продувка — ' + purgeName(step.profile)
        : 'программа — ' + (((template.programs || []).find((p) => p.id === step.programId || p.no === step.programNo) || {}).name || ('№' + (step.programNo || '?')));
      html += '<li>' + esc(name) + '</li>';
    });
    html += '</ol>';
  }

  if (approved) {
    html += '<div class="section-title">Рабочая</div><p>Шаблон утверждён — по нему строится рабочая конфигурация и интерфейс.</p>';
  } else if (template.match) {
    html += '<div class="actions" style="margin-top:14px"><button class="primary" data-act="approve" data-id="' +
      esc(template.id) + '"' + (busy ? ' disabled' : '') + '>Хочу такой</button></div>';
  }

  html += '<div class="actions" style="margin-top:14px"><button class="ghost" data-act="open" data-id="' + esc(template.id) + '">Закрыть пример</button></div>';
  html += '</div>';
  return html;
}

function groupProgramNames(template, group) {
  if (Array.isArray(group.programIds) && group.programIds.length > 0) {
    return group.programIds.map((id) => ((template.programs || []).find((program) => program.id === id) || {}).name || id);
  }

  return (group.programs || []).map((no) =>
    ((template.programs || []).find((program) => program.no === no) || {}).name || ('№' + no));
}

function valueText(value) {
  if (value === true) return 'да';
  if (value === false) return 'нет';
  if (Array.isArray(value)) return value.join(', ');
  return String(value ?? '');
}

function renderTemplates() {
  const matching = (S.templates || []).filter((template) => template.match);
  const others = (S.templates || []).filter((template) => !template.match);

  let html = '';
  if (matching.length === 0) {
    html += '<div class="empty">Для типа «' + esc(S.kindLabel) + '» шаблонов пока нет. ' +
      'ИИ может добавить свой JSON в Standards/Templates с полем devices: ["' +
      esc(S.kind || 'тип-устройства') + '"].</div>';
  } else {
    html += '<div class="grid">' + matching.map(templateCard).join('') + '</div>';
  }

  const open = (S.templates || []).find((template) => template.id === openTemplate);
  if (open) {
    html += templateDetail(open);
  }

  if (others.length > 0) {
    html += '<div class="section-title" style="margin-top:26px">Шаблоны для других устройств — не применяются</div>';
    html += '<p class="subtitle">Эти JSON-шаблоны сделаны для других устройств. Смотреть можно, утвердить в этом проекте — нельзя.</p>';
    html += '<div class="grid">' + others.map(templateCard).join('') + '</div>';
  }

  html += '<p class="subtitle" style="margin-top:22px">Данные карточек читаются из JSON-файлов: поправили JSON — страница покажет новые данные без пересборки студии.</p>';
  return html;
}

// ─────────────────────────── вкладка «Рабочие программы» ───────────────────────────

function ensureWork() {
  if (W) return;
  const artifact = (S && S.artifact) || {};
  W = {
    programs: (artifact.programs || []).map((program) => ({
      id: program.id || '',
      name: program.name || '',
      temp: program.temp ?? 121,
      holdMin: program.holdMin ?? 20,
      purge: program.purge || 'default'
    })),
    fields: (artifact.fields || []).map((field) => ({
      id: field.id || '',
      label: field.label || '',
      type: field.type || 'string',
      unit: field.unit || '',
      hint: field.hint || ''
    })),
    purges: (artifact.purgeProfiles || []).map((purge) => ({
      id: purge.id || '',
      name: purge.name || '',
      cutoff: purge.cutoff ?? 0,
      holdMin: purge.holdMin ?? 0,
      valve: !!purge.valve
    }))
  };
  newFieldId = W.fields.length + 1;
  newPurgeId = W.purges.length + 1;
}

const FIELD_TYPES = ['string', 'integer', 'real', 'temperature', 'duration', 'bool', 'enum', 'time'];

function purgeOptions(selected) {
  let html = '<option value="default"' + (selected === 'default' ? ' selected' : '') + '>как по умолчанию</option>';
  W.purges.forEach((purge) => {
    html += '<option value="' + esc(purge.id) + '"' + (selected === purge.id ? ' selected' : '') + '>' +
      esc(purge.name || purge.id) + '</option>';
  });
  return html;
}

function renderWorking() {
  if (!S || !S.artifact) {
    return '<div class="empty"><p>Набор программ ещё не создан.</p>' +
      '<p><button class="primary" data-act="goto-templates">Открыть «Демонстрацию примеров»</button></p></div>';
  }

  ensureWork();
  const artifact = S.artifact;
  const template = (S.templates || []).find((item) => item.id === (artifact.templateId || S.templateId)) || {};

  let html = '';

  html += '<div class="panel"><h2>Сводка</h2>' +
    '<table class="kv">' +
    '<tr><th>Проект</th><td>' + esc(S.title) + ' · тип: ' + esc(S.kindLabel) + '</td></tr>' +
    '<tr><th>Шаблон</th><td><code>' + esc(artifact.templateId || '—') + '</code> · v' + esc(artifact.templateVersion ?? template.version ?? '—') +
      (template.sourceFile ? ' · JSON: <code>Standards/Templates/' + esc(template.sourceFile) + '</code>' : '') + '</td></tr>' +
    '<tr><th>Статус</th><td>' + esc(statusLabel()) + (artifact.approvedAt ? ' · утверждён ' + esc(artifact.approvedAt) : '') + '</td></tr>' +
    '<tr><th>Файл</th><td><code>' + esc(S.choiceFile) + '</code></td></tr>' +
    '</table>' +
    '<p class="hintline">Правка переводит набор в «Устарело» и закрывает buildGate; «Утвердить заново» возвращает разрешение.</p></div>';

  // Программы
  html += '<div class="panel"><h2>Программы (' + W.programs.length + ')</h2><div class="editor-wrap">';
  W.programs.forEach((program, index) => {
    html += '<div class="row-editor" data-arr="programs" data-i="' + index + '">' +
      '<span class="idx">' + (index + 1) + '.</span>' +
      '<input class="name" data-key="name" value="' + esc(program.name) + '" placeholder="Название">' +
      '<input class="num" data-key="temp" value="' + esc(program.temp) + '" placeholder="°C">' +
      '<input class="num" data-key="holdMin" value="' + esc(program.holdMin) + '" placeholder="мин">' +
      '<select class="purge" data-key="purge">' + purgeOptions(program.purge) + '</select>' +
      '<button class="small danger" data-act="del-program" data-i="' + index + '">×</button>' +
      '</div>';
  });
  html += '</div><div class="editor-actions"><button class="ghost" data-act="add-program">+ Программа</button></div></div>';

  // Поля схемы
  html += '<div class="panel"><h2>Поля схемы (' + W.fields.length + ')</h2><div class="editor-wrap">';
  W.fields.forEach((field, index) => {
    html += '<div class="row-editor" data-arr="fields" data-i="' + index + '">' +
      '<input class="id" data-key="id" value="' + esc(field.id) + '" readonly title="id не меняется">' +
      '<input class="name" data-key="label" value="' + esc(field.label) + '" placeholder="Название">' +
      '<select class="type" data-key="type">' +
        FIELD_TYPES.map((type) => '<option' + (field.type === type ? ' selected' : '') + '>' + type + '</option>').join('') +
      '</select>' +
      '<input class="unit" data-key="unit" value="' + esc(field.unit) + '" placeholder="ед.">' +
      '<input class="hint" data-key="hint" value="' + esc(field.hint) + '" placeholder="подсказка">' +
      '<button class="small danger" data-act="del-field" data-i="' + index + '">×</button>' +
      '</div>';
  });
  html += '</div><div class="editor-actions"><button class="ghost" data-act="add-field">+ Поле</button></div></div>';

  // Пресеты продувки
  html += '<div class="panel"><h2>Пресеты продувки (' + W.purges.length + ')</h2><div class="editor-wrap">';
  W.purges.forEach((purge, index) => {
    html += '<div class="row-editor" data-arr="purges" data-i="' + index + '">' +
      '<input class="id" data-key="id" value="' + esc(purge.id) + '" readonly title="id не меняется">' +
      '<input class="name" data-key="name" value="' + esc(purge.name) + '" placeholder="Профиль">' +
      '<input class="num" data-key="cutoff" value="' + esc(purge.cutoff) + '" placeholder="°C">' +
      '<input class="num" data-key="holdMin" value="' + esc(purge.holdMin) + '" placeholder="мин">' +
      '<label class="hintline"><input type="checkbox" data-key="valve"' + (purge.valve ? ' checked' : '') + '> клапан</label>' +
      '<button class="small danger" data-act="del-purge" data-i="' + index + '">×</button>' +
      '</div>';
  });
  html += '</div><div class="editor-actions"><button class="ghost" data-act="add-purge">+ Профиль продувки</button></div></div>';

  // Настройки/этапы/очередь — только чтение
  if ((artifact.settings || []).length > 0) {
    html += '<div class="panel"><h2>Настройки устройства (из шаблона)</h2><table class="kv">';
    artifact.settings.forEach((setting) => {
      html += '<tr><td>' + esc(setting.label) + '</td><td>' + esc(valueText(setting.value)) +
        (setting.unit ? ' ' + esc(setting.unit) : '') + '</td></tr>';
    });
    html += '</table></div>';
  }

  if ((artifact.steps || []).length > 0) {
    html += '<div class="panel"><h2>Этапы цикла (из шаблона)</h2><p>' +
      artifact.steps.map((step) => esc(step.name)).join(' → ') + '</p></div>';
  }

  const artifactQueue = Array.isArray(artifact.queue) ? artifact.queue : (artifact.queueExample || []);
  if (artifactQueue.length > 0) {
    html += '<div class="panel"><h2>Очередь · пример (только чтение)</h2><ol>';
    artifactQueue.forEach((step) => {
      const name = step.kind === 'purge'
        ? 'продувка — ' + esc((W.purges.find((p) => p.id === step.profile) || {}).name || step.profile)
        : 'программа — ' + esc(
            (W.programs.find((p) => p.id === step.programId) ||
             W.programs[(step.programNo || 0) - 1] || {}).name || ('№' + (step.programNo || '?')));
      html += '<li>' + name + '</li>';
    });
    html += '</ol>' + (artifact.queueStale ? '<p class="hintline">Пример очереди помечен как устаревший: номера программ могли измениться.</p>' : '') + '</div>';
  }

  html += '<div class="panel"><div class="editor-actions">' +
    '<button class="primary" data-act="approve-work"' + (busy ? ' disabled' : '') + '>Утвердить заново</button>' +
    '<button data-act="save-work"' + (busy ? ' disabled' : '') + '>Сохранить правку (черновик)</button>' +
    '<button class="ghost" data-act="reload-work">Обновить</button>' +
    '<span class="hintline">Утверждение и сохранение пишут один файл programs.json.</span>' +
    '</div></div>';

  return html;
}

// ─────────────────────────── рендер и события ───────────────────────────

function render() {
  renderShell();
  const tab = currentTab();
  if (!S) {
    $('#content').innerHTML = '<div class="empty">Нет связи со студией: ' + esc(error || 'загрузка…') + '</div>';
    return;
  }

  $('#content').innerHTML = tab === 'working' ? renderWorking() : renderTemplates();
}

async function saveWorking(approve) {
  ensureWork();
  if (W.programs.length === 0) { error = 'Нельзя сохранить набор без программ.'; render(); return; }
  if (W.fields.length === 0) { error = 'Нельзя сохранить набор без полей программы.'; render(); return; }

  const artifact = JSON.parse(JSON.stringify(S.artifact || {}));
  const knownPurges = new Set(W.purges.map((purge) => purge.id));

  artifact.fields = W.fields.map((field) => ({
    id: field.id,
    label: field.label || '',
    type: field.type || 'string',
    unit: field.unit || '',
    hint: field.hint || ''
  }));
  artifact.purgeProfiles = W.purges.map((purge) => ({
    id: purge.id,
    name: purge.name || purge.id,
    cutoff: Number(purge.cutoff) || 0,
    holdMin: Number(purge.holdMin) || 0,
    valve: !!purge.valve
  }));
  artifact.programs = W.programs.map((program, index) => ({
    id: program.id || '',
    no: index + 1,
    name: program.name || ('Программа ' + (index + 1)),
    temp: Number(program.temp) || 0,
    holdMin: Number(program.holdMin) || 0,
    purge: program.purge !== 'default' && knownPurges.has(program.purge) ? program.purge : 'default'
  }));

  await apiPost('/api/programs/save', { artifact, action: approve ? 'approve' : 'save' });
}

function onInput(event) {
  const row = event.target.closest('.row-editor');
  if (!row || !W) return;
  const list = W[row.dataset.arr];
  const item = list && list[Number(row.dataset.i)];
  if (!item) return;

  const key = event.target.dataset.key;
  if (!key) return;

  item[key] = event.target.type === 'checkbox' ? event.target.checked : event.target.value;
  if (key === 'purge' && row.dataset.arr === 'programs') {
    // выбранный профиль меняет только id — перерисовка не нужна
  }
}

function uniqueId(prefix, existing) {
  let index = prefix === 'field' ? newFieldId : newPurgeId;
  const used = new Set(existing.map((item) => item.id));
  let id = prefix + index;
  while (used.has(id)) {
    index += 1;
    id = prefix + index;
  }

  if (prefix === 'field') newFieldId = index + 1; else newPurgeId = index + 1;
  return id;
}

function onClick(event) {
  const tabButton = event.target.closest('.tab');
  if (tabButton) {
    location.hash = tabButton.dataset.tab;
    return;
  }

  const button = event.target.closest('button[data-act]');
  if (!button || busy) return;

  const act = button.dataset.act;
  const index = Number(button.dataset.i);

  if (act === 'open') {
    openTemplate = openTemplate === button.dataset.id ? '' : button.dataset.id;
    render();
    if (openTemplate) {
      const detail = document.querySelector('.detail');
      if (detail) detail.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
    return;
  }

  if (act === 'approve') {
    apiPost('/api/programs/approve', { templateId: button.dataset.id });
    return;
  }

  if (act === 'cancel') {
    if (confirm('Снять выбор шаблона? buildGate снова закроется.')) {
      apiPost('/api/programs/cancel', { templateId: button.dataset.id });
    }
    return;
  }

  if (act === 'goto-templates') {
    location.hash = 'templates';
    return;
  }

  if (act === 'reload-work') {
    load();
    return;
  }

  if (!W && act !== 'save-work' && act !== 'approve-work') return;

  if (act === 'add-program') {
    W.programs.push({ name: '', temp: 121, holdMin: 20, purge: 'default' });
    render();
    return;
  }

  if (act === 'del-program') {
    W.programs.splice(index, 1);
    render();
    return;
  }

  if (act === 'add-field') {
    W.fields.push({ id: uniqueId('field', W.fields), label: '', type: 'string', unit: '', hint: '' });
    render();
    return;
  }

  if (act === 'del-field') {
    W.fields.splice(index, 1);
    render();
    return;
  }

  if (act === 'add-purge') {
    W.purges.push({ id: uniqueId('purge', W.purges), name: '', cutoff: 0, holdMin: 0, valve: false });
    render();
    return;
  }

  if (act === 'del-purge') {
    W.purges.splice(index, 1);
    render();
    return;
  }

  if (act === 'save-work') {
    saveWorking(false);
    return;
  }

  if (act === 'approve-work') {
    saveWorking(true);
  }
}

document.addEventListener('input', onInput);
document.addEventListener('change', onInput);
document.addEventListener('click', onClick);
window.addEventListener('hashchange', render);
$('#reloadBtn').addEventListener('click', load);

load();
