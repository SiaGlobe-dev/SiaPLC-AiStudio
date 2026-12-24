/* SiaGlobe: параметры виджета. В srcdoc-встраивании (панель/HMI) widget.json
   запрашивать нельзя — относительный URL уходит в корень и даёт 404;
   параметры приходят сообщением из панели. */
function siaWidgetJsonFetch() {
  if (window.__siaEmbedded) {
    // Встроенный виджет: не ходим в сеть, отдаём пустой ответ — у всех
    // потребителей .then(...).catch(...) остаётся без unhandled rejection.
    return Promise.resolve({
      ok: false,
      json: function () { return Promise.resolve({}); }
    });
  }
  return fetch("widget.json", { cache: "no-store" });
}
/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
(function () {
  function isOff(v) {
    if (v === false || v === 0 || v == null) return true;
    var t = String(v).toLowerCase();
    return t === "0" || t === "false" || t === "no" || t === "off";
  }
  function apply(demo) {
    var btn = document.getElementById("btn");
    if (!btn) return;
    btn.textContent = demo.label != null ? demo.label : "Кнопка";
    var kind = demo.kind || "ghost";
    btn.className = "action-btn kind-" + kind;
    btn.disabled = !isOff(demo.disabled) && !!demo.disabled && String(demo.disabled) !== "false" && demo.disabled !== "0";
  }
  function run() {
    var demo = { label: "Старт", kind: "primary", disabled: false, action: "" };
    var query = new URLSearchParams(window.location.search || "");
    function applyQuery() {
      if (query.get("label") != null) demo.label = query.get("label");
      if (query.get("kind") != null) demo.kind = query.get("kind");
      if (query.get("disabled") != null) demo.disabled = query.get("disabled");
      if (query.get("action") != null) demo.action = query.get("action");
    }
    applyQuery();
    var btn = document.getElementById("btn");
    if (btn) {
      btn.addEventListener("click", function () {
        if (btn.disabled) return;
        try {
          window.parent.postMessage({
            source: "sia-widget",
            type: "action",
            action: demo.action || "",
            payload: {}
          }, "*");
        } catch (e) {}
      });
    }
    window.addEventListener("message", function (event) {
      var msg = event.data;
      if (!msg || msg.source !== "sia-scene" || msg.type !== "values") return;
      var v = msg.values || {};
      Object.keys(v).forEach(function (k) { demo[k] = v[k]; });
      apply(demo);
    });
    siaWidgetJsonFetch().then(function (r) { return r.json(); }).then(function (w) {
      var p = (w && (w.params || w.demo)) || {};
      Object.keys(p).forEach(function (k) { demo[k] = p[k]; });
      applyQuery(); apply(demo);
    }).catch(function () { apply(demo); });
  }
  if (document.readyState !== "loading") run(); else document.addEventListener("DOMContentLoaded", run);
})();
