/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Демонстрация цифрового чертежа: блоки проекта autoclave и их связи.
// Данные — снимок project.ir.json (data.js). Код только рисует и реагирует.
'use strict';

const IR = DATA.ir;
const PP = DATA.passports;
const META = DATA.meta;
const CASE_ID = new URLSearchParams(location.search).get('case') || 'autoclave';

// Любой проект, не только автоклав: недостающие секции IR — пустые, а не падение.
IR.logic = IR.logic || [];
IR.hardware = IR.hardware || [];
IR.wires = IR.wires || [];
IR.assembly = IR.assembly || { connections: [], mechanical: [], notes: '' };
IR.assembly.connections = IR.assembly.connections || [];
IR.assembly.mechanical = IR.assembly.mechanical || [];
IR.presets = IR.presets || { items: [] };
IR.presets.items = IR.presets.items || [];
IR.safety = IR.safety || [];
IR.settings = IR.settings || [];
IR.ui = IR.ui || [];

// Группа блока определяется по паспорту, а не по захардкоженному списку id:
// один и тот же чертёж рисует любой проект из IR.
function groupForPassport(passport, fallbackKind) {
  const p = String(passport || '').toLowerCase();
  const has = (...keys) => keys.some((k) => p.includes(k));
  if (has('safety', 'fuse', 'relief', 'mains', 'power', 'psu')) return 'safety';
  if (has('ntc', 'ds18b20', 'dht', 'bme', 'bh1750', 'adc', 'filter', 'calibration', 'scale', 'in_range', 'hysteresis', 'pid')) return 'measure';
  if (has('relay', 'pwm', 'servo', 'heater', 'buzzer', 'lcd', 'ws2812', 'strip')) return 'actuate';
  if (has('button', 'web', '.or', '.and', '.not', '.xor', 'mux')) return 'command';
  if (has('program', 'purge', '.ton', '.tof', '.tp', 'pulse', 'ctu', 'ctd', 'ctud', '.rs', '.sr', 'trig')) return 'control';
  if (has('wifi', 'nvs', 'ntp', 'clock', 'schedule')) return 'service';
  return fallbackKind === 'hardware' ? 'actuate' : 'service';
}

const $ = (s) => document.querySelector(s);
const viewport = $('#viewport');
const canvas = $('#canvas');
const detail = $('#detail');

// ─────────────────────────── справочники ───────────────────────────

const GROUPS = {
  measure:  { title: 'Измерение',  color: '#2563eb' },
  control:  { title: 'Управление', color: '#16a34a' },
  command:  { title: 'Команды',    color: '#0d9488' },
  safety:   { title: 'Защита',     color: '#dc2626' },
  actuate:  { title: 'Исполнение', color: '#d97706' },
  service:  { title: 'Сервис',     color: '#7c3aed' }
};

const LOGIC_GROUP = {
  ntcRead: 'measure', filter1: 'measure', calib1: 'measure',
  program1: 'control', purge1: 'control', hyst1: 'control', pulse1: 'control', andHeat: 'control',
  btnStartLogic: 'command', btnResetLogic: 'command', web1: 'command', orStart: 'command', orReset: 'command',
  safety1: 'safety', andSafety: 'safety',
  relayDrv: 'actuate', buzzerDrv: 'actuate', lcdDrv: 'actuate', orBuzzer: 'actuate',
  wifiDrv: 'service', wifiFallback: 'service', nvsDrv: 'service'
};

const HW_GROUP = {
  ntc1: 'measure', relay1: 'actuate', buzzer1: 'actuate', lcd1: 'actuate',
  btnStart: 'command', btnReset: 'command', wifi1: 'service', nvs1: 'service',
  ls1: 'service', psu1: 'service', mains1: 'safety', fuse1: 'safety', relief1: 'safety', heater1: 'actuate'
};

const ASSEMBLY_COLOR = {
  ntc1: '#2563eb', lcd1: '#d97706', buzzer1: '#d97706', relay1: '#d97706', heater1: '#ea580c',
  btnStart: '#0d9488', btnReset: '#0d9488', wifi1: '#7c3aed', nvs1: '#7c3aed',
  ls1: '#7c3aed', psu1: '#7c3aed', mains1: '#dc2626', fuse1: '#dc2626', relief1: '#dc2626',
  board: '#475569'
};

const KIND_RU = {
  power: 'Питание', ground: 'Земля (GND)', analog: 'Аналоговый', digital: 'Цифровой',
  i2c: 'Шина I2C', mains: 'Сеть 230 В', earth: 'Защитное заземление'
};
const KIND_COLOR = {
  power: '#dc2626', ground: '#475569', analog: '#2563eb', digital: '#16a34a',
  i2c: '#7c3aed', mains: '#ea580c', earth: '#ca8a04'
};

const STEP_RU = { purge: 'продувка', heat: 'нагрев', hold: 'выдержка' };

function fmtDuration(s) {
  if (s == null) return '';
  const m = Math.floor(s / 60), r = s % 60;
  return m > 0 ? m + ' мин' + (r ? ' ' + r + ' с' : '') : s + ' с';
}
function passportName(id) { const p = PP[id]; return p && p.name ? p.name : id; }
function esc(s) {
  return String(s == null ? '' : s).replace(/[&<>"']/g, (c) => (
    { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]
  ));
}
function el(tag, cls, html) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (html != null) n.innerHTML = html;
  return n;
}

// ─────────────────────────── модель графа ───────────────────────────

function portList(declared, used) {
  const out = [];
  const seen = new Set();
  const add = (id) => { if (id && !seen.has(id)) { seen.add(id); out.push(id); } };
  if (Array.isArray(declared)) declared.forEach((p) => add(typeof p === 'string' ? p : p.id));
  else if (declared && typeof declared === 'object') Object.keys(declared).forEach(add);
  used.forEach(add);
  return out;
}

function splitRef(ref) {
  const i = ref.indexOf('.');
  return { b: ref.slice(0, i), p: ref.slice(i + 1) };
}

function buildLogicModel() {
  const nodes = IR.logic.map((b) => ({
    id: b.id, kind: 'logic', raw: b,
    title: passportName(b.passport),
    sub: b.id + ' · ' + b.passport,
    color: (GROUPS[groupForPassport(b.passport, 'logic')] || GROUPS.service).color,
    group: groupForPassport(b.passport, 'logic'),
    ins: [], outs: []
  }));
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const edges = IR.wires.map((w) => {
    const f = splitRef(w.from), t = splitRef(w.to);
    return { id: w.id, from: f, to: t, color: byId.get(f.b) ? byId.get(f.b).color : '#2563eb', raw: w };
  });
  nodes.forEach((n) => {
    const p = PP[n.raw.passport] || {};
    const usedIn = edges.filter((e) => e.to.b === n.id).map((e) => e.to.p);
    const usedOut = edges.filter((e) => e.from.b === n.id).map((e) => e.from.p);
    n.ins = portList(p.inputs, usedIn);
    n.outs = portList(p.outputs, usedOut);
  });
  // привязки логики к оборудованию (componentId)
  const chips = [];
  const bindings = [];
  IR.logic.forEach((b) => {
    const comp = b.parameters && b.parameters.componentId;
    if (!comp) return;
    const hw = IR.hardware.find((h) => h.id === comp);
    if (!hw) return;
    if (!chips.find((c) => c.id === comp)) {
      chips.push({
        id: comp, title: passportName(hw.passport), sub: comp,
        color: (GROUPS[groupForPassport(hw.passport, 'hardware')] || GROUPS.service).color, raw: hw
      });
    }
    bindings.push({ id: 'bind-' + b.id, from: b.id, to: comp });
  });
  return { nodes, edges, chips, bindings };
}

