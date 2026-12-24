/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// Полный перехват ошибок страницы редактора интерфейса: исключения,
// промисы, console.error/warn, битые ресурсы и не-2xx fetch. Всё уходит
// в студию на /api/web/js-errors/report и видно через /api/web/js-errors.
(function () {
  if (window.__siaEditorErrorProbe) { return; }
  window.__siaEditorErrorProbe = true;

  var list = [];
  window.__siaEditorErrors = list;

  function text(value) {
    if (value === null || value === undefined) { return ""; }
    if (typeof value === "string") { return value; }
    if (typeof value === "number" || typeof value === "boolean") { return String(value); }
    if (value && value.message) { return String(value.message); }
    try { return JSON.stringify(value); } catch (e) { return String(value); }
  }

  function record(type, message, extra) {
    var item = { type: type, text: text(message), ts: Date.now(), href: location.href };
    if (extra) {
      Object.keys(extra).forEach(function (key) {
        var value = extra[key];
        if (value !== undefined && value !== null && value !== "") { item[key] = value; }
      });
    }
    list.push(item);
    if (list.length > 200) { list.shift(); }
    try {
      originalError.call(console, "[JS]", item.type, item.text);
    } catch (e) {}
    try {
      fetch("/api/web/js-errors/report", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(item)
      }).catch(function () {});
    } catch (e) {}
  }

  var originalError = console.error;
  window.addEventListener("error", function (event) {
    try {
      var target = event && event.target;
      if (target && target !== window && target.nodeType === 1) {
        var source = target.currentSrc || target.src || target.href || "";
        record("resource", (target.tagName || "элемент") + " не загрузился: " + source);
        return;
      }
      record("error", (event && event.message) || "исключение", {
        source: event && event.filename,
        line: event && event.lineno,
        col: event && event.colno,
        stack: event && event.error && event.error.stack ? event.error.stack : ""
      });
    } catch (e) {}
  }, true);

  window.addEventListener("unhandledrejection", function (event) {
    try {
      var reason = event && event.reason;
      record("rejection", reason && reason.message ? reason.message : reason, {
        stack: reason && reason.stack ? reason.stack : ""
      });
    } catch (e) {}
  });

  ["error", "warn"].forEach(function (level) {
    try {
      var original = console[level];
      console[level] = function () {
        try {
          var parts = [];
          for (var i = 0; i < arguments.length; i++) { parts.push(text(arguments[i])); }
          record("console." + level, parts.join(" "));
        } catch (e) {}
        if (original) {
          try { return original.apply(console, arguments); } catch (e) {}
        }
        return undefined;
      };
    } catch (e) {}
  });

  try {
    var nativeFetch = window.fetch;
    if (typeof nativeFetch === "function") {
      window.fetch = function (input, init) {
        var url = typeof input === "string" ? input : (input && input.url ? input.url : "");
        return nativeFetch.apply(this, arguments).then(function (response) {
          try {
            if (response && response.ok === false && url.indexOf("/api/web/js-errors/report") < 0) {
              record("http", "HTTP " + response.status + " " + url, { status: response.status, source: url });
            }
          } catch (e) {}
          return response;
        }, function (error) {
          try {
            if (url.indexOf("/api/web/js-errors/report") < 0) {
              record("http", "fetch error: " + (error && error.message ? error.message : error), { source: url });
            }
          } catch (e) {}
          throw error;
        });
      };
    }
  } catch (e) {}
})();
