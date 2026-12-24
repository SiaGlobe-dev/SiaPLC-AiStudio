/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// Зонд ошибок JS. WebView2 внедряет его в КАЖДЫЙ кадр (включая iframe виджетов)
/// до выполнения скриптов страницы — поэтому ловятся ошибки, случившиеся при
/// загрузке виджета, а не только после неё.
///
/// Что перехватывается:
///   • window «error»: исключения скриптов (сообщение, файл, строка, столбец, стек);
///   • window «error» в фазе перехвата: битые ресурсы (img/link/script и т. п.);
///   • «unhandledrejection»: отклонённые промисы без catch;
///   • console.error и console.warn — текст вызова.
///
/// Накопленное лежит в window.__siaJsErrors (до 200 записей) — харнесс забирает
/// его из same-origin iframe и кладёт в отчёт (правило R09). Каждая ошибка тут же
/// уходит в хост через chrome.webview.postMessage({type:'js-error'}) — хост пишет
/// её в logs\app.log, поэтому журнал полный даже когда страница не дожила до замера.
/// </summary>
public static class JsErrorProbe
{
    public const string Script = """
(function () {
  if (window.__siaProbe) { return; }
  window.__siaProbe = true;

  var list = [];
  window.__siaJsErrors = list;

  function text(value) {
    if (value === null || value === undefined) return '';
    if (typeof value === 'string') return value;
    if (typeof value === 'number' || typeof value === 'boolean') return String(value);
    if (value && value.message) return String(value.message);
    try { return JSON.stringify(value); } catch (e) { return String(value); }
  }

  function report(record) {
    try {
      if (window.chrome && chrome.webview && typeof chrome.webview.postMessage === 'function') {
        chrome.webview.postMessage({ type: 'js-error', error: record, href: location.href });
        return;
      }
    } catch (e) {}
    try {
      if (window.top && window.top !== window && typeof window.top.__siaReportJsError === 'function') {
        window.top.__siaReportJsError(record, location.href);
      }
    } catch (e) {}
  }

  function push(type, message, extra) {
    try {
      var record = { type: type, text: text(message), ts: Date.now() };
      if (extra) {
        for (var key in extra) {
          var value = extra[key];
          if (value !== undefined && value !== null && value !== '') {
            record[key] = text(value);
          }
        }
      }
      list.push(record);
      if (list.length > 200) { list.shift(); }
      report(record);
    } catch (e) {}
  }

  window.addEventListener('error', function (event) {
    try {
      var target = event && event.target;
      if (target && target !== window && target.nodeType === 1) {
        var src = target.currentSrc || target.src || target.href || '';
        push('resource', (target.tagName || 'элемент') + ' не загрузился: ' + src, { source: location.href });
        return;
      }
      push('error', (event && event.message) || 'исключение', {
        source: event && event.filename,
        line: event && event.lineno,
        col: event && event.colno,
        stack: event && event.error && event.error.stack ? event.error.stack : ''
      });
    } catch (e) {}
  }, true);

  window.addEventListener('unhandledrejection', function (event) {
    try {
      var reason = event && event.reason;
      push('rejection', reason && reason.message ? reason.message : reason, {
        stack: reason && reason.stack ? reason.stack : ''
      });
    } catch (e) {}
  });

  ['error', 'warn'].forEach(function (level) {
    try {
      var original = console[level];
      console[level] = function () {
        try {
          var parts = [];
          for (var i = 0; i < arguments.length; i++) { parts.push(text(arguments[i])); }
          push('console.' + level, parts.join(' '));
        } catch (e) {}
        if (original) {
          try { return original.apply(console, arguments); } catch (e) {}
        }
        return undefined;
      };
    } catch (e) {}
  });

  // Сетевые 404/503 не попадают в window.onerror: перехватываем не-2xx ответы
  // fetch и ошибки сети отдельным типом 'http', иначе DevTools чист, а баг жив.
  try {
    var nativeFetch = window.fetch;
    if (typeof nativeFetch === 'function') {
      window.fetch = function (input, init) {
        var url = typeof input === 'string' ? input : (input && input.url ? input.url : '');
        return nativeFetch.apply(this, arguments).then(function (response) {
          try {
            if (response && response.ok === false) {
              push('http', 'HTTP ' + response.status + ' ' + url, { status: response.status, source: url });
            }
          } catch (e) {}
          return response;
        }, function (error) {
          try {
            push('http', 'fetch error: ' + (error && error.message ? error.message : error), { source: url });
          } catch (e) {}
          throw error;
        });
      };
    }
  } catch (e) {}
})();
""";
}