function buildAssemblyModel() {
  const conns = (IR.assembly && IR.assembly.connections) || [];
  const nodes = IR.hardware.map((h) => ({
    id: h.id, kind: 'hardware', raw: h,
    title: passportName(h.passport),
    sub: h.id + ' · ' + h.passport,
    color: ASSEMBLY_COLOR[h.id] || (GROUPS[groupForPassport(h.passport, 'hardware')] || GROUPS.service).color,
    ins: [], outs: []
  }));
  const boardPins = [];
  conns.forEach((c) => {
    [c.from, c.to].forEach((ref) => {
      const r = splitRef(ref);
      if (r.b === 'board' && !boardPins.includes(r.p)) boardPins.push(r.p);
    });
  });
  nodes.push({
    id: 'board', kind: 'board', raw: null,
    title: 'Плата ESP32-S3', sub: 'board · ESP32-S3-DevKitC-1',
    color: ASSEMBLY_COLOR.board || '#64748b', ins: boardPins.slice(), outs: []
  });
  const byId = new Map(nodes.map((n) => [n.id, n]));
  const edges = conns.map((c, i) => {
    const f = splitRef(c.from), t = splitRef(c.to);
    return {
      id: 'a' + (i + 1), from: f, to: t,
      color: KIND_COLOR[c.kind] || '#475569',
      width: c.kind === 'mains' ? 3.6 : 2.6,
      kind: c.kind, raw: c
    };
  });
  nodes.forEach((n) => {
    const usedIn = edges.filter((e) => e.to.b === n.id).map((e) => e.to.p);
    const usedOut = edges.filter((e) => e.from.b === n.id).map((e) => e.from.p);
    if (n.kind === 'board') {
      n.ins = portList([], usedIn);
      n.outs = portList([], usedOut);
      return;
    }
    const p = PP[n.raw.passport] || {};
    // слева — все клеммы компонента (интерфейс), справа — те, что работают как источник
    n.ins = portList(p.terminals, usedIn);
    n.outs = portList([], usedOut);
  });
  return { nodes, edges, chips: [], bindings: [] };
}

// ─────────────────────────── раскладка ───────────────────────────

const BW = 360, GX = 74, PAD = 30, HEADER = 66, PORTH = 26, GY = 30;

function blockHeight(n) {
  const ports = Math.max(n.ins.length, n.outs.length, 1);
  return Math.max(100, HEADER + ports * PORTH + 12);
}
function portY(i) { return HEADER + i * PORTH + PORTH / 2; }

const GROUP_RANK = { measure: 0, control: 1, safety: 2, actuate: 3, service: 4, command: 5 };

function layout(model) {
  const { nodes, edges } = model;
  const idx = new Map(nodes.map((n, i) => [n.id, i]));
  const adj = nodes.map(() => []);
  edges.forEach((e) => {
    const a = idx.get(e.from.b), b = idx.get(e.to.b);
    if (a != null && b != null && a !== b) adj[a].push({ b, e });
  });
  // обход сначала по естественному потоку сигнала: команды и телеметрия замыкают циклы последними
  const rank = (i) => {
    const g = nodes[i].group;
    return g && GROUP_RANK[g] != null ? GROUP_RANK[g] : 9;
  };
  adj.forEach((list) => list.sort((x, y) => rank(x.b) - rank(y.b)));
  // поиск обратных рёбер (циклов) обходом в глубину
  const state = new Array(nodes.length).fill(0);
  const back = new Set();
  const dfs = (u) => {
    state[u] = 1;
    for (const { b, e } of adj[u]) {
      if (state[b] === 1) back.add(e.id);
      else if (state[b] === 0) dfs(b);
    }
    state[u] = 2;
  };
  nodes.forEach((n, i) => { if (state[i] === 0) dfs(i); });

  // слои: самый длинный путь по прямым рёбрам
  const fwd = edges.filter((e) => !back.has(e.id) && idx.has(e.from.b) && idx.has(e.to.b) && e.from.b !== e.to.b);
  const indeg = new Map(nodes.map((n) => [n.id, 0]));
  const out = new Map(nodes.map((n) => [n.id, []]));
  fwd.forEach((e) => {
    indeg.set(e.to.b, indeg.get(e.to.b) + 1);
    out.get(e.from.b).push(e.to.b);
  });
  const layer = new Map(nodes.map((n) => [n.id, 0]));
  const queue = nodes.filter((n) => indeg.get(n.id) === 0).map((n) => n.id);
  while (queue.length) {
    const u = queue.shift();
    for (const v of out.get(u)) {
      layer.set(v, Math.max(layer.get(v), layer.get(u) + 1));
      indeg.set(v, indeg.get(v) - 1);
      if (indeg.get(v) === 0) queue.push(v);
    }
  }
  const layers = [];
  nodes.forEach((n) => {
    const L = layer.get(n.id);
    while (layers.length <= L) layers.push([]);
    layers[L].push(n);
  });

  // упорядочивание внутри слоя: барицентр соседей, 4 прохода
  const pos = new Map();
  const reindex = () => layers.forEach((col) => col.forEach((n, i) => pos.set(n.id, i)));
  reindex();
  const neighbors = new Map(nodes.map((n) => [n.id, []]));
  fwd.forEach((e) => {
    neighbors.get(e.from.b).push(e.to.b);
    neighbors.get(e.to.b).push(e.from.b);
  });
  for (let pass = 0; pass < 4; pass++) {
    const order = pass % 2 === 0 ? layers.map((_, i) => i) : layers.map((_, i) => layers.length - 1 - i);
    for (const L of order) {
      const col = layers[L];
      const bary = new Map(col.map((n) => {
        const ns = neighbors.get(n.id).filter((id) => pos.has(id));
        const v = ns.length ? ns.reduce((s, id) => s + pos.get(id), 0) / ns.length : pos.get(n.id);
        return [n.id, v];
      }));
      col.sort((a, b) => bary.get(a.id) - bary.get(b.id));
      reindex();
    }
  }

  // координаты
  const heights = layers.map((col) => col.reduce((s, n) => s + blockHeight(n), 0) + GY * Math.max(0, col.length - 1));
  const maxH = Math.max(...heights, 100);
  const geo = new Map();
  layers.forEach((col, L) => {
    let y = PAD + (maxH - heights[L]) / 2;
    col.forEach((n) => {
      const h = blockHeight(n);
      geo.set(n.id, { x: PAD + L * (BW + GX), y, w: BW, h });
      y += h + GY;
    });
  });
  const graphBottom = PAD + maxH;
  const backEdges = edges.filter((e) => back.has(e.id));
  const loopZone = backEdges.length ? 44 + backEdges.length * 18 : 0;
  const width = PAD * 2 + layers.length * (BW + GX) - GX;
  const height = graphBottom + loopZone + (model.chips.length ? 130 : 24);
  return { geo, back, backEdges, width, height, graphBottom, loopZone, layers };
}

// ─────────────────────────── отрисовка графа ───────────────────────────

let current = null;      // { view, model, layout, svg, blockEls, edgeEls }
let selection = null;    // { type: 'block'|'edge', id }
let scale = 1;
let flowOn = false;

function markerId(color) { return 'arw-' + color.replace('#', ''); }

function edgePath(e, L, model) {
  const g1 = L.geo.get(e.from.b), g2 = L.geo.get(e.to.b);
  if (!g1 || !g2) return '';
  const n1 = model.nodes.find((n) => n.id === e.from.b);
  const n2 = model.nodes.find((n) => n.id === e.to.b);
  const i1 = Math.max(0, n1.outs.indexOf(e.from.p));
  const i2 = Math.max(0, n2.ins.indexOf(e.to.p));
  const x1 = g1.x + g1.w, y1 = g1.y + portY(i1);
  const x2 = g2.x, y2 = g2.y + portY(i2);
  if (L.back.has(e.id)) {
    const k = L.backEdges.indexOf(e);
    const yLoop = L.graphBottom + 30 + k * 18;
    return `M ${x1} ${y1} C ${x1 + 70} ${yLoop}, ${x2 - 70} ${yLoop}, ${x2} ${y2}`;
  }
  const dx = Math.min(150, Math.max(44, (x2 - x1) * 0.5));
  return `M ${x1} ${y1} C ${x1 + dx} ${y1}, ${x2 - dx} ${y2}, ${x2} ${y2}`;
}

