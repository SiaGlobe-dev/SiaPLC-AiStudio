/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Панель оператора из китов: /api/panel/active или ?id=<id>, bindings -> /api/state,
// события -> /api/command. Каждый кит рисуется тем же WBox, что и его предпросмотр.
// В режиме hmi=1 добавляются разделы HMI: программы, настройки, WiFi и журнал.
(function () {
  var panel = null;
  var docs = [];
  var lastVersion = -1;
  var lastState = {};
  var hmiMode = /(?:^|[?&])hmi=1(?:&|$)/.test(window.location.search || "");
  var commandUrl = hmiMode ? "/hmi/api/command" : "/api/command";
  var operatorDoc = null;
  var activeView = "panel";
  var serviceReady = false;
  var classicReady = false;

  function esc(s) {
    return String(s == null ? "" : s)
      .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  }

  function escAttr(s) {
    return esc(s).replace(/"/g, "&quot;").replace(/'/g, "&#39;");
  }

  function queryId() {
    var match = /(?:^|[?&])id=([^&]*)/.exec(window.location.search || "");
    return match ? decodeURIComponent(match[1]) : "";
  }

  function title(text) {
    var node = document.getElementById("panel-title");
    if (node) { node.textContent = text; }
  }

  function status(text) {
    var node = document.getElementById("panel-status");
    if (node) { node.textContent = text; }
  }

  function note(text, tone) {
    var node = document.getElementById("service-note");
    if (node) {
      node.textContent = text;
      node.className = "svc-note " + (tone || "");
    }
  }

  function contentHost() {
    return hmiMode
      ? document.getElementById("classic-content")
      : document.getElementById("panel");
  }

  function embedScene(id) {
    var simple = document.getElementById("simple-ui");
    if (simple) { simple.hidden = true; }

    var frame = document.getElementById("scene-embed");
    if (frame) { return; }

    frame = document.createElement("iframe");
    frame.id = "scene-embed";
    frame.title = "Панель из виджетов";
    frame.setAttribute("allowtransparency", "true");
    frame.src = "/demo.html?panel=" + encodeURIComponent(id) + "&embed=1";
    document.body.appendChild(frame);
  }

  function decodeTone(value) {
    var tone = String(value == null ? "" : value).toLowerCase();
    if (tone === "ok" || tone === "good") { return "tone-ok"; }
    if (tone === "warn" || tone === "warning") { return "tone-warn"; }
    if (tone === "bad" || tone === "error" || tone === "fault") { return "tone-bad"; }
    return "tone-muted";
  }

  function numText(value, decimals) {
    if (value == null || value === "") { return "—"; }
    var number = Number(value);
    if (isNaN(number)) { return String(value); }
    var d = decimals == null ? 0 : decimals;
    return number.toFixed(d).replace(".", ",");
  }

  function durationText(value) {
    var seconds = Math.max(0, Math.round(Number(value) || 0));
    var minutes = Math.floor(seconds / 60);
    var rest = seconds % 60;
    return (minutes < 10 ? "0" : "") + minutes + ":" + (rest < 10 ? "0" : "") + rest;
  }

  function boolValue(value) {
    return value === true || value === 1 || value === "1" || value === "да" || value === "вкл";
  }

  function valueText(cfg, value) {
    var kind = cfg.kind || "text";
    if (kind === "bool") { return boolValue(value) ? (cfg.on || "вкл") : (cfg.off || "выкл"); }
    if (kind === "time") { return durationText(value); }
    if (kind === "num" || kind === "range") {
      return numText(value, cfg.decimals == null ? 0 : cfg.decimals) +
        (cfg.unit ? " " + cfg.unit : "");
    }
    return value == null || value === "" ? "—" : String(value);
  }

  function prepareClassic() {
    var simple = document.getElementById("simple-ui");
    if (simple) { simple.hidden = true; }

    var host = document.getElementById("classic-ui");
    if (!host) { return; }
    host.hidden = false;
    if (classicReady) {
      var readyProject = document.getElementById("classic-project");
      var readyDevice = document.getElementById("classic-device");
      if (readyProject && operatorDoc && operatorDoc.project) {
        readyProject.textContent = operatorDoc.project;
      }
      if (readyDevice && operatorDoc && operatorDoc.device) {
        readyDevice.textContent = operatorDoc.device;
      }
      return;
    }

    var project = operatorDoc && operatorDoc.project ? operatorDoc.project : "Панель оператора";
    var device = operatorDoc && operatorDoc.device ? operatorDoc.device : "ESP32-S3";

    host.innerHTML = '<div class="app">' +
      '<header class="topbar">' +
        '<div class="brand">' +
          '<div class="brand-mark" aria-hidden="true">T<span>°</span></div>' +
          '<div class="brand-text">' +
            '<div class="brand-title" id="classic-project">' + esc(project) + '</div>' +
            '<div class="brand-sub" id="classic-device">' + esc(device) + '</div>' +
          '</div>' +
        '</div>' +
        '<div class="topbar-right">' +
          '<div class="link-chip" id="classic-link"><i></i><span>HMI-сервер · демо</span></div>' +
          '<div class="clock-wrap">' +
            '<div class="clock" id="classic-clock">--:--</div>' +
            '<div class="date" id="classic-date">—</div>' +
          '</div>' +
        '</div>' +
      '</header>' +
      '<nav class="tabs" id="classic-tabs" role="tablist"></nav>' +
      '<main class="content" id="classic-content"></main>' +
      '<footer class="footer">' +
        '<span id="classic-source">Источник: HMI-сервер · демо</span>' +
        '<span>Эта же панель уходит на ESP32-S3</span>' +
      '</footer>' +
      '</div>';

    classicReady = true;
    updateClassicTabs();
  }

  function updateClassicTabs() {
    var host = document.getElementById("classic-tabs");
    if (!host || !operatorDoc) { return; }

    var pages = Array.isArray(operatorDoc.pages) ? operatorDoc.pages : [];
    var html = "";
    pages.forEach(function (page) {
      if (!page || !page.id || !page.title) { return; }
      var active = (page.id === "status" && activeView === "panel") || page.id === activeView;
      html += '<button type="button" data-view="' + escAttr(page.id) + '"' +
        (active ? ' class="active"' : "") + ">" + esc(page.title) + "</button>";
    });
    host.innerHTML = html;

    var buttons = host.querySelectorAll("button[data-view]");
    for (var i = 0; i < buttons.length; i++) {
      (function (button) {
        button.addEventListener("click", function () {
          showView(button.getAttribute("data-view"));
        });
      })(buttons[i]);
    }
  }

  function updateClassicChrome(state) {
    var values = state && state.values ? state.values : {};
    var clock = document.getElementById("classic-clock");
    var date = document.getElementById("classic-date");
    var link = document.getElementById("classic-link");
    var source = document.getElementById("classic-source");

    if (clock) {
      clock.textContent = values.time || new Date().toTimeString().slice(0, 5);
    }
    if (date) {
      date.textContent = values.date || new Date().toLocaleDateString("ru-RU");
    }
    if (link) {
      var label = link.querySelector("span");
      if (label) { label.textContent = state && state.demo ? "HMI-сервер · демо" : "HMI · онлайн"; }
      link.className = "link-chip" + (values.fault ? " bad" : (values.staConnected === false ? " warn" : ""));
    }
    if (source) {
      source.textContent = state && state.demo
        ? "Источник: HMI-сервер · демо · демо-время ×30"
        : "Источник: HMI-сервер";
    }
  }

  function renderClassicStatus(state) {
    var host = contentHost();
    if (!host || !operatorDoc) { return; }

    var cfg = operatorDoc.status || {};
    var values = state.values || {};
    var primary = cfg.primary || {};
    var stageCfg = cfg.stage || {};
    var progressCfg = cfg.progress || {};
    var stageText = values[stageCfg.tag || "stageText"] || "—";
    var stageTone = decodeTone(values[stageCfg.toneTag || "stageTone"]);
    var temperature = numText(values[primary.tag || "temperature"],
      primary.decimals == null ? 1 : primary.decimals);

    var stats = "";
    (cfg.secondary || []).forEach(function (item) {
      stats += '<div class="stat"><span class="k">' + esc(item.label || item.tag) +
        '</span><b>' + esc(valueText(item, values[item.tag])) + "</b></div>";
    });

    var progress = Math.max(0, Math.min(100, Number(values[progressCfg.tag || "progress"]) || 0));
    var program = values[progressCfg.labelTag || "programLabel"] || "—";

    var actions = "";
    (cfg.actions || []).forEach(function (action) {
      var enabled = true;
      if (action.action === "start") { enabled = !!values.canStart; }
      else if (action.action === "stop") { enabled = !!values.canStop; }
      else if (action.action === "reset") { enabled = !!values.canReset; }
      actions += '<button type="button" class="' + escAttr(action.kind || "ghost") +
        '" data-action="' + escAttr(action.action) + '"' + (enabled ? "" : " disabled") +
        ">" + esc(action.label || action.action) + "</button>";
    });

    var currentStage = values.stage || values.runState || "";
    var currentIndex = -1;
    (cfg.timeline || []).forEach(function (step, index) {
      if (step.id === currentStage) { currentIndex = index; }
    });

    var timeline = "";
    (cfg.timeline || []).forEach(function (step, index) {
      var stateClass = index < currentIndex ? "done" : index === currentIndex ? "active" : "";
      timeline += '<div class="step ' + stateClass + '"><i class="dot"></i><span>' +
        esc(step.label || step.id) + "</span></div>";
    });

    var rows = "";
    var table = cfg.table || {};
    (table.rows || []).forEach(function (row) {
      var value = valueText(row, values[row.tag]);
      var status = row.statusTag ? (values[row.statusTag] || "—") : "—";
      var tone = decodeTone(values[row.toneTag]);
      rows += "<tr><td>" + esc(row.label || row.tag) + '</td><td class="v">' + esc(value) +
        "</td><td>" + esc(row.norm || "—") + '</td><td class="s ' + tone + '">' +
        esc(status) + "</td></tr>";
    });

    var columns = "";
    (table.columns || []).forEach(function (column) {
      columns += "<th>" + esc(column) + "</th>";
    });

    var logHtml = "";
    var log = Array.isArray(state.log) ? state.log.slice(-6) : [];
    log.forEach(function (entry) {
      logHtml += '<li class="' + decodeTone(entry.level) + '"><span class="t">' +
        esc(entry.time || "") + '</span><span class="x">' + esc(entry.text || "") + "</span></li>";
    });
    if (!logHtml) { logHtml = '<li class="log-empty">Журнал пуст</li>'; }

    var html = '<section class="page active" data-page="status"><div class="status-grid">' +
      '<section class="panel hero">' +
        '<div class="hero-head">' +
          '<div class="eyebrow">' + esc(cfg.eyebrow || "Температура") + '</div>' +
          '<span class="chip ' + stageTone + '">' + esc(stageText) + "</span>" +
        "</div>" +
        '<div class="temp"><span class="temp-value">' + esc(temperature) +
          '</span><span class="temp-unit">' + esc(primary.unit || "°C") + "</span></div>" +
        '<div class="hero-stats">' + stats + "</div>" +
        '<div class="progress-wrap">' +
          '<div class="progress-label"><span>' + esc(program) + "</span><b>" +
          Math.round(progress) + "%</b></div>" +
          '<div class="progress"><i style="width:' + progress + '%"></i></div>' +
        "</div>" +
        '<div class="actions">' + actions + "</div>" +
        '<p class="hint">' + esc(values[cfg.hintTag || "hint"] || "") + "</p>" +
        '<div class="timeline' + (values.fault ? " fault" : "") + '">' + timeline + "</div>" +
      "</section>" +
      '<div class="side-col">' +
        '<section class="panel table-panel">' +
          '<div class="panel-head"><h2>' + esc(table.title || "Параметры") +
          '</h2><span class="muted">IR · live</span></div>' +
          '<div class="table-scroll"><table><thead><tr>' + columns + "</tr></thead><tbody>" +
          rows + "</tbody></table></div>" +
        "</section>" +
        '<section class="panel log-panel">' +
          '<div class="panel-head"><h2>Журнал</h2><span class="muted">последние 6</span></div>' +
          '<ol class="log">' + logHtml + "</ol>" +
        "</section>" +
      "</div>" +
      "</div></section>";

    var scroller = document.querySelector("#classic-ui .content");
    var scrollTop = scroller ? scroller.scrollTop : 0;
    host.innerHTML = html;
    if (scroller) { scroller.scrollTop = scrollTop; }

    var buttons = host.querySelectorAll(".actions button[data-action]");
    for (var i = 0; i < buttons.length; i++) {
      (function (button) {
        button.addEventListener("click", function () {
          if (button.disabled) { return; }
          sendHmi(button.getAttribute("data-action"))
            .then(function () { refresh(); })
            .catch(function (e) { status("ошибка: " + e.message); });
        });
      })(buttons[i]);
    }
  }

  function renderClassicView(view) {
    if (!classicReady) { prepareClassic(); }
    updateClassicTabs();
    updateClassicChrome(lastState || {});
    if (view === "panel") {
      renderClassicStatus(lastState || {});
      return;
    }
    renderService(view, lastState || {});
  }

  var sceneWatch = null;

  // Панель могли наполнить сценой уже после открытия страницы (кнопка «В панель»).
  // Пока сцены нет — раз в 4 с смотрим, не появилась ли она, и тогда встраиваем.
  function watchScene() {
    if (sceneWatch !== null || document.getElementById("scene-embed")) { return; }
    sceneWatch = setInterval(function () {
      var id = queryId();
      var url = id ? "/api/panel?id=" + encodeURIComponent(id) : "/api/panel/active";
      fetch(url, { cache: "no-store" })
        .then(function (r) { return r.json(); })
        .then(function (data) {
          var value = data && data.panel ? data.panel : data;
          if (value && value.scene &&
              (Array.isArray(value.scene.rows) || Array.isArray(value.scene.pages))) {
            clearInterval(sceneWatch);
            sceneWatch = null;
            title(value.title || value.id || "Панель");
            status("виджеты · сцена проекта");
            embedScene(value.id || queryId() || "");
          }
        })
        .catch(function () {});
    }, 4000);
  }

  function load() {
    var id = queryId();
    var url = id ? "/api/panel?id=" + encodeURIComponent(id) : "/api/panel/active";
    status("загрузка…");

    if (hmiMode) {
      loadOperator();
    }

    fetch(url, { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .then(function (data) {
        var value = data && data.panel ? data.panel : data;

        if (!hmiMode && value && value.scene &&
            (Array.isArray(value.scene.rows) || Array.isArray(value.scene.pages))) {
          title(value.title || value.id || "Панель");
          status("виджеты · сцена проекта");
          embedScene(value.id || queryId() || "");
          return;
        }

        if (!value || !Array.isArray(value.widgets)) {
          status(data && data.active === false ? "активная панель не выбрана" : "панель не найдена");
          watchScene();
          return;
        }

        watchScene();

        panel = value;
        title(panel.title || panel.id || "Панель");
        status((panel.widgets.length || 0) + " виджетов · API 48820");

        return Promise.all(panel.widgets.map(function (entry) {
          var path = entry && (entry.path || entry.widget) || "";
          if (!path) return Promise.resolve(null);
          return fetch("/api/widget?path=" + encodeURIComponent(path), { cache: "no-store" })
            .then(function (r) { return r.json(); })
            .then(function (doc) { return { entry: entry, doc: doc }; })
            .catch(function () { return null; });
        })).then(function (loaded) {
          docs = loaded.filter(Boolean);
          refresh();
          setInterval(refresh, 1000);
        });
      })
      .catch(function (e) {
        status("ошибка: " + e.message);
      });
  }

  function loadOperator() {
    fetch("/hmi/operator.json", { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .then(function (doc) {
        operatorDoc = doc;
        prepareClassic();
        renderClassicView(activeView);
      })
      .catch(function () {
        status("HMI-разделы недоступны");
      });
  }

  function buildNav() {
    var host = document.getElementById("panel-nav");
    if (!host || !operatorDoc) { return; }

    var pages = Array.isArray(operatorDoc.pages) ? operatorDoc.pages : [];
    var html = "";
    pages.forEach(function (page) {
      if (!page || !page.id || !page.title) { return; }
      var active = (page.id === "status" && activeView === "panel") || page.id === activeView;
      html += '<button type="button" class="panel-tab' + (active ? " active" : "") +
        '" data-view="' + escAttr(page.id) + '">' + esc(page.title) + "</button>";
    });

    html += '<a class="panel-tab panel-old" href="/hmi" target="_blank" rel="noopener">Старый HMI</a>';
    host.innerHTML = html;
    host.hidden = false;

    var buttons = host.querySelectorAll("button[data-view]");
    for (var i = 0; i < buttons.length; i++) {
      (function (button) {
        button.addEventListener("click", function () {
          showView(button.getAttribute("data-view"));
        });
      })(buttons[i]);
    }
  }

  function showView(view) {
    activeView = view === "status" ? "panel" : view;

    if (hmiMode) {
      serviceReady = false;
      renderClassicView(activeView);
      return;
    }

    var buttons = document.querySelectorAll("#panel-nav button[data-view]");
    for (var i = 0; i < buttons.length; i++) {
      var id = buttons[i].getAttribute("data-view");
      var active = (id === "status" && activeView === "panel") || id === activeView;
      buttons[i].className = "panel-tab" + (active ? " active" : "");
    }

    var host = contentHost();
    if (host) {
      host.className = activeView === "panel" ? "" : "service";
    }

    if (activeView === "panel") {
      if (panel) {
        title(panel.title || panel.id || "Панель");
        status((panel.widgets.length || 0) + " виджетов · API 48820");
      }
      render(lastState);
      return;
    }

    var page = null;
    var pages = operatorDoc && Array.isArray(operatorDoc.pages) ? operatorDoc.pages : [];
    pages.forEach(function (item) { if (item.id === activeView) { page = item; } });
    title(page && page.title ? page.title : activeView);
    status("HMI · раздел панели");

    serviceReady = false;
    renderService(activeView, lastState);
    if ((activeView === "settings" || activeView === "wifi") &&
        lastState.settings && Object.keys(lastState.settings).length > 0) {
      serviceReady = true;
    }
  }

  function refresh() {
    var panelState = fetch("/api/state", { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .catch(function () { return null; });
    var hmiState = hmiMode
      ? fetch("/hmi/api/state", { cache: "no-store" })
        .then(function (r) { return r.json(); })
        .catch(function () { return null; })
      : Promise.resolve(null);

    Promise.all([panelState, hmiState]).then(function (results) {
      var state = results[0] || {};
      var hmi = results[1];
      if (hmi) {
        if (!state.values || typeof state.values !== "object") {
          state.values = hmi.values || {};
        }
        state.settings = hmi.settings || {};
        state.log = hmi.log || [];
        state.demo = hmi.demo === true;
        state.online = hmi.online !== false;
      }

      lastState = state;

      if (hmiMode) {
        updateClassicChrome(lastState);
        if (activeView === "panel") {
          renderClassicView("panel");
          return;
        }

        if (activeView === "programs" || activeView === "events") {
          renderClassicView(activeView);
          return;
        }

        if ((activeView === "settings" || activeView === "wifi") && !serviceReady) {
          renderService(activeView, lastState);
          serviceReady = true;
        }
        return;
      }

      var version = Number(lastState.version != null ? lastState.version : 0);

      if (activeView === "panel") {
        if (version === lastVersion && document.querySelector("#panel [data-panel-runtime]")) { return; }
        lastVersion = version;
        render(lastState);
        return;
      }

      if (activeView === "programs" || activeView === "events") {
        renderService(activeView, lastState);
        return;
      }

      // Настройки и WiFi: заполняем форму живыми значениями один раз,
      // чтобы не стирать то, что пользователь уже ввёл.
      if ((activeView === "settings" || activeView === "wifi") && !serviceReady) {
        renderService(activeView, lastState);
        serviceReady = true;
      }
    });
  }

  function demoFor(item, state) {
    var doc = item.doc || {};
    var entry = item.entry || {};
    var demo = {};
    if (doc.demo) {
      try { demo = JSON.parse(JSON.stringify(doc.demo)); } catch (e) { demo = {}; }
    }
    if (!demo.type) demo.type = "text";
    if (!demo.text) demo.text = doc.name || "";

    if (entry.params && typeof entry.params === "object") {
      Object.keys(entry.params).forEach(function (key) { demo[key] = entry.params[key]; });
    }

    var values = state.values || {};
    var binds = entry.bindings || {};
    Object.keys(binds).forEach(function (key) {
      var tag = binds[key];
      if (tag && Object.prototype.hasOwnProperty.call(values, tag)) {
        demo[key] = values[tag];
        demo.tag = tag;
      }
    });

    (doc.bindings || []).forEach(function (binding) {
      var tag = binding && binding.tag;
      if (!tag || (binding.direction && binding.direction !== "read")) return;
      if (!Object.prototype.hasOwnProperty.call(values, tag)) return;
      var value = values[tag];
      if (binding.type === "bool") demo.on = value === true || value === 1 || value === "1" || value === "да";
      else demo.value = value;
      demo.tag = tag;
    });

    return demo;
  }

  function actionFor(item, demo) {
    var events = item.entry && item.entry.events;
    if (events && typeof events === "object") {
      for (var key in events) {
        if (Object.prototype.hasOwnProperty.call(events, key) && events[key]) return events[key];
      }
    }
    if (demo.action) return demo.action;
    var declared = item.doc && item.doc.events;
    if (Array.isArray(declared) && declared.length && declared[0].name) return declared[0].name;
    return "";
  }

  function render(state) {
    if (activeView !== "panel") { return; }
    var host = contentHost();
    if (!host || !window.WBox) return;

    var html = "";
    docs.forEach(function (item) {
      var demo = demoFor(item, state);
      html += '<div class="panel-card" data-panel-runtime="1">' +
        window.WBox.widget(demo) + "</div>";
    });

    host.innerHTML = html || '<div class="panel-empty">В панели нет виджетов</div>';

    docs.forEach(function (item) {
      var demo = demoFor(item, state);
      var action = actionFor(item, demo);
      if (!action) return;

      var cards = host.querySelectorAll(".panel-card");
      var index = docs.indexOf(item);
      var card = cards[index];
      if (!card) return;
      var buttons = card.querySelectorAll(".opbtn, .mini");
      for (var i = 0; i < buttons.length; i++) {
        (function (button) {
          button.addEventListener("click", function (event) {
            event.preventDefault();
            fetch(commandUrl, {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify({
                widget: item.doc.id || "",
                action: action,
                params: demo
              })
            }).catch(function () {});
          });
        })(buttons[i]);
      }
    });
  }

  function serviceHead(heading, hint) {
    return '<div class="service-head"><h2>' + esc(heading || "") + "</h2>" +
      (hint ? "<p>" + esc(hint) + "</p>" : "") + "</div>";
  }

  function fieldHtml(field, value, kind) {
    var type = field.type === "password" ? "password" : field.type === "text" ? "text" : "number";
    var attrs = ' type="' + type + '"';
    if (type === "number") {
      if (field.min !== undefined) { attrs += ' min="' + escAttr(field.min) + '"'; }
      if (field.max !== undefined) { attrs += ' max="' + escAttr(field.max) + '"'; }
      attrs += ' step="' + escAttr(field.step !== undefined ? field.step : "any") + '"';
    }

    return '<label class="svc-field">' +
      '<span class="svc-label">' + esc(field.label || field.id) + "</span>" +
      '<input data-' + kind + '="' + escAttr(field.id) + '"' + attrs +
      ' value="' + escAttr(value == null ? "" : value) + '" autocomplete="off" spellcheck="false">' +
      (field.hint ? '<span class="svc-hint">' + esc(field.hint) + "</span>" : "") +
      "</label>";
  }

  function valueFor(field, values) {
    if (values && Object.prototype.hasOwnProperty.call(values, field.id)) {
      return values[field.id];
    }
    return field.value;
  }

  function readFields(host, kind) {
    var values = {};
    var inputs = host.querySelectorAll("[data-" + kind + "]");
    for (var i = 0; i < inputs.length; i++) {
      var input = inputs[i];
      var id = input.getAttribute("data-" + kind);
      if (!id) { continue; }
      if (input.type === "number") {
        var number = Number(input.value);
        values[id] = isNaN(number) ? input.value : number;
      } else {
        values[id] = input.value;
      }
    }
    return values;
  }

  function sendHmi(action, payload) {
    var body = { action: action };
    if (payload) {
      Object.keys(payload).forEach(function (key) { body[key] = payload[key]; });
    }

    return fetch(commandUrl, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
      cache: "no-store"
    })
      .then(function (r) { return r.json(); })
      .then(function (response) {
        if (response && response.ok === false) {
          throw new Error(response.error || "команда отклонена");
        }
        return response;
      });
  }

  function renderPrograms(state) {
    var host = contentHost();
    var cfg = operatorDoc.presets || {};
    var values = state.values || {};
    var active = values.activePreset || "";
    var canSelect = values.canStart !== false;
    var items = Array.isArray(cfg.items) ? cfg.items : [];

    var html = serviceHead(cfg.title || "Программы", cfg.hint || "");
    html += '<div class="preset-grid">';
    items.forEach(function (preset) {
      var chosen = preset.id === active;
      html += '<div class="preset-card' + (chosen ? " active" : "") + '">' +
        '<div class="preset-no">' + esc(preset.no != null ? preset.no : "") + "</div>" +
        '<div class="preset-name"><b>' + esc(preset.name || preset.id) + "</b><span>" +
        esc(preset.temperatureText || "") + " · " + esc(preset.durationText || "") +
        "</span></div>" +
        (preset.purge ? '<span class="preset-badge">продувка</span>' : "") +
        '<button type="button" class="svc-btn" data-preset="' + escAttr(preset.id) + '"' +
        (chosen || !canSelect ? " disabled" : "") + ">" +
        (chosen ? "Выбрана" : "Выбрать") + "</button></div>";
    });
    html += "</div>";

    host.innerHTML = html;
    if (!items.length) {
      host.innerHTML = serviceHead(cfg.title || "Программы", "В IR нет пресетов") +
        '<div class="panel-empty">Список программ пуст</div>';
      return;
    }

    var buttons = host.querySelectorAll("button[data-preset]");
    for (var i = 0; i < buttons.length; i++) {
      (function (button) {
        button.addEventListener("click", function () {
          sendHmi("selectPreset", { id: button.getAttribute("data-preset") })
            .then(function () { refresh(); })
            .catch(function (e) { status("ошибка: " + e.message); });
        });
      })(buttons[i]);
    }
  }

  function renderSettings(state) {
    var host = contentHost();
    var cfg = operatorDoc.settings || {};
    var values = state.settings || {};
    var groups = Array.isArray(cfg.groups) ? cfg.groups : [];

    var html = serviceHead(cfg.title || "Настройки", cfg.hint || "");
    groups.forEach(function (group) {
      html += '<section class="svc-card"><h3>' + esc(group.title || "Настройки") + "</h3>";
      (group.fields || []).forEach(function (field) {
        html += fieldHtml(field, valueFor(field, values), "setting");
      });
      html += "</section>";
    });
    html += '<div class="svc-actions"><button type="button" class="svc-btn primary" id="settings-save">Сохранить</button>' +
      '<span id="service-note" class="svc-note"></span></div>';

    host.innerHTML = html;
    var save = document.getElementById("settings-save");
    if (!save) { return; }
    save.addEventListener("click", function () {
      note("сохранение…");
      sendHmi("settings.save", { values: readFields(host, "setting") })
        .then(function () { note("Сохранено", "ok"); refresh(); })
        .catch(function (e) { note(e.message, "bad"); });
    });
  }

  function renderWifi(state) {
    var host = contentHost();
    var cfg = operatorDoc.wifi || {};
    var values = state.settings || {};
    var fields = Array.isArray(cfg.fields) ? cfg.fields : [];

    var html = serviceHead(cfg.title || "WiFi", cfg.hint || "");
    html += '<section class="svc-card">';
    fields.forEach(function (field) {
      html += fieldHtml(field, valueFor(field, values), "wifi");
    });
    html += "</section>";
    html += '<div class="svc-actions"><button type="button" class="svc-btn primary" id="wifi-save">Сохранить WiFi</button>' +
      '<span id="service-note" class="svc-note"></span></div>';

    host.innerHTML = html;
    var save = document.getElementById("wifi-save");
    if (!save) { return; }
    save.addEventListener("click", function () {
      note("сохранение…");
      sendHmi("wifi.save", { values: readFields(host, "wifi") })
        .then(function () { note("Сохранено", "ok"); refresh(); })
        .catch(function (e) { note(e.message, "bad"); });
    });
  }

  function renderEvents(state) {
    var host = contentHost();
    var log = Array.isArray(state.log) ? state.log : [];
    var html = serviceHead("Журнал", "Последние события демо-движка и HMI");

    if (!log.length) {
      host.innerHTML = html + '<div class="panel-empty">Журнал пуст</div>';
      return;
    }

    html += '<div class="log-list">';
    log.slice(-100).reverse().forEach(function (entry) {
      var level = entry.level || "info";
      html += '<div class="log-row ' + escAttr(level) + '"><span>' + esc(entry.time || "") +
        "</span><b>" + esc(level) + "</b><p>" + esc(entry.text || "") + "</p></div>";
    });
    html += "</div>";
    host.innerHTML = html;
  }

  function renderService(view, state) {
    if (!operatorDoc) {
      var host = contentHost();
      if (host) { host.innerHTML = '<div class="panel-empty">Загрузка раздела…</div>'; }
      return;
    }

    if (view === "programs") { renderPrograms(state); }
    else if (view === "settings") { renderSettings(state); }
    else if (view === "wifi") { renderWifi(state); }
    else if (view === "events") { renderEvents(state); }
    else {
      var other = contentHost();
      if (other) { other.innerHTML = '<div class="panel-empty">Раздел не найден</div>'; }
    }
  }

  load();
})();
