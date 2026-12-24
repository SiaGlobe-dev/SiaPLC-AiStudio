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
  function isOn(value) {
    if (value === true || value === 1) return true;
    if (value === false || value === 0 || value == null) return false;
    var text = String(value).toLowerCase();
    return text === "1" || text === "true" || text === "on" || text === "yes";
  }

  function apply(demo) {
    var on = isOn(demo.on);
    var card = document.getElementById("card");
    var dot = document.getElementById("dot");
    var title = document.getElementById("title");
    var state = document.getElementById("state");

    if (card) card.classList.toggle("on", on);
    if (title) title.textContent = demo.title || "Лампа";
    if (state) state.textContent = on ? "ВКЛ" : "ВЫКЛ";
    if (dot) {
      var color = on ? (demo.colorOn || "#34d399") : (demo.colorOff || "#334155");
      dot.style.background = color;
      dot.style.boxShadow = on
        ? "0 0 0 3px rgba(255,255,255,0.08), 0 0 14px " + color
        : "inset 0 0 0 2px rgba(255,255,255,0.06)";
    }
  }

  function run() {
    var demo = { title: "Насос", on: false, colorOn: "#34d399", colorOff: "#334155" };
    var query = new URLSearchParams(window.location.search || "");

    function applyQuery() {
      if (query.get("title") != null) demo.title = query.get("title");
      if (query.get("on") != null) demo.on = query.get("on");
      if (query.get("colorOn") != null) demo.colorOn = query.get("colorOn");
      if (query.get("colorOff") != null) demo.colorOff = query.get("colorOff");
    }
    applyQuery();

    window.addEventListener("message", function (event) {
      var message = event.data;
      if (!message || message.source !== "sia-scene" || message.type !== "values") return;
      var values = message.values || {};
      Object.keys(values).forEach(function (key) { demo[key] = values[key]; });
      apply(demo);
    });

    siaWidgetJsonFetch()
      .then(function (r) { return r.json(); })
      .then(function (widget) {
        var p = (widget && (widget.params || widget.demo)) || {};
        if (p.title != null) demo.title = p.title;
        if (p.on != null) demo.on = p.on;
        if (p.colorOn != null) demo.colorOn = p.colorOn;
        if (p.colorOff != null) demo.colorOff = p.colorOff;
        applyQuery();
        apply(demo);
      })
      .catch(function () { apply(demo); });
  }

  if (document.readyState !== "loading") run();
  else document.addEventListener("DOMContentLoaded", run);
})();