function renderGraph(view) {
  const model = view === 'logic' ? buildLogicModel() : buildAssemblyModel();
  const L = layout(model);
  canvas.className = '';
  canvas.innerHTML = '';
  canvas.style.width = L.width + 'px';
  canvas.style.height = L.height + 'px';

  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('class', 'wires' + (flowOn ? ' flow' : ''));
  svg.setAttribute('width', L.width);
  svg.setAttribute('height', L.height);
  const defs = document.createElementNS(svg.namespaceURI, 'defs');
  const colors = new Set(model.edges.map((e) => e.color));
  colors.add('#64748b');
  colors.add('#dc2626');
  colors.forEach((c) => {
    const m = document.createElementNS(svg.namespaceURI, 'marker');
    m.setAttribute('id', markerId(c));
    m.setAttribute('viewBox', '0 0 10 10');
    m.setAttribute('refX', 9); m.setAttribute('refY', 5);
    m.setAttribute('markerWidth', 7); m.setAttribute('markerHeight', 7);
    m.setAttribute('orient', 'auto-start-reverse');
    const p = document.createElementNS(svg.namespaceURI, 'path');
    p.setAttribute('d', 'M 0 0 L 10 5 L 0 10 z');
    p.setAttribute('fill', c);
    m.appendChild(p);
    defs.appendChild(m);
  });
  svg.appendChild(defs);

  const edgeEls = new Map();
  model.edges.forEach((e) => {
    const p = document.createElementNS(svg.namespaceURI, 'path');
    p.setAttribute('d', edgePath(e, L, model));
    p.setAttribute('stroke', e.color);
    p.setAttribute('marker-end', `url(#${markerId(e.color)})`);
    if (e.width) p.setAttribute('stroke-width', e.width);
    if (L.back.has(e.id) && view === 'logic') {
      p.setAttribute('class', 'feedback');
      p.setAttribute('stroke', '#dc2626');
      p.setAttribute('marker-end', `url(#${markerId('#dc2626')})`);
    }
    const t = document.createElementNS(svg.namespaceURI, 'title');
    const label = view === 'logic'
      ? `${e.id}: ${e.from.b}.${e.from.p} → ${e.to.b}.${e.to.p}`
      : `${KIND_RU[e.kind] || e.kind}: ${e.from.b}.${e.from.p} → ${e.to.b}.${e.to.p}`;
    t.textContent = label;
    p.appendChild(t);
    p.addEventListener('click', (ev) => { ev.stopPropagation(); select('edge', e.id); });
    svg.appendChild(p);
    edgeEls.set(e.id, p);
  });

  // привязки к оборудованию (пунктир вниз к чипам)
  const chipGeo = new Map();
  if (model.chips.length) {
    const chipW = 178, chipH = 62, chipGap = 18;
    const totalW = model.chips.length * chipW + (model.chips.length - 1) * chipGap;
    const startX = Math.max(PAD, (L.width - totalW) / 2);
    const chipY = L.graphBottom + L.loopZone + 34;
    model.chips.forEach((c, i) => {
      chipGeo.set(c.id, { x: startX + i * (chipW + chipGap), y: chipY, w: chipW, h: chipH });
    });
    model.bindings.forEach((b) => {
      const g1 = L.geo.get(b.from), g2 = chipGeo.get(b.to);
      if (!g1 || !g2) return;
      const x1 = g1.x + g1.w / 2, y1 = g1.y + g1.h;
      const x2 = g2.x + g2.w / 2, y2 = g2.y;
      const p = document.createElementNS(svg.namespaceURI, 'path');
      p.setAttribute('d', `M ${x1} ${y1} C ${x1} ${y1 + 50}, ${x2} ${y2 - 50}, ${x2} ${y2}`);
      p.setAttribute('stroke', '#64748b');
      p.setAttribute('class', 'binding');
      p.setAttribute('marker-end', `url(#${markerId('#64748b')})`);
      const t = document.createElementNS(svg.namespaceURI, 'title');
      t.textContent = `привязка: ${b.from} → компонент ${b.to}`;
      p.appendChild(t);
      p.addEventListener('click', (ev) => { ev.stopPropagation(); select('block', b.to); });
      svg.appendChild(p);
      edgeEls.set(b.id, p);
    });
  }
  canvas.appendChild(svg);

  const blockEls = new Map();
  const addBlock = (n, g, isChip) => {
    const d = el('div', 'block' + (isChip ? ' chip' : ''));
    d.style.left = g.x + 'px'; d.style.top = g.y + 'px';
    d.style.width = g.w + 'px';
    if (!isChip) d.style.height = g.h + 'px';
    d.style.borderLeftColor = n.color;
    d.dataset.id = n.id;
    const head = el('div', 'b-head',
      `<div class="b-title">${esc(n.title)}</div><div class="b-sub">${esc(n.sub)}</div>`);
    d.appendChild(head);
    if (!isChip) {
      const ports = el('div', 'b-ports');
      const cin = el('div', 'pcol in');
      n.ins.forEach((p) => {
        const row = el('div', 'port', esc(p));
        row.style.setProperty('--pc', n.color);
        row.title = 'вход: ' + p;
        cin.appendChild(row);
      });
      const cout = el('div', 'pcol out');
      n.outs.forEach((p) => {
        const row = el('div', 'port', esc(p));
        row.style.setProperty('--pc', n.color);
        row.title = 'выход: ' + p;
        cout.appendChild(row);
      });
      ports.appendChild(cin); ports.appendChild(cout);
      d.appendChild(ports);
    }
    d.addEventListener('click', (ev) => { ev.stopPropagation(); select('block', n.id); });
    canvas.appendChild(d);
    blockEls.set(n.id, d);
  };
  model.nodes.forEach((n) => addBlock(n, L.geo.get(n.id), false));
  model.chips.forEach((c) => addBlock(c, chipGeo.get(c.id), true));

  current = { view, model, layout: L, svg, blockEls, edgeEls, chipGeo };
  selection = null;
  applyOverrides();
  bindBlockDrag();
  applyHighlight();
  renderDetailDefault();
  applyScale();
  renderLegend(view);
  $('#zoomTools').style.display = '';
}

// ─────────────────────────── подсветка и детали ───────────────────────────

function select(type, id) {
  selection = { type, id };
  applyHighlight();
  if (type === 'block') renderDetailBlock(id);
  else renderDetailEdge(id);
  scrollToSelection();
}

function scrollToSelection() {
  if (!current || current.view === 'programs' || !selection) return;
  let target = null;
  if (selection.type === 'block') {
    target = current.layout.geo.get(selection.id) || current.chipGeo.get(selection.id);
  } else {
    const e = current.model.edges.find((x) => x.id === selection.id);
    const b = current.model.bindings.find((x) => x.id === selection.id);
    const bid = e ? e.from.b : (b ? b.from : null);
    if (bid) target = current.layout.geo.get(bid);
  }
  if (!target) return;
  const left = target.x * scale - (viewport.clientWidth - target.w * scale) / 2;
  const top = target.y * scale - (viewport.clientHeight - target.h * scale) / 2;
  viewport.scrollTo({ left: Math.max(0, left), top: Math.max(0, top), behavior: 'smooth' });
}

function clearSelection() {
  selection = null;
  applyHighlight();
  renderDetailDefault();
}

