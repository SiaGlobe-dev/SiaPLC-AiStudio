/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
/* Панель оператора ESP32-S3: panel.json + operator.json + те же виджеты.
   Никакого редактора: только просмотр и команды. */
(function () {
  "use strict";

  var PANEL = JSON.parse(document.getElementById("panel-data").textContent);
  var OPERATOR = JSON.parse(document.getElementById("operator-data").textContent);
  var WIDGETS = JSON.parse(document.getElementById("widgets-data").textContent);

  var MODES = {
    tablet: { width: 1024, height: 700 },
    phone: { width: 390, height: 844 }
  };

  var state = null;
  var busy = false;
  // Стартовая страница оператора — первая в pageOrder. activePageId — это
  // выбранная вкладка редактора, она не должна определять старт после F5.
  var activePageId = (PANEL.pageOrder && PANEL.pageOrder[0]) || PANEL.activePageId || "";
  var mode = window.innerWidth < 760 ? "phone" : "tablet";
  var frames = {};
  var privacyHidden = true;
  var privacyBtn = null;
  var peekTimers = {};

  var device, stage, canvas, hintBar, linkText, linkChip, benchBadge, clockNode, dateNode, modeBtn;

  function value(key) {
    return state && state.values ? state.values[key] : undefined;
  }

  function tone(value) {
    return value === "ok" || value === "warn" || value === "bad" ? value : "normal";
  }

  function fmtTime(seconds) {
    var total = Math.max(0, Math.round(Number(seconds) || 0));
    var m = Math.floor(total / 60);
    var s = total % 60;
    return (m < 10 ? "0" : "") + m + ":" + (s < 10 ? "0" : "") + s;
  }

  function fmtNum(value) {
    if (value == null || value === "") return "—";
    var number = Number(value);
    if (!isFinite(number)) return String(value);
    return Math.abs(number % 1) < 0.000001 ? String(Math.round(number)) : String(number);
  }

  function visibleWidgets() {
    var shared = Array.isArray(PANEL.sharedWidgets) ? PANEL.sharedWidgets : [];
    var page = PANEL.pages && PANEL.pages[activePageId];
    var pageWidgets = page && Array.isArray(page.widgets) ? page.widgets : [];
    return shared.concat(pageWidgets);
  }

  function layout(widget) {
    return (widget.layout && (widget.layout[mode] || widget.layout.tablet)) ||
      { x: 0, y: 0, w: 120, h: 60 };
  }

  function liveProps(widget) {
    var p = Object.assign({}, widget.props || {});
    var bind = String(p.bind || "");

    if (widget.type === "tab_menu" || widget.type === "settings_menu") {
      // Единственный источник пунктов — сам panel.json: порядок и названия страниц.
      var order = Array.isArray(PANEL.pageOrder) ? PANEL.pageOrder : Object.keys(PANEL.pages || {});
      var labels = [];
      order.forEach(function (pageId) {
        var page = PANEL.pages && PANEL.pages[pageId];
        if (page) labels.push(pageId + ":" + (page.name || page.title || pageId));
      });
      p.items = labels.join("|");
      p.active = activePageId;
      return p;
    }
    if (widget.type === "action_button") {
      // Подпись и цвет кнопки могут приходить из состояния (вкл/выкл, старт/стоп).
      if (p.bindLabel) {
        var label = value(p.bindLabel);
        if (label !== undefined && label !== null) p.label = String(label);
      }
      if (p.bindKind) {
        var kind = value(p.bindKind);
        if (kind !== undefined && kind !== null) p.kind = String(kind);
      }
      if (p.can) {
        var can = value(p.can);
        if (can !== undefined && can !== null) p.disabled = !can;
      }
      return p;
    }
    if (widget.type === "status_lamp") {
      if (bind) p.on = !!value(bind);
      return p;
    }
    if (widget.type === "step_timeline") {
      if (value("stageText")) p.active = value("stageText");
      p.fault = !!value("fault");
      return p;
    }
    if (widget.type === "progress_bar") {
      if (value("progress") != null) p.value = value("progress");
      if (value("hint")) p.hint = value("hint");
      return p;
    }
    if (!bind) return p;

    var current = value(bind);
    switch (String(p.format || "")) {
      case "time": p.value = current == null ? "--:--" : fmtTime(current); break;
      case "bool": p.on = !!current; break;
      case "num": p.value = fmtNum(current); break;
      default: p.value = current == null ? "—" : String(current); break;
    }

    if (p.bindHint && value(p.bindHint) != null) p.hint = String(value(p.bindHint));
    if (p.bindTone && value(p.bindTone)) p.tone = tone(value(p.bindTone));

    if (bind === "programName") {
      p.hint = fmtNum(value("programTemp")) + " °C · " + fmtTime(value("programDuration"));
    } else if (bind === "sensorText") {
      p.hint = fmtNum(value("temperature")) + " °C";
    } else if (bind === "wifiText") {
      p.hint = value("ip") || p.hint;
    }

    return p;
  }

  function listValues(widget) {
    // На устройстве state.presets может быть пуст (прошивка не хранит каталог),
    // но real-пресеты уже встроены в operator.json — показываем их.
    var embeddedPresets = (OPERATOR && OPERATOR.presets && OPERATOR.presets.items) || [];
    var presets = state && state.presets && state.presets.length ? state.presets : embeddedPresets;
    return {
      kind: widget.props.kind || "presets",
      presets: presets,
      log: state && state.log ? state.log : [],
      canStop: !!(state && state.values && state.values.canStop),
      limit: widget.props.limit == null ? 0 : Number(widget.props.limit)
    };
  }

  function formValues(widget) {
    // Схема настроек приходит от платы (/api/state → settingsSchema): форма строится
    // ровно по ней, как у автоклава. Без схемы полей нет — остаются только кнопки.
    var schema = [];
    if (state && state.settingsSchema) {
      schema = state.settingsSchema;
    } else if (OPERATOR && OPERATOR.settings && OPERATOR.settings.groups) {
      // Запасной путь: схема из operator.json, если плата её ещё не отдаёт.
      OPERATOR.settings.groups.forEach(function (group) {
        (group.fields || []).forEach(function (field) {
          schema.push({
            tag: field.id,
            label: field.label,
            type: field.type,
            unit: field.unit,
            options: field.options || [],
            min: field.min,
            max: field.max,
            step: field.step,
            value: field.value
          });
        });
      });
    }

    return {
      section: widget.props.section || "settings",
      ui: OPERATOR,
      settings: state && state.settings ? state.settings : {},
      settingsSchema: schema,
      bench: state && state.bench ? state.bench : {},
      values: state && state.values ? state.values : {}
    };
  }

  function tableValues(widget) {
    var props = widget.props || {};
    var source = String(props.source || "bind");
    var rows = [];
    // На устройстве HMI-симулятора нет: real-пресеты и очередь уже
    // встроены в operator.json (OPERATOR.presets.items), поэтому таблица
    // показывает именно данные автоклава, а не пустоту.
    var embeddedPresets = (OPERATOR && OPERATOR.presets && OPERATOR.presets.items) || [];
    if (source === "presets") {
      rows = state && state.presets && state.presets.length ? state.presets : embeddedPresets;
    } else if (source === "queue") {
      rows = state && state.queue && state.queue.length
        ? state.queue
        : embeddedPresets.map(function (item, index) {
            return Object.assign({ position: index + 1 }, item);
          });
    } else if (source === "log") {
      rows = state && state.log ? state.log : [];
    } else if (props.bind) {
      var current = value(props.bind);
      if (Array.isArray(current)) {
        rows = current;
      } else if (typeof current === "string" && current.length > 0) {
        try {
          var parsed = JSON.parse(current);
          if (Array.isArray(parsed)) rows = parsed;
        } catch (error) {
          rows = [];
        }
      }
    }
    return {
      title: props.title || "",
      columns: props.columns || "",
      limit: props.limit == null ? 0 : Number(props.limit),
      rows: rows
    };
  }

  function widgetValues(widget) {
    if (widget.type === "hmi_list") return listValues(widget);
    if (widget.type === "hmi_table") return tableValues(widget);
    if (widget.type === "hmi_form") return formValues(widget);
    return liveProps(widget);
  }

  function send(widget, values) {
    var item = frames[widget.id];
    if (!item || !item.frame.contentWindow) return;
    // Не дёргаем виджет каждый опрос одинаковыми данными: tab_menu и другие
    // виджеты перерисовывают DOM на каждое сообщение — была видимая пульсация.
    var payload;
    try { payload = JSON.stringify(values); } catch (error) { payload = null; }
    if (payload !== null && item.lastPayload === payload) return;
    item.lastPayload = payload;
    item.frame.contentWindow.postMessage({ source: "sia-scene", type: "values", values: values }, "*");
  }

  function mount() {
    canvas.innerHTML = "";
    frames = {};
    visibleWidgets().forEach(function (widget) {
      var l = layout(widget);
      var box = document.createElement("div");
      box.className = "widget-box";
      box.dataset.id = widget.id;
      box.style.left = l.x + "px";
      box.style.top = l.y + "px";
      box.style.width = l.w + "px";
      box.style.height = l.h + "px";

      var iframe = document.createElement("iframe");
      iframe.setAttribute("allowtransparency", "true");
      iframe.setAttribute("title", widget.id);
      var entry = WIDGETS[widget.type];
      var widgetHtml = entry && entry.html
        ? entry.html
        : "<!doctype html><body style=\"margin:0;background:transparent;color:#e8f0ff;font-family:Segoe UI,Arial,sans-serif;padding:8px\">Нет виджета: " + widget.type + "</body>";
      // srcdoc-кадр не имеет своего URL: помечаем его, чтобы виджет не делал
      // относительный fetch("widget.json") в корень и не спамил 404.
      iframe.srcdoc = "<script>window.__siaEmbedded = true;<\/script>" + widgetHtml;
      iframe.addEventListener("load", function () {
        // Первый apply() мог отправить данные до готовности документа — после
        // загрузки кадра сбрасываем дедупликацию и отправляем значения заново.
        var current = frames[widget.id];
        if (current) { current.lastPayload = null; }
        send(widget, widgetValues(widget));
      });

      box.appendChild(iframe);

      if (widget.props && widget.props.sensitive) {
        box.classList.add("sensitive");
        var cover = document.createElement("div");
        cover.className = "privacy-cover";
        cover.textContent = "скрыто · нажмите, чтобы подсмотреть";
        cover.addEventListener("click", function () { peek(widget.id); });
        box.appendChild(cover);
      }

      canvas.appendChild(box);
      frames[widget.id] = { frame: iframe, box: box, widget: widget };
    });
    apply();
  }

  function apply() {
    if (!state) return;
    visibleWidgets().forEach(function (widget) { send(widget, widgetValues(widget)); });
    updateChrome();
  }

  function updateChrome() {
    if (!state) {
      if (linkText) linkText.textContent = "подключение…";
      return;
    }
    var fault = !!value("fault");
    var running = !!value("canStop");
    var firmware = String(state.source || "").toLowerCase().indexOf("прошивка") >= 0;
    if (linkText) {
      linkText.textContent = fault ? "связь: авария"
        : running ? "связь: цикл"
        : firmware ? "связь: плата"
        : "связь: демо";
    }
    if (linkChip) linkChip.classList.toggle("bad", fault);
    if (benchBadge) benchBadge.hidden = !(state.bench && state.bench.enabled);
    if (hintBar) hintBar.textContent = value("hint") || "Панель оператора";
  }

  function poll() {
    if (busy) return;
    busy = true;
    fetch("api/state?t=" + Date.now(), { cache: "no-store" })
      .then(function (response) { return response.ok ? response.json() : null; })
      .then(function (answer) { if (answer) { state = answer; apply(); } })
      .catch(function () {})
      .then(function () { busy = false; });
  }

  function sendCommand(message) {
    var action = String(message.action || "").trim();
    if (!action) return;
    var payload = message.payload && typeof message.payload === "object" ? message.payload : {};
    var body = Object.assign({ action: action }, payload);
    fetch("api/command", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body)
    })
      .then(function (response) { return response.json(); })
      .then(function (answer) {
        if (answer && answer.ok) {
          if (answer.state) { state = answer.state; apply(); }
          else { poll(); }
        } else if (answer && answer.error && hintBar) {
          hintBar.textContent = answer.error;
        }
      })
      .catch(function () {});
  }

  function goPage(id) {
    if (!PANEL.pages || !PANEL.pages[id] || activePageId === id) return;
    activePageId = id;
    mount();
  }

  function peek(id) {
    var item = frames[id];
    if (!item) return;
    item.box.classList.add("peek");
    if (peekTimers[id]) clearTimeout(peekTimers[id]);
    peekTimers[id] = setTimeout(function () {
      item.box.classList.remove("peek");
      delete peekTimers[id];
    }, 6000);
  }

  function applyPrivacy() {
    document.body.classList.toggle("privacy-off", !privacyHidden);
    if (privacyBtn) {
      privacyBtn.classList.toggle("on", privacyHidden);
      privacyBtn.setAttribute("aria-pressed", privacyHidden ? "true" : "false");
      privacyBtn.title = privacyHidden
        ? "Чувствительные данные скрыты — нажмите, чтобы показать"
        : "Чувствительные данные открыты — нажмите, чтобы скрыть";
    }
    try { localStorage.setItem("sia_privacy", privacyHidden ? "1" : "0"); } catch (e) {}
  }

  function togglePrivacy() {
    privacyHidden = !privacyHidden;
    Object.keys(peekTimers).forEach(function (id) { clearTimeout(peekTimers[id]); });
    peekTimers = {};
    Object.keys(frames).forEach(function (id) { frames[id].box.classList.remove("peek"); });
    applyPrivacy();
  }

  function fit() {
    var m = MODES[mode];
    device.style.width = m.width + "px";
    device.style.height = m.height + "px";

    var scale = Math.min(
      1,
      Math.max(0.2, (window.innerWidth - 20) / m.width),
      Math.max(0.2, (window.innerHeight - 20) / m.height)
    );
    device.style.transform = scale < 0.999 ? "scale(" + scale + ")" : "";
    stage.style.width = Math.round(m.width * scale) + "px";
    stage.style.height = Math.round(m.height * scale) + "px";
    if (modeBtn) modeBtn.textContent = mode === "tablet" ? "Телефон" : "Планшет";
  }

  function tickClock() {
    var now = new Date();
    var p2 = function (n) { return n < 10 ? "0" + n : String(n); };
    if (clockNode) clockNode.textContent = p2(now.getHours()) + ":" + p2(now.getMinutes());
    if (dateNode) dateNode.textContent = p2(now.getDate()) + "." + p2(now.getMonth() + 1) + "." + now.getFullYear();
  }

  window.addEventListener("message", function (event) {
    var message = event.data;
    if (!message || message.source !== "sia-widget") return;
    if (message.type === "navigate") {
      goPage(String(message.page || message.active || ""));
      return;
    }
    if (message.type === "action") {
      sendCommand(message);
    }
  });

  device = document.getElementById("device");
  stage = document.getElementById("stage");
  canvas = document.getElementById("canvas");
  hintBar = document.getElementById("hintBar");
  linkText = document.getElementById("linkText");
  linkChip = document.getElementById("linkChip");
  benchBadge = document.getElementById("benchBadge");
  clockNode = document.getElementById("clock");
  dateNode = document.getElementById("clockDate");
  modeBtn = document.getElementById("modeToggle");
  privacyBtn = document.getElementById("privacyToggle");
  try { privacyHidden = localStorage.getItem("sia_privacy") !== "0"; } catch (e) { privacyHidden = true; }
  if (privacyBtn) privacyBtn.addEventListener("click", togglePrivacy);
  applyPrivacy();

  var projectName = document.getElementById("projectName");
  var deviceName = document.getElementById("deviceName");
  if (projectName) projectName.textContent = OPERATOR.project || PANEL.name || "Панель оператора";
  if (deviceName) deviceName.textContent = OPERATOR.device || "ESP32-S3";

  var headerSettings = (PANEL && PANEL.settings && PANEL.settings.header) || {};
  var headerNode = document.querySelector(".hmi-header");
  if (headerNode) headerNode.style.display = headerSettings.show === false ? "none" : "";
  if (canvas) canvas.style.top = headerSettings.show === false ? "0px" : "";
  var clockWrap = headerNode ? headerNode.querySelector(".clock-wrap") : null;
  if (clockWrap) clockWrap.style.display = headerSettings.showClock === false ? "none" : "";
  if (linkChip) linkChip.style.display = headerSettings.showStatus === false ? "none" : "";
  if (benchBadge) benchBadge.style.display = headerSettings.showStatus === false ? "none" : "";

  if (modeBtn) {
    modeBtn.addEventListener("click", function () {
      mode = mode === "tablet" ? "phone" : "tablet";
      mount();
      fit();
    });
  }

  window.addEventListener("resize", fit);

  mount();
  fit();
  tickClock();
  var pollMs = Number(PANEL.settings && PANEL.settings.pollMs);
  if (!isFinite(pollMs) || pollMs < 50) {
    pollMs = 1000;
  }
  poll();
  setInterval(poll, pollMs);
  setInterval(tickClock, 1000);
})();
