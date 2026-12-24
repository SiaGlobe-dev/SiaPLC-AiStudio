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
/* Настройка домашней сети: SSID и пароль уходят в NVS платы, в прошивке их нет. */
(function () {
  var demo = { title: "ДОМАШНЯЯ СЕТЬ", apName: "Elka-2027", buttonSave: "Сохранить", buttonForget: "Забыть сеть" };
  var els = {};

  function post(action, payload) {
    try {
      window.parent.postMessage({ source: "sia-widget", type: "action", action: action, payload: payload || {} }, "*");
    } catch (e) {}
  }

  function setMessage(text, isError) {
    if (!els.message) return;
    els.message.textContent = text || "";
    els.message.className = "message" + (isError ? " error" : "");
  }

  function applyValues(values) {
    if (!values) return;
    var configured = values.wifiConfigured === true || values.wifiConfigured === "true";
    if (els.state) {
      els.state.textContent = configured
        ? ("сохранена: " + (values.wifiSsid || ""))
        : "не настроена";
    }
    if (els.ssid && !els.ssid.value && values.wifiSsid) {
      els.ssid.value = values.wifiSsid;
    }
    if (els.hint && values.wifiSetupHint) {
      els.hint.textContent = values.wifiSetupHint;
    }
    if (els.save) els.save.disabled = false;
  }

  function start() {
    els.root = document.getElementById("root");
    els.title = document.getElementById("title");
    els.state = document.getElementById("state");
    els.ssid = document.getElementById("ssid");
    els.pass = document.getElementById("pass");
    els.save = document.getElementById("save");
    els.forget = document.getElementById("forget");
    els.hint = document.getElementById("hint");
    els.message = document.getElementById("message");
    els.title.textContent = demo.title;
    els.save.textContent = demo.buttonSave;
    els.forget.textContent = demo.buttonForget;

    els.save.addEventListener("click", function () {
      var ssid = (els.ssid.value || "").trim();
      var pass = els.pass.value || "";
      if (!ssid) { setMessage("Укажите имя домашней сети.", true); return; }
      if (pass.length > 0 && pass.length < 8) { setMessage("Пароль короче 8 символов — проверьте.", true); return; }
      setMessage("Сохраняю и перезапускаю Wi-Fi…");
      post("wifi.save", { ssid: ssid, pass: pass });
    });

    els.forget.addEventListener("click", function () {
      setMessage("Удаляю сохранённую сеть…");
      post("wifi.forget", {});
    });

    window.addEventListener("message", function (event) {
      var message = event.data;
      if (!message || message.source !== "sia-scene" || message.type !== "values") return;
      applyValues(message.values || {});
    });

    siaWidgetJsonFetch().then(function (r) { return r.json(); }).then(function (w) {
      var p = (w && (w.params || w.demo)) || {};
      Object.keys(p).forEach(function (key) { demo[key] = p[key]; });
      els.title.textContent = demo.title;
      els.save.textContent = demo.buttonSave;
      els.forget.textContent = demo.buttonForget;
    }).catch(function () {});
  }

  if (document.readyState !== "loading") start(); else document.addEventListener("DOMContentLoaded", start);
})();