function applyHighlight() {
  if (!current || current.view === 'programs') return;
  const { model, blockEls, edgeEls } = current;
  const keepBlocks = new Set();
  const keepEdges = new Set();
  if (selection) {
    if (selection.type === 'block') {
      keepBlocks.add(selection.id);
      model.edges.forEach((e) => {
        if (e.from.b === selection.id || e.to.b === selection.id) {
          keepEdges.add(e.id); keepBlocks.add(e.from.b); keepBlocks.add(e.to.b);
        }
      });
      model.bindings.forEach((b) => {
        if (b.from === selection.id || b.to === selection.id) {
          keepEdges.add(b.id); keepBlocks.add(b.from); keepBlocks.add(b.to);
        }
      });
    } else {
      const e = model.edges.find((x) => x.id === selection.id);
      const b = model.bindings.find((x) => x.id === selection.id);
      if (e) { keepEdges.add(e.id); keepBlocks.add(e.from.b); keepBlocks.add(e.to.b); }
      if (b) { keepEdges.add(b.id); keepBlocks.add(b.from); keepBlocks.add(b.to); }
    }
  }
  blockEls.forEach((d, id) => {
    d.classList.toggle('dim', !!selection && !keepBlocks.has(id));
    d.classList.toggle('selected', !!selection && selection.type === 'block' && selection.id === id);
  });
  edgeEls.forEach((p, id) => {
    p.classList.toggle('dim', !!selection && !keepEdges.has(id));
    p.classList.toggle('hl', !!selection && keepEdges.has(id));
  });
}

function chipsHtml(items) {
  return '<div class="chips">' + items.map((c) =>
    `<span class="chip-tag${c.color ? ' color' : ''}"${c.color ? ` style="background:${c.color}"` : ''}>${esc(c.text)}</span>`
  ).join('') + '</div>';
}

function connButton(dir, text, goto) {
  return `<button class="conn" data-goto="${esc(goto)}"><span class="dir">${dir}</span> ${esc(text)}</button>`;
}

function renderDetailBlock(id) {
  const { model, view } = current;
  const n = model.nodes.find((x) => x.id === id) || model.chips.find((x) => x.id === id);
  if (!n) { renderDetailDefault(); return; }
  const raw = n.raw;
  const pp = raw ? PP[raw.passport] : null;
  const isChip = model.chips.some((c) => c.id === id);
  let html = `<h2>${esc(n.title)}</h2>`;
  const tags = [{ text: id }];
  if (n.group && GROUPS[n.group]) tags.push({ text: GROUPS[n.group].title, color: GROUPS[n.group].color });
  if (raw) tags.push({ text: raw.passport });
  tags.push({ text: n.kind === 'logic' ? 'блок логики' : (n.kind === 'board' ? 'плата' : 'компонент') });
  html += chipsHtml(tags);

  if (isChip) {
    if (pp && pp.human) {
      html += '<div class="human">' +
        (pp.human.problem ? `<p><b>Зачем:</b> ${esc(pp.human.problem)}</p>` : '') +
        (pp.human.how ? `<p><b>Как работает:</b> ${esc(pp.human.how)}</p>` : '') +
        (pp.human.tip ? `<p><b>Совет:</b> ${esc(pp.human.tip)}</p>` : '') + '</div>';
    }
    if (raw && raw.parameters && Object.keys(raw.parameters).length) {
      html += '<h3>Параметры</h3><table class="kv">' +
        Object.entries(raw.parameters).map(([k, v]) =>
          `<tr><td>${esc(k)}</td><td>${esc(typeof v === 'object' ? JSON.stringify(v) : v)}</td></tr>`).join('') +
        '</table>';
    }
    model.bindings.filter((b) => b.to === id).forEach((b) => {
      html += connButton('⚙', 'управляется блоком ' + b.from, b.from);
    });
    html += '<p class="note">Физический компонент. Монтажные соединения — во вкладке «Монтаж · оборудование».</p>';
    detail.innerHTML = html;
    detail.querySelectorAll('[data-goto]').forEach((b) =>
      b.addEventListener('click', () => select('block', b.dataset.goto)));
    return;
  }

  if (pp && pp.human) {
    html += '<div class="human">' +
      (pp.human.problem ? `<p><b>Зачем:</b> ${esc(pp.human.problem)}</p>` : '') +
      (pp.human.how ? `<p><b>Как работает:</b> ${esc(pp.human.how)}</p>` : '') +
      (pp.human.tip ? `<p><b>Совет:</b> ${esc(pp.human.tip)}</p>` : '') + '</div>';
  }

  if (raw && raw.parameters && Object.keys(raw.parameters).length) {
    html += '<h3>Параметры</h3><table class="kv">' +
      Object.entries(raw.parameters).map(([k, v]) =>
        `<tr><td>${esc(k)}</td><td>${esc(typeof v === 'object' ? JSON.stringify(v) : v)}</td></tr>`).join('') +
      '</table>';
  }

  if (view === 'logic') {
    const ins = model.edges.filter((e) => e.to.b === id);
    const outs = model.edges.filter((e) => e.from.b === id);
    const binds = model.bindings.filter((b) => b.from === id || b.to === id);
    if (ins.length) {
      html += '<h3>Входы (' + ins.length + ')</h3>' +
        ins.map((e) => connButton('←', `${e.from.b}.${e.from.p} → ${e.to.p}`, e.from.b)).join('');
    }
    if (outs.length) {
      html += '<h3>Выходы (' + outs.length + ')</h3>' +
        outs.map((e) => connButton('→', `${e.from.p} → ${e.to.b}.${e.to.p}`, e.to.b)).join('');
    }
    binds.forEach((b) => {
      html += b.from === id
        ? connButton('⚙', 'привязан к компоненту ' + b.to, b.to)
        : connButton('⚙', 'управляется блоком ' + b.from, b.from);
    });
    if (!ins.length && !outs.length) html += '<p class="note">Связей нет — блок стоит с дефолтными входами.</p>';
  } else {
    const cs = model.edges.filter((e) => e.from.b === id || e.to.b === id);
    if (cs.length) {
      html += '<h3>Монтажные соединения (' + cs.length + ')</h3>' +
        cs.map((e) => {
          const other = e.from.b === id ? e.to.b : e.from.b;
          const txt = `${e.from.b}.${e.from.p} → ${e.to.b}.${e.to.p} · ${KIND_RU[e.kind] || e.kind}`;
          return connButton('↔', txt, other);
        }).join('');
    }
    const mech = (IR.assembly.mechanical || []).filter((m) => m.component === id);
    mech.forEach((m) => { html += `<p class="note">Механика: ${esc(m.note)}</p>`; });
    if (raw && raw.requirements && raw.requirements.length) {
      html += '<h3>Требования</h3>' + chipsHtml(raw.requirements.map((r) => ({ text: r })));
    }
  }
  detail.innerHTML = html;
  detail.querySelectorAll('[data-goto]').forEach((b) =>
    b.addEventListener('click', () => select('block', b.dataset.goto)));
}

function renderDetailEdge(id) {
  const { model, view } = current;
  const e = model.edges.find((x) => x.id === id);
  if (!e) {
    const b = model.bindings.find((x) => x.id === id);
    if (b) {
      detail.innerHTML = `<h2>Привязка к железу</h2>` +
        chipsHtml([{ text: b.from }, { text: b.to }]) +
        `<p>Блок логики <b>${esc(b.from)}</b> работает с физическим компонентом <b>${esc(b.to)}</b> (параметр componentId).</p>` +
        connButton('→', 'открыть блок ' + b.from, b.from) +
        connButton('⚙', 'открыть компонент ' + b.to, b.to);
      detail.querySelectorAll('[data-goto]').forEach((btn) =>
        btn.addEventListener('click', () => select('block', btn.dataset.goto)));
    }
    return;
  }
  const isBack = current.layout.back.has(id);
  let html = `<h2>${view === 'logic' ? 'Сигнальная связь' : 'Монтажное соединение'} ${esc(e.id)}</h2>`;
  html += chipsHtml([{ text: e.from.b + '.' + e.from.p }, { text: '→' }, { text: e.to.b + '.' + e.to.p }]);
  if (view === 'assembly') {
    html += `<p><b>Тип:</b> <span style="color:${e.color};font-weight:700">${esc(KIND_RU[e.kind] || e.kind)}</span></p>`;
  } else {
    html += `<p>Выход <b>${esc(e.from.b)}.${esc(e.from.p)}</b> блока «${esc(passportName((model.nodes.find((n) => n.id === e.from.b) || {}).raw?.passport))}» идёт во вход <b>${esc(e.to.b)}.${esc(e.to.p)}</b> блока «${esc(passportName((model.nodes.find((n) => n.id === e.to.b) || {}).raw?.passport))}».</p>`;
    if (isBack) html += '<p class="note">Красный пунктир — обратная связь: это цикл в графе (например, программа ↔ продувка). Для раскладки он разрывается, в прошивке работает как есть.</p>';
  }
  html += connButton('→', 'открыть ' + e.from.b, e.from.b) + connButton('→', 'открыть ' + e.to.b, e.to.b);
  detail.innerHTML = html;
  detail.querySelectorAll('[data-goto]').forEach((b) =>
    b.addEventListener('click', () => select('block', b.dataset.goto)));
}

