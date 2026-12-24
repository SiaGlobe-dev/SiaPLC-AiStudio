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
  var SEG_MAP = {
    "0": "abcdef", "1": "bc", "2": "abged", "3": "abgcd", "4": "fgbc", "5": "afgcd",
    "6": "afgedc", "7": "abc", "8": "abcdefg", "9": "abcdfg", "-": "g", " ": ""
  };

  var state = {
    format: "HH:MM:SS",
    seconds_small: true,
    showSeconds: true,
    blink: true,
    size: 150,
    color: "#ffd166",
    deviceTime: ""
  };

  function pad(n) { return String(n).padStart(2, "0"); }

  function localTime() {
    var d = new Date();
    return pad(d.getHours()) + ":" + pad(d.getMinutes()) + ":" + pad(d.getSeconds());
  }

  // Время платы важнее часов браузера: по нему видно, что NTP сработал.
  function currentTime() {
    var t = String(state.deviceTime || "");
    return /^\d\d:\d\d:\d\d$/.test(t) ? t : localTime();
  }

  function cell(ch) {
    if (ch === ":") { return '<div class="seg-digit seg-colon"></div>'; }
    if (ch === ".") { return '<div class="seg-digit seg-dot"></div>'; }
    var lit = SEG_MAP[ch] != null ? SEG_MAP[ch] : "";
    var bars = "";
    ["a", "b", "c", "d", "e", "f", "g"].forEach(function (s) {
      bars += '<i class="seg-bar seg-' + s + (lit.indexOf(s) >= 0 ? " on" : "") + '"></i>';
    });
    return '<div class="seg-digit">' + bars + "</div>";
  }

  function cells(str) {
    return String(str || "").split("").map(cell).join("");
  }

  // Размер считаем от карточки: 4 большие цифры + двоеточие + маленькие секунды.
  // Никаких transform-пересчётов на каждый тик — поэтому картинка не дёргается.
  function fitSize() {
    var host = document.getElementById("wb");
    if (!host) { return; }
    var w = host.clientWidth || 0;
    var h = host.clientHeight || 0;
    if (w <= 0 || h <= 0) { return; }
    // Поля карточки: цифры не должны липнуть к рамке и уезжать за неё.
    w -= 16;
    h -= 16;
    // Ширина одной цифры в наборе: четыре цифры, двоеточие, зазоры и поля.
    var byWidth = w / (state.showSeconds ? 6.4 : 5.5);
    var byHeight = h / 1.9;
    var px = Math.floor(Math.min(byWidth, byHeight));
    if (px < 24) { px = 24; }
    if (px > 240) { px = 240; }
    state.size = px;
  }

  function render() {
    var host = document.getElementById("wb");
    if (!host) { return; }

    var time = currentTime();
    state.showSeconds = String(state.format || "HH:MM:SS").toUpperCase().indexOf("SS") >= 0;
    fitSize();
    var px = parseFloat(state.size);
    if (!(px > 0)) { px = 150; }
    px = Math.round(px);

    // Один блок: часы и секунды не могут разъехаться по строкам.
    // Секунды справа и меньше — через zoom, чтобы они занимали меньше места в раскладке.
    var wrapStyle = "display:inline-flex;flex-wrap:nowrap;align-items:center;justify-content:center;" +
      "gap:12px;margin:0 auto;white-space:nowrap;max-width:none;" +
      "--seg-color:" + state.color + ";--seg-w:" + px + "px;--seg-h:" + Math.round(px * 1.7) + "px";
    var bigStyle = "flex:0 0 auto";
    var smallStyle = "flex:0 0 auto;align-self:center;zoom:0.55;margin-left:-4px";
    var seconds = state.showSeconds
      ? (state.seconds_small
        ? '<span class="seg-display seg-small" style="' + smallStyle + '">' + cells(time.slice(6)) + "</span>"
        : '<span class="seg-display" style="' + smallStyle + '">' + cells(time.slice(6)) + "</span>")
      : "";
    var inner = '<div class="seg-wrap' + (state.blink ? " seg-blink" : "") + '" style="' + wrapStyle + '">' +
      '<div class="seg-display" style="' + bigStyle + '">' + cells(time.slice(0, 5)) + "</div>" +
      seconds +
      "</div>";    if (host.dataset.rendered !== inner) {
      host.dataset.rendered = inner;
      host.innerHTML = inner;
    }
  }

  function apply(demo) {
    ["format", "seconds_small", "blink", "size", "color"].forEach(function (k) {
      if (demo[k] != null) { state[k] = demo[k]; }
    });
    if (typeof state.seconds_small === "string") {
      state.seconds_small = state.seconds_small === "true" || state.seconds_small === "1";
    }
    if (typeof state.blink === "string") {
      state.blink = state.blink === "true" || state.blink === "1";
    }
    render();
  }

  function run() {
    var demo = {
      format: "HH:MM:SS", seconds_small: true, blink: true, size: 150, color: "#ffd166"
    };
    var query = new URLSearchParams(window.location.search || "");
    var queryHas = {};
    var liveHas = {};

    ["format", "seconds_small", "blink", "size", "color"].forEach(function (k) {
      if (query.get(k) != null) { demo[k] = query.get(k); queryHas[k] = true; }
    });
    apply(demo);

    window.addEventListener("message", function (event) {
      var msg = event.data;
      if (!msg || msg.source !== "sia-scene" || msg.type !== "values") { return; }
      var v = msg.values || {};
      Object.keys(v).forEach(function (k) {
        if (k === "time" && /^\d\d:\d\d:\d\d$/.test(String(v[k]))) { state.deviceTime = String(v[k]); }
        demo[k] = v[k];
        liveHas[k] = true;
      });
      apply(demo);
    });

    siaWidgetJsonFetch().then(function (r) { return r.json(); }).then(function (w) {
      var p = (w && (w.params || w.demo)) || {};
      Object.keys(p).forEach(function (k) { if (!queryHas[k] && !liveHas[k]) { demo[k] = p[k]; } });
      apply(demo);
    }).catch(function () { /* остаются значения по умолчанию */ });

    // Секунды идут и без прихода состояния: время платы обновляется, когда приходит.
    window.addEventListener("resize", render);
    // Первый расчёт — после того как кадр получил размер.
    setTimeout(render, 50);
    // Дальше ровно по границе секунды, чтобы не мигало и не дёргалось.
    (function tick() {
      render();
      var now = Date.now();
      setTimeout(tick, 1000 - (now % 1000) + 10);
    })();
  }

  if (document.readyState !== "loading") { run(); } else { document.addEventListener("DOMContentLoaded", run); }
})();
