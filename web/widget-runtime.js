/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Мост кита в Studio: bindings читают /api/state, события шлют /api/command.
// Скрипт добавляется сервером в widget.html, сами киты остаются неизменными.
// Здесь же — тема: data-theme="dark|black|light" и параметры accent/surface.

// --- единая тема виджета: виджет не знает цветов, только переменные ---
(function () {
  var KEY = "sia-theme";
  var root = document.documentElement;

  function fromUrl(name) {
    try {
      return new URLSearchParams(location.search).get(name);
    } catch (e) {
      return null;
    }
  }

  function normalize(theme) {
    var text = String(theme || "").toLowerCase();
    return (text === "black" || text === "light") ? text : "dark";
  }

  function apply(theme, remember) {
    var next = normalize(theme);
    root.setAttribute("data-theme", next);
    // Холст кадра красится схемой цвета: она обязана меняться вместе с темой,
    // иначе в светлой теме холст останется чёрным и даст чёрные треугольники в углах.
    root.style.colorScheme = next === "light" ? "light" : "dark";

    var surface = fromUrl("surface");
    if (surface) {
      root.setAttribute("data-surface", surface);
    }

    var accent = fromUrl("accent");
    if (accent && accent !== "auto") {
      root.setAttribute("data-accent", accent);
    } else {
      root.removeAttribute("data-accent");
    }

    if (remember) {
      try { localStorage.setItem(KEY, normalize(theme)); } catch (e) { /* без хранилища */ }
    }
  }

  var stored = null;
  try { stored = localStorage.getItem(KEY); } catch (e) { stored = null; }
  apply(fromUrl("theme") || stored || "dark", false);

  if (!document.querySelector("link[data-sia-theme]")) {
    var link = document.createElement("link");
    link.rel = "stylesheet";
    link.href = "/theme.css";
    link.setAttribute("data-sia-theme", "1");
    (document.head || root).appendChild(link);
  }

  window.SiaTheme = {
    set: function (theme) { apply(theme, true); },
    get: function () { return root.getAttribute("data-theme") || "dark"; }
  };

  window.addEventListener("message", function (event) {
    if (!event || !event.data || event.data.source !== "sia-theme") { return; }
    apply(event.data.theme, true);
    // Хост присылает и сам набор переменных: применяем сразу, без ожидания theme.css.
    var vars = event.data.vars;
    if (vars && typeof vars === "object") {
      Object.keys(vars).forEach(function (name) {
        if (name.indexOf("--") === 0 && typeof vars[name] === "string" && vars[name]) {
          root.style.setProperty(name, vars[name]);
        }
      });
    }
  });

  window.addEventListener("storage", function (event) {
    if (event && event.key === KEY) {
      apply(event.newValue, false);
    }
  });
})();

(function () {
  if (window.__siaWidgetRuntime) return;
  window.__siaWidgetRuntime = true;

  var widget = null;
  var widgetId = "";
  var lastVersion = -1;
  var started = false;

  function urlParam(name) {
    try {
      return new URLSearchParams(location.search).get(name);
    } catch (e) {
      return null;
    }
  }

  function numberParam(name) {
    var text = urlParam(name);
    if (text == null || text === "") {
      return null;
    }
    var value = Number(String(text).replace(",", "."));
    return isFinite(value) ? value : null;
  }

  // Параметры паспорта (стандарт 2.0) накладываем поверх demo.
  function applyParams(demo) {
    var title = urlParam("title");
    if (title) { demo.title = title; }

    var unit = urlParam("unit");
    if (unit != null) { demo.unit = unit; }

    var min = numberParam("min");
    if (min != null) { demo.min = min; }

    var max = numberParam("max");
    if (max != null) { demo.max = max; }

    var warn = numberParam("warnHigh");
    if (warn != null) { demo.warn = warn; }

    var alarm = numberParam("alarmHigh");
    if (alarm != null) { demo.alarm = alarm; }

    var decimals = numberParam("decimals");
    if (decimals != null) { demo.decimals = decimals; }
  }

  function boot() {
    if (!window.WBox || !document.getElementById("wb")) {
      setTimeout(boot, 120);
      return;
    }

    fetch("widget.json", { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .then(function (w) {
        widget = w || {};
        widgetId = widget.id || "";
        started = true;
        refresh();
        setInterval(refresh, 1000);
      })
      .catch(function () {
        // кит без widget.json — оставляем его собственную страницу
      });
  }

  function refresh() {
    fetch("/api/state", { cache: "no-store" })
      .then(function (r) { return r.json(); })
      .then(function (state) {
        var version = Number(state && state.version != null ? state.version : 0);
        // Если сам кит уже перерисовал страницу, наш маркер исчез — вернём привязки.
        if (version === lastVersion && document.querySelector("#wb [data-sia-runtime]")) return;
        lastVersion = version;
        render(state || {});
      })
      .catch(function () {});
  }

  function render(state) {
    var demo = {};
    if (widget.demo) {
      try { demo = JSON.parse(JSON.stringify(widget.demo)); } catch (e) { demo = {}; }
    }
    if (!demo.type) demo.type = "text";
    if (!demo.text) demo.text = widget.name || "";
    applyParams(demo);

    var values = state.values || {};
    (widget.bindings || []).forEach(function (binding) {
      var tag = binding && binding.tag;
      if (!tag || (binding.direction && binding.direction !== "read")) return;
      if (!Object.prototype.hasOwnProperty.call(values, tag)) return;
      var value = values[tag];
      if (binding.type === "bool") {
        demo.on = value === true || value === 1 || value === "1" || value === "да";
      } else {
        demo.value = value;
      }
      demo.tag = tag;
    });

    var host = document.getElementById("wb");
    if (!host || !window.WBox) return;
    host.innerHTML = window.WBox.page(demo) +
      '<div data-sia-runtime="1" style="display:none"></div>';
    wire(demo);
  }

  function wire(demo) {
    var events = widget.events || [];
    var action = demo.action || (events[0] && events[0].name) || "";
    if (!action) return;

    var buttons = document.querySelectorAll("#wb .opbtn, #wb .mini");
    for (var i = 0; i < buttons.length; i++) {
      var button = buttons[i];
      if (button.getAttribute("data-sia-wired") === "1") continue;
      button.setAttribute("data-sia-wired", "1");
      button.addEventListener("click", function (event) {
        event.preventDefault();
        fetch("/api/command", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            widget: widgetId,
            action: action,
            params: demo
          })
        }).catch(function () {});
      });
    }
  }

  boot();
})();