function renderDetailDefault() {
  const c = META.counts;
  detail.innerHTML = `
    <h2>Проект «${esc(IR.title)}»</h2>
    ${chipsHtml([{ text: 'caseId: ' + IR.caseId }, { text: IR.board ? IR.board.id : '' }, { text: 'статус: ' + (IR.status || '—') }])}
    <p>Это цифровой чертёж проекта: <b>${c.logic} блока логики</b>, <b>${c.hardware} компонентов</b>,
    <b>${c.wires} сигнальных связей</b> и <b>${c.assembly} монтажных соединений</b>.</p>
    <h3>Как читать</h3>
    <p>• Слева направо — путь сигнала: датчик → обработка → управление → исполнение. Схема шире экрана — прокручивайте вправо.</p>
    <p>• Клик по блоку — подсветка его связей и карточка с параметрами; экран сам переезжает к блоку.</p>
    <p>• Клик по проводу — что куда идёт. Красный пунктир — обратная связь (цикл).</p>
    <p>• Серый пунктир вниз — привязка блока логики к физическому компоненту.</p>
    <p>• Кнопки в карточке («← источник», «→ приёмник») переносят к соседнему блоку.</p>
    <p>• «Вписать» — обзор всей схемы целиком; «− / +» — масштаб.</p>
    <p>• «Монтаж» — физическая схема: питание, земля, шины, сеть 230 В.</p>
    <h3>Данные</h3>
    <p class="note">Данные: project.ir.json проекта «${esc(IR.title || META.title || '')}» (${esc(META.generatedAt || '')}, студия ${esc(META.studioVersion)}).
    Чертёж только показывает данные — ничего не генерирует и не прошивает.</p>
    <p class="note">${esc(IR.assembly.notes || '')}</p>`;
}

// ─────────────────────────── вид «Программы и защиты» ───────────────────────────

function renderPrograms() {
  canvas.className = 'programs';
  canvas.style.width = '';
  canvas.style.height = '';
  $('#zoomTools').style.display = 'none';

  // Живые данные проекта: программы и настройки — из шаблонов, страницы — из panel.json.
  const live = DATA.live || {};
  const programsFile = live.programs || null;
  const settingsFile = live.deviceSettings || null;
  const panel = live.panel || null;

  const livePrograms = (programsFile && Array.isArray(programsFile.programs)) ? programsFile.programs : [];
  const profiles = (programsFile && Array.isArray(programsFile.purgeProfiles)) ? programsFile.purgeProfiles : [];
  const profileName = (id) => {
    const found = profiles.find((p) => String(p.id) === String(id));
    return found ? (found.name || found.id) : String(id || '');
  };

  let rows = [];
  if (livePrograms.length) {
    rows = livePrograms.map((p, i) => ({
      id: p.id || ('p' + (i + 1)),
      name: p.name || p.id || ('Программа ' + (i + 1)),
      temp: p.temp,
      holdMin: p.holdMin,
      purgeText: p.purge ? profileName(p.purge) : 'без продувки',
      steps: []
    }));
  } else {
    rows = ((IR.presets && IR.presets.items) || []).map((p, i) => ({
      id: p.id || ('p' + (i + 1)),
      name: p.name || p.id,
      temp: p.temperatureC,
      holdMin: p.durationSeconds != null ? Math.round(p.durationSeconds / 60) : null,
      purgeText: p.purge ? ('продувка ' + p.purgeTemperatureC + ' °C / ' + p.purgeSeconds + ' с') : 'без продувки',
      steps: p.steps || []
    }));
  }

  let html = '<div class="prog-section"><h2>Программы и очередь (' + rows.length + ')</h2>';
  if (!rows.length) {
    html += '<p class="note">В шаблоне программ нет ни одной программы.</p>';
  } else {
    html += '<div class="preset-grid">';
    rows.forEach((p) => {
      html += `<div class="preset">
        <h3>${esc(p.name)} <span class="pid">${esc(p.id)}</span></h3>
        <div class="badges">
          ${p.temp != null ? `<span class="badge hot">${esc(p.temp)} °C</span>` : ''}
          ${p.holdMin != null ? `<span class="badge">${esc(p.holdMin)} мин</span>` : ''}
          <span class="badge">${esc(p.purgeText)}</span>
        </div>` +
        (p.steps && p.steps.length ? `<div class="steps">` + p.steps.map((s, i) => {
          let txt = STEP_RU[s.type] || s.type;
          if (s.targetC != null) txt += ' ' + s.targetC + '°';
          if (s.seconds != null) txt += ' / ' + fmtDuration(s.seconds);
          return (i ? '<span class="step-arrow">→</span>' : '') + `<span class="step">${esc(txt)}</span>`;
        }).join('') + '</div>' : '') + '</div>';
    });
    html += '</div>';
  }

  const groups = (programsFile && Array.isArray(programsFile.groups)) ? programsFile.groups : [];
  if (groups.length) {
    const nameOf = (id) => { const p = rows.find((x) => String(x.id) === String(id)); return p ? p.name : id; };
    html += '<h3>Группы (' + groups.length + ')</h3><div class="web-pages">' + groups.map((g) =>
      `<div class="web-page"><h4>${esc(g.name || g.id)}</h4><div class="field-chips">${(g.programIds || []).map((id) => `<span class="field-chip">${esc(nameOf(id))}</span>`).join('')}</div></div>`
    ).join('') + '</div>';
  }

  const queue = (programsFile && Array.isArray(programsFile.queue)) ? programsFile.queue : [];
  if (queue.length) {
    const nameOf = (id) => { const p = rows.find((x) => String(x.id) === String(id)); return p ? p.name : id; };
    html += '<h3>Очередь запуска (' + queue.length + ')</h3><div class="steps">' + queue.map((step, i) =>
      (i ? '<span class="step-arrow">→</span>' : '') + `<span class="step">${esc(nameOf(step.programId || step.id))}</span>`
    ).join('') + '</div>';
  }
  html += '</div>';

  html += '<div class="prog-section"><h2>Аварийные защиты (' + (IR.safety || []).length + ')</h2><div class="safety-list">' +
    (IR.safety || []).map((s) => `<div class="safety-item"><span class="sid">${esc(s.id)}</span>${esc(s.note || '')}<span class="impl">${esc(s.implementation || '')}</span></div>`).join('') + '</div></div>';

  const liveSettings = (settingsFile && Array.isArray(settingsFile.settings)) ? settingsFile.settings : null;
  html += '<div class="prog-section"><h2>Настройки устройства (' + (liveSettings ? liveSettings.length : (IR.settings || []).length) + ')</h2>';
  if (liveSettings) {
    html += '<table class="kv"><tr><td><b>Поле</b></td><td><b>Тип и диапазон</b></td><td><b>Значение</b></td></tr>' +
      liveSettings.map((s) => {
        const value = s.type === 'select'
          ? String(s.value == null ? '—' : s.value)
          : (s.value == null ? '—' : String(s.value) + (s.unit ? ' ' + s.unit : ''));
        const range = s.type === 'number'
          ? (s.min != null || s.max != null ? ' · ' + (s.min != null ? s.min : '—') + '…' + (s.max != null ? s.max : '—') + ' шаг ' + (s.step != null ? s.step : 1) : '')
          : '';
        return `<tr><td>${esc(s.label || s.tag)} <span class="pid">${esc(s.tag)}</span></td><td>${esc(s.type || 'number')}${esc(range)}</td><td>${esc(value)}</td></tr>`;
      }).join('') + '</table>';
  } else {
    html += '<table class="kv">' + (IR.settings || []).map((s) => `<tr><td>${esc(s.id)}</td><td>${esc(s.value === '' || s.value == null ? '—' : s.value)}</td></tr>`).join('') + '</table>';
  }
  html += '</div>';

  const lcd = (IR.ui || []).find((u) => u.id === 'lcd-layout');
  const pageOrder = (panel && Array.isArray(panel.pageOrder)) ? panel.pageOrder : [];
  const pages = pageOrder.map((id) => panel.pages && panel.pages[id]).filter(Boolean);
  const web = (IR.ui || []).find((u) => u.id === 'web-dashboard');
  html += '<div class="prog-section"><h2>Экраны</h2>';
  if (lcd) html += `<p>Экран LCD 1602:</p><div class="lcd">${esc((lcd.lines || []).join('\n'))}</div>`;
  if (pages.length) {
    html += `<p>Веб-панель: ${pages.length} страниц (panel.json):</p><div class="web-pages">` +
      pages.map((pg) => {
        const widgets = (pg.widgets || []).map((w) => {
          const label = (w.props && (w.props.title || w.props.label || w.props.name)) || w.type;
          return `<span class="field-chip">${esc(w.type)}${label && label !== w.type ? ': ' + esc(label) : ''}</span>`;
        });
        return `<div class="web-page"><h4>${esc(pg.name || pg.title || pg.id)}</h4><div class="field-chips">${widgets.join('') || '<span class="field-chip">пусто</span>'}</div></div>`;
      }).join('') + '</div>';
  } else if (web) {
    html += '<p>Веб-панель (страницы):</p><div class="web-pages">' +
      (web.pages || []).map((pg) => `<div class="web-page"><h4>${esc(pg.title)}</h4><div class="field-chips">${(pg.fields || []).map((f) => `<span class="field-chip">${esc(f)}</span>`).join('')}</div></div>`).join('') + '</div>';
  }
  html += '</div>';

  canvas.innerHTML = html;
  current = { view: 'programs' };
  selection = null;
  renderDetailDefault();
  renderLegend('programs');
}

// ─────────────────────────── легенда, масштаб, инструменты ───────────────────────────

function renderLegend(view) {
  const lg = $('#legend');
  if (view === 'logic') {
    lg.innerHTML = Object.values(GROUPS).map((g) =>
      `<span class="lg"><span class="box" style="background:${g.color}"></span>${g.title}</span>`).join('') +
      '<span class="lg"><span class="sw dash" style="border-color:#dc2626"></span>обратная связь (цикл)</span>' +
      '<span class="lg"><span class="sw dash" style="border-color:#64748b"></span>привязка к компоненту</span>';
  } else if (view === 'assembly') {
    lg.innerHTML = Object.entries(KIND_RU).map(([k, t]) =>
      `<span class="lg"><span class="sw" style="border-color:${KIND_COLOR[k]};${k === 'mains' ? 'border-top-width:5px' : ''}"></span>${t}</span>`).join('');
  } else {
    lg.innerHTML = '<span class="lg">Живые данные: программы и настройки — из шаблонов TemplateBuilder, страницы — из panel.json.</span>';
  }
}


// ─────────────────── раскладка, панорамирование, drag и экспорт ───────────────────

let layoutOverrides = {};
let layoutSaveTimer = 0;

function layoutKey() { return 'sia-drawing-layout:' + CASE_ID; }

async function loadLayout() {
  try {
    const response = await fetch('/api/ir-blocks/layout?case=' + encodeURIComponent(CASE_ID), { cache: 'no-store' });
    if (response.ok) {
      const data = await response.json();
      layoutOverrides = (data && data.nodes) || {};
      return;
    }
  } catch (e) {}
  try { layoutOverrides = JSON.parse(localStorage.getItem(layoutKey()) || '{}') || {}; }
  catch (e) { layoutOverrides = {}; }
}

function persistLayout() {
  try { localStorage.setItem(layoutKey(), JSON.stringify(layoutOverrides)); } catch (e) {}
  clearTimeout(layoutSaveTimer);
  layoutSaveTimer = setTimeout(() => {
    fetch('/api/ir-blocks/layout?case=' + encodeURIComponent(CASE_ID), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ nodes: layoutOverrides })
    }).catch(() => {});
  }, 500);
}

function resetLayout() {
  layoutOverrides = {};
  persistLayout();
  if (current && current.view !== 'programs') renderGraph(current.view);
}

function canvasExtent() {
  let w = current.layout.width, h = current.layout.height;
  current.layout.geo.forEach((g) => {
    w = Math.max(w, g.x + g.w + PAD);
    h = Math.max(h, g.y + g.h + PAD);
  });
  return { w: Math.round(w), h: Math.round(h) };
}

function refreshWires() {
  if (!current || current.view === 'programs') return;
  const L = current.layout, model = current.model;
  model.edges.forEach((e) => {
    const node = current.edgeEls.get(e.id);
    const d = edgePath(e, L, model);
    if (node && d) node.setAttribute('d', d);
  });
  model.bindings.forEach((b) => {
    const node = current.edgeEls.get(b.id);
    const g1 = L.geo.get(b.from), g2 = current.chipGeo.get(b.to);
    if (!node || !g1 || !g2) return;
    const x1 = g1.x + g1.w / 2, y1 = g1.y + g1.h;
    const x2 = g2.x + g2.w / 2, y2 = g2.y;
    node.setAttribute('d', `M ${x1} ${y1} C ${x1} ${y1 + 50}, ${x2} ${y2 - 50}, ${x2} ${y2}`);
  });
}

function applyOverrides() {
  if (!current || current.view === 'programs') return;
  Object.entries(layoutOverrides).forEach(([id, point]) => {
    const g = current.layout.geo.get(id);
    if (!g || !point || !isFinite(point.x) || !isFinite(point.y)) return;
    g.x = Number(point.x);
    g.y = Number(point.y);
  });
  current.blockEls.forEach((element, id) => {
    const g = current.layout.geo.get(id);
    if (!g) return;
    element.style.left = g.x + 'px';
    element.style.top = g.y + 'px';
  });
  const extent = canvasExtent();
  canvas.style.width = extent.w + 'px';
  canvas.style.height = extent.h + 'px';
  if (current.svg) {
    current.svg.setAttribute('width', extent.w);
    current.svg.setAttribute('height', extent.h);
  }
  refreshWires();
}

function bindBlockDrag() {
  if (!current || current.view === 'programs') return;
  current.blockEls.forEach((element, id) => {
    if (element.classList.contains('chip')) return;
    element.addEventListener('mousedown', (event) => {
      if (event.button !== 0) return;
      const g = current.layout.geo.get(id);
      if (!g) return;
      event.preventDefault();
      event.stopPropagation();
      const startX = event.clientX, startY = event.clientY;
      const originX = g.x, originY = g.y;
      const move = (ev) => {
        g.x = Math.max(0, originX + (ev.clientX - startX) / scale);
        g.y = Math.max(0, originY + (ev.clientY - startY) / scale);
        element.style.left = g.x + 'px';
        element.style.top = g.y + 'px';
        refreshWires();
      };
      const up = () => {
        document.removeEventListener('mousemove', move);
        document.removeEventListener('mouseup', up);
        layoutOverrides[id] = { x: Math.round(g.x), y: Math.round(g.y) };
        persistLayout();
        applyOverrides();
      };
      document.addEventListener('mousemove', move);
      document.addEventListener('mouseup', up);
    });
  });
}

function bindPan() {
  // Панорамирование — только правой кнопкой (удерживая). Левая на пустом
  // месте снимает выделение с блока.
  viewport.addEventListener('contextmenu', (event) => event.preventDefault());
  viewport.addEventListener('mousedown', (event) => {
    if (event.button !== 2) return;
    // Тянем холст правой кнопкой из любой точки, в том числе когда курсор
    // оказался над блоком или проводом.
    event.preventDefault();
    const startX = event.clientX, startY = event.clientY;
    const left = viewport.scrollLeft, top = viewport.scrollTop;
    viewport.classList.add('panning');
    const move = (ev) => {
      viewport.scrollLeft = left - (ev.clientX - startX);
      viewport.scrollTop = top - (ev.clientY - startY);
    };
    const up = () => {
      viewport.classList.remove('panning');
      document.removeEventListener('mousemove', move);
      document.removeEventListener('mouseup', up);
    };
    document.addEventListener('mousemove', move);
    document.addEventListener('mouseup', up);
  });
}

function bindWheelZoom() {
  viewport.addEventListener('wheel', (event) => {
    if (!current || current.view === 'programs') return;
    event.preventDefault();
    const rect = viewport.getBoundingClientRect();
    const px = event.clientX - rect.left + viewport.scrollLeft;
    const py = event.clientY - rect.top + viewport.scrollTop;
    const before = scale;
    scale = Math.min(2.5, Math.max(0.25, scale * (event.deltaY < 0 ? 1.12 : 1 / 1.12)));
    applyScale();
    viewport.scrollLeft = px * (scale / before) - (event.clientX - rect.left);
    viewport.scrollTop = py * (scale / before) - (event.clientY - rect.top);
  }, { passive: false });
}

function xmlEscape(value) {
  return String(value == null ? '' : value)
    .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

// Экспорт — «на бумагу»: белый фон, тёмные линии и текст. Цвет провода берём
// из экрана, но затемняем: на белом светлые тона теряются.
function exportInk(color) {
  if (!/^#[0-9a-f]{6}$/i.test(color || '')) return '#475569';
  const n = parseInt(color.slice(1), 16);
  const darken = (v) => Math.round(v * 0.62);
  return `rgb(${darken((n >> 16) & 255)},${darken((n >> 8) & 255)},${darken(n & 255)})`;
}

function buildExportSvg(mode) {
  const dark = mode === 'dark';
  const lightForm = mode === 'light';
  const print = !dark && !lightForm;
  const extent = canvasExtent();
  const L = current.layout, model = current.model;
  const parts = [];
  const bg = dark ? '#0b1220' : '#ffffff';
  const blockFill = dark ? '#0e1626' : '#f8fafc';
  const blockStroke = dark ? '#1e2b40' : '#cbd5e1';
  const blockWidth = dark ? 1.5 : (print ? 8 : 2);
  const titleColor = dark ? '#e6edf7' : '#0f172a';
  const subColor = dark ? '#93a4bd' : '#475569';
  const wireWidth = dark ? 2 : (print ? 8 : 2);
  const wireDash = print ? '10 8' : '7 6';
  const bindColor = dark ? '#64748b' : '#94a3b8';
  const bindWidth = dark ? 2 : (print ? 8 : 2);
  const bindDash = print ? '10 12' : '3 6';
  const fontTitle = print ? 20 : 15;
  const fontSub = print ? 14 : 11;
  const fontPort = print ? 13 : 10;
  const textX = print ? 26 : 16;
  parts.push(`<svg xmlns="http://www.w3.org/2000/svg" width="${extent.w}" height="${extent.h}" viewBox="0 0 ${extent.w} ${extent.h}">`);
  parts.push(`<rect width="100%" height="100%" fill="${bg}"/>`);
  model.edges.forEach((e) => {
    const d = edgePath(e, L, model);
    if (!d) return;
    const color = L.back.has(e.id) ? '#dc2626' : (dark ? e.color : exportInk(e.color));
    parts.push(`<path d="${d}" fill="none" stroke="${color}" stroke-width="${wireWidth}"${L.back.has(e.id) ? ` stroke-dasharray="${wireDash}"` : ''}/>`);
  });
  model.bindings.forEach((b) => {
    const g1 = L.geo.get(b.from), g2 = current.chipGeo.get(b.to);
    if (!g1 || !g2) return;
    const x1 = g1.x + g1.w / 2, y1 = g1.y + g1.h;
    const x2 = g2.x + g2.w / 2, y2 = g2.y;
    parts.push(`<path d="M ${x1} ${y1} C ${x1} ${y1 + 50}, ${x2} ${y2 - 50}, ${x2} ${y2}" fill="none" stroke="${bindColor}" stroke-width="${bindWidth}" stroke-dasharray="${bindDash}"/>`);
  });
  current.blockEls.forEach((element, id) => {
    const g = L.geo.get(id) || current.chipGeo.get(id);
    const n = model.nodes.find((x) => x.id === id) || model.chips.find((x) => x.id === id);
    if (!g || !n) return;
    parts.push('<g>');
    parts.push(`<rect x="${g.x}" y="${g.y}" width="${g.w}" height="${g.h}" rx="12" fill="${blockFill}" stroke="${blockStroke}" stroke-width="${blockWidth}"/>`);
    if (print) {
      parts.push(`<rect x="${g.x + 10}" y="${g.y + 10}" width="6" height="${g.h - 20}" rx="3" fill="${exportInk(n.color || '#64748b')}"/>`);
    } else {
      const stripe = dark ? (n.color || '#64748b') : exportInk(n.color || '#64748b');
      parts.push(`<rect x="${g.x}" y="${g.y}" width="5" height="${g.h}" rx="2" fill="${stripe}"/>`);
    }
    parts.push(`<text x="${g.x + textX}" y="${g.y + 26}" fill="${titleColor}" font-family="Segoe UI, sans-serif" font-size="${fontTitle}" font-weight="700">${xmlEscape(n.title)}</text>`);
    parts.push(`<text x="${g.x + textX}" y="${g.y + 44}" fill="${subColor}" font-family="Segoe UI, sans-serif" font-size="${fontSub}">${xmlEscape(n.sub || '')}</text>`);
    if (Array.isArray(n.ins)) {
      n.ins.forEach((p, i) => {
        const y = g.y + portY(i) + 4;
        parts.push(`<text x="${g.x + textX}" y="${y}" fill="${subColor}" font-family="Segoe UI, sans-serif" font-size="${fontPort}">${xmlEscape(p)}</text>`);
      });
      n.outs.forEach((p, i) => {
        const y = g.y + portY(i) + 4;
        parts.push(`<text x="${g.x + g.w - 12}" y="${y}" text-anchor="end" fill="${subColor}" font-family="Segoe UI, sans-serif" font-size="${fontPort}">${xmlEscape(p)}</text>`);
      });
    }
    parts.push('</g>');
  });
  parts.push('</svg>');
  return parts.join('');
}

function downloadBlob(name, blob) {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = name;
  document.body.appendChild(link);
  link.click();
  setTimeout(() => { URL.revokeObjectURL(link.href); link.remove(); }, 1200);
}

function exportStamp() {
  const d = new Date();
  const p = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}_${p(d.getHours())}-${p(d.getMinutes())}-${p(d.getSeconds())}`;
}

// Короткая плашка «сохранено» — не перекрывает студию и не мешает кликам.
// Текст и путь приходят от студии после реального завершения записи файла.
function showExportToast(text, dir) {
  let toast = document.getElementById('exportToast');
  if (!toast) {
    toast = document.createElement('div');
    toast.id = 'exportToast';
    document.body.appendChild(toast);
  }
  toast.innerHTML = '<span>' + text + '</span>' + (dir ? '<a href="#" class="toast-open">Открыть папку</a>' : '');
  const open = toast.querySelector('.toast-open');
  if (open && dir) {
    open.addEventListener('click', (e) => {
      e.preventDefault();
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage({ type: 'open-exports', path: dir });
      }
    });
  }
  toast.classList.add('show');
  clearTimeout(showExportToast.timer);
  showExportToast.timer = setTimeout(() => toast.classList.remove('show'), 8000);
}

let exportMessagingReady = false;
function initExportMessaging() {
  if (exportMessagingReady || !window.chrome || !window.chrome.webview) return;
  exportMessagingReady = true;
  window.chrome.webview.addEventListener('message', (ev) => {
    const d = ev.data || {};
    if (d.type === 'export-saved') {
      const path = d.path || '';
      const dir = path.replace(/[\\/][^\\/]+$/, '');
      showExportToast('Сохранено: ' + path, dir);
    } else if (d.type === 'export-failed') {
      showExportToast('Не сохранено: ' + (d.error || 'ошибка'), '');
    }
  });
}

function exportSvg() {
  if (!current || current.view === 'programs') return;
  const name = `digital-drawing-${CASE_ID}-2-${exportStamp()}.svg`;
  const blob = new Blob([buildExportSvg('print')], { type: 'image/svg+xml;charset=utf-8' });
  downloadBlob(name, blob);
}

function exportSvgForm() {
  // Как на форме: тёмный фон, цвета и толщины экрана — один в один.
  if (!current || current.view === 'programs') return;
  const name = `digital-drawing-${CASE_ID}-${exportStamp()}.svg`;
  const blob = new Blob([buildExportSvg('dark')], { type: 'image/svg+xml;charset=utf-8' });
  downloadBlob(name, blob);
}

function exportHtml() {
  // HTML со светлой версией «как на форме»: блоки светлые, полоски цвета слева,
  // тонкие линии, фон страницы белый. Открывается в любом браузере.
  if (!current || current.view === 'programs') return;
  const svg = buildExportSvg('light');
  const now = new Date();
  const title = `Цифровой чертёж — ${CASE_ID}`;
  const html = '<!doctype html><html lang="ru"><head><meta charset="utf-8">' +
    '<meta name="viewport" content="width=device-width, initial-scale=1">' +
    `<title>${title}</title>` +
    '<style>body{margin:0;background:#fff;color:#0f172a;font-family:"Segoe UI",Arial,sans-serif}' +
    'header{padding:14px 20px;border-bottom:1px solid #d8dce6;background:#f8fafc}' +
    'header h1{margin:0;font-size:18px}header p{margin:4px 0 0;color:#475569;font-size:13px}' +
    '.sheet{padding:18px}.sheet svg{display:block;max-width:100%;height:auto}' +
    '</style></head><body><header><h1>' + title + '</h1><p>Экспорт ' +
    now.toLocaleString('ru-RU') + ' · SiaPLC-AiStudio</p></header>' +
    '<div class="sheet">' + svg + '</div></body></html>';
  const name = `digital-drawing-${CASE_ID}-${exportStamp()}.html`;
  downloadBlob(name, new Blob([html], { type: 'text/html;charset=utf-8' }));
}

function captureFormPng() {
  // 1 в 1 как на экране: не перерисовываем, а снимаем текущую HTML+SVG сцену
  // через WebView2 (Page.captureScreenshot). На время снимка — светлая палитра.
  if (!current || current.view === 'programs') return;
  if (!window.chrome || !window.chrome.webview) return;
  document.body.classList.add('export-light', 'export-capture');
  requestAnimationFrame(() => requestAnimationFrame(() => {
    const clip = {
      x: 0,
      y: 0,
      width: Math.ceil(document.documentElement.scrollWidth),
      height: Math.ceil(document.documentElement.scrollHeight),
      scale: 2
    };
    const name = `digital-drawing-${CASE_ID}-screen-${exportStamp()}.png`;
    window.chrome.webview.postMessage({ type: 'capture-page', clip: clip, name: name });
    setTimeout(() => document.body.classList.remove('export-light', 'export-capture'), 2000);
  }));
}

function exportPng() {
  if (!current || current.view === 'programs') return;
  const svg = buildExportSvg('print');
  const url = URL.createObjectURL(new Blob([svg], { type: 'image/svg+xml;charset=utf-8' }));
  const image = new Image();
  image.onload = () => {
    const factor = 2;
    const target = document.createElement('canvas');
    target.width = image.width * factor;
    target.height = image.height * factor;
    const context = target.getContext('2d');
    context.fillStyle = '#ffffff';
    context.fillRect(0, 0, target.width, target.height);
    context.drawImage(image, 0, 0, target.width, target.height);
    URL.revokeObjectURL(url);
    target.toBlob((blob) => {
      if (!blob) return;
      downloadBlob(`digital-drawing-${CASE_ID}-${exportStamp()}.png`, blob);
    }, 'image/png');
  };
  image.src = url;
}

function applyScale() {
  if (!current || current.view === 'programs') return;
  const extent = canvasExtent();
  canvas.style.zoom = String(scale);
  canvas.style.width = extent.w + 'px';
  canvas.style.height = extent.h + 'px';
  const label = $('#zoomVal');
  if (label) label.textContent = Math.round(scale * 100) + '%';
}
function fitScale() {
  if (!current || current.view === 'programs') return;
  scale = Math.min(1, Math.max(0.35, (viewport.clientWidth - 40) / current.layout.width));
  applyScale();
}

function setView(view) {
  document.querySelectorAll('.tab').forEach((t) => t.classList.toggle('active', t.dataset.view === view));
  if (view === 'programs') renderPrograms();
  else renderGraph(view);
}

function init() {
  // Заголовок и подпись — из данных проекта, а не из статичной вёрстки.
  document.title = (IR.title || META.title || 'Проект') + ' — цифровой чертёж · SiaPLC';
  const titleNode = document.querySelector('.title-wrap h1');
  if (titleNode) titleNode.textContent = (IR.title || META.title || 'Проект') + ' — цифровой чертёж';
  const subtitleNode = document.querySelector('.title-wrap .subtitle');
  if (subtitleNode) {
    subtitleNode.innerHTML = 'Блоки и связи проекта <b>' + esc(IR.title || META.title || '') + '</b>' +
      ' · граф: <code>project.ir.json</code> · программы/настройки/страницы — живые файлы проекта · ' + esc(META.generatedAt || '') +
      ' · студия ' + esc(META.studioVersion || '');
  }

  const c = META.counts;
  $('#stats').innerHTML = [
    [c.hardware, 'компонентов'], [c.logic, 'блоков логики'], [c.wires, 'сигнальных связей'],
    [c.assembly, 'монтажных соединений'], [c.presets, 'программ']
  ].map(([n, t]) => `<span class="stat"><b>${n}</b> ${t}</span>`).join('');

  document.querySelectorAll('.tab').forEach((t) => t.addEventListener('click', () => setView(t.dataset.view)));
  $('#zoomIn').addEventListener('click', () => { scale = Math.min(2, scale + 0.15); applyScale(); });
  $('#zoomOut').addEventListener('click', () => { scale = Math.max(0.35, scale - 0.15); applyScale(); });
  $('#zoomFit').addEventListener('click', fitScale);
  $('#zoom100').addEventListener('click', () => { scale = 1; applyScale(); });
  $('#layoutReset').addEventListener('click', resetLayout);
  $('#exportSvgForm').addEventListener('click', exportSvgForm);
  $('#exportSvg').addEventListener('click', exportSvg);
  $('#exportHtml').addEventListener('click', exportHtml);
  $('#capturePng').addEventListener('click', captureFormPng);
  $('#exportPng').addEventListener('click', exportPng);
  initExportMessaging();
  bindPan();
  bindWheelZoom();
  $('#resetBtn').addEventListener('click', clearSelection);
  $('#flowBtn').addEventListener('click', () => {
    flowOn = !flowOn;
    $('#flowBtn').textContent = 'Поток: ' + (flowOn ? 'вкл' : 'выкл');
    $('#flowBtn').classList.toggle('on', flowOn);
    if (current && current.svg) current.svg.classList.toggle('flow', flowOn);
  });
  viewport.addEventListener('click', (ev) => {
    const target = ev.target;
    const empty = target === viewport || target === canvas ||
      (target.tagName && target.tagName.toLowerCase() === 'svg');
    if (empty) clearSelection();
  });
  window.addEventListener('resize', () => { if (current && current.view !== 'programs') fitScale(); });
  const h = (location.hash || '').replace('#', '');
  loadLayout().then(() => setView(['logic', 'assembly', 'programs'].includes(h) ? h : 'logic'));
}

init();
