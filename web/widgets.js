/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// SiaWidgetBox — рендер виджетов ТОЧНО как в SiaVisualizer (перенос из его web/app.js).
// Виджет описывается JSON (демо-описание), рисуется классами из panel.css (стили Visualizer).
(function () {
  function esc(s) { return String(s == null ? "" : s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;"); }
  function pad(n) { return String(n).padStart(2, "0"); }
  function fmtNum(v) { var n = parseFloat(String(v).replace(",", ".")); if (isNaN(n)) return String(v == null ? "" : v); return (n % 1 === 0) ? String(n) : n.toFixed(1); }
  function numFor(d) {
    if (d.value != null) { var n = parseFloat(d.value); if (!isNaN(n)) return n; }
    if (d.tag) { var t = String(d.tag).toLowerCase();
      if (/temp/.test(t)) return 22; if (/press|davl/.test(t)) return 6; if (/hum|vlazh/.test(t)) return 55;
      if (/level/.test(t)) return 62; if (/load/.test(t)) return 47; if (/flow/.test(t)) return 12; if (/rpm/.test(t)) return 1450; }
    var mn = (d.min != null ? d.min : 0), mx = (d.max != null ? d.max : 100); return Math.round((mn + mx) / 2);
  }
  function bitFor(d) { return d.on !== false; }
  function nowStr(sec) { var d = new Date(); return pad(d.getHours()) + ":" + pad(d.getMinutes()) + (sec ? (":" + pad(d.getSeconds())) : ""); }

  var SEG_MAP = { "0": "abcdef", "1": "bc", "2": "abged", "3": "abgcd", "4": "fgbc", "5": "afgcd", "6": "afgedc", "7": "abc", "8": "abcdefg", "9": "abcdfg", "-": "g", " ": "", "_": "d", "E": "afged", "F": "afge", "H": "bcefg", "L": "def", "P": "abefg", "A": "abcefg", "r": "eg", "C": "adef", "U": "bcdef", "o": "cdeg" };
  function segLit(ch) { var l = SEG_MAP[ch]; if (l === undefined) l = SEG_MAP[String(ch).toUpperCase()] || ""; return l; }
  function segCellHtml(ch) { if (ch === ":") return '<div class="seg-digit seg-colon"></div>'; if (ch === ".") return '<div class="seg-digit seg-dot"></div>'; var lit = segLit(ch), bars = "";["a", "b", "c", "d", "e", "f", "g"].forEach(function (s) { bars += '<i class="seg-bar seg-' + s + (lit.indexOf(s) >= 0 ? " on" : "") + '"></i>'; }); return '<div class="seg-digit">' + bars + "</div>"; }
  function segCellsHtml(str) { return String(str == null ? "" : str).split("").map(segCellHtml).join(""); }
  function segDisplay(str) { return '<div class="seg-display">' + segCellsHtml(str) + "</div>"; }
  function segWrap(d, inner, opts) { opts = opts || {}; var px = parseFloat(d.size); if (!(px > 0)) px = 46; px = Math.round(px); var h = Math.round(px * 1.7); var attrs = ""; if (opts.segclock) attrs += ' data-segclock="1" data-fmt="' + (opts.wsec ? "HH:MM:SS" : "HH:MM") + '"' + (opts.small ? ' data-small="1"' : ""); var cls = "seg-wrap" + (opts.blink ? " seg-blink" : ""); return '<div class="' + cls + '"' + attrs + ' style="--seg-color:' + esc(d.color || "#ffd166") + ";--seg-w:" + px + "px;--seg-h:" + h + 'px">' + inner + "</div>"; }
  function clockParts(txt, small) { var p = String(txt).split(":"); var colon = '<span class="cln">:</span>'; var sec = (p[2] != null) ? (colon + '<span class="clk-s' + (small ? " small" : "") + '">' + esc(p[2]) + "</span>") : ""; return '<span class="clk-h">' + esc(p[0] || "") + "</span>" + colon + '<span class="clk-m">' + esc(p[1] || "") + "</span>" + sec; }
  function fieldHtml(x, val) {
    var t = x.type || "text"; var v = (val == null ? (x.value == null ? "" : x.value) : val);
    if (t === "select") return '<select class="fld">' + (x.options || []).map(function (o) { return "<option" + ((o === v) ? " selected" : "") + ">" + esc(o) + "</option>"; }).join("") + "</select>";
    if (t === "bool") return '<label class="switch"><input type="checkbox"' + ((v === true || v === "да" || v === 1 || v === "1") ? " checked" : "") + "><span></span></label>";
    if (t === "number") return '<input class="fld" type="text" inputmode="decimal" value="' + esc(v) + '">';
    return '<input class="fld" type="' + (x.secret ? "password" : "text") + '" placeholder="' + esc(x.placeholder || "") + '" value="' + esc(v) + '">';
  }

  function inner(d) {
    var t = d.type || "value";
    if (t === "clock") { var f = String(d.format || "HH:MM:SS").toUpperCase(); var sec = (f.indexOf("SS") >= 0); return '<div class="clock">' + clockParts(nowStr(sec), false) + "</div>"; }
    if (t === "segclock") { var sf = String(d.format || "HH:MM").toUpperCase(); var wsec = (sf.indexOf("SS") >= 0); var small = (d.seconds_small === true || d.small_seconds === true || d.sec_small === true || d.seconds === "small"); var blink = (d.blink === true || d.blink === 1 || d.colon_blink === true); var tnow = nowStr(wsec); var scInner = (!wsec || !small) ? segDisplay(tnow) : (segDisplay(tnow.slice(0, 5)) + '<div class="seg-display seg-small">' + segCellsHtml(tnow.slice(6)) + "</div>"); return segWrap(d, scInner, { segclock: true, wsec: wsec, small: small, blink: blink }); }
    if (t === "segdigits") { var dg = parseInt(d.digits, 10); if (!(dg > 0)) dg = 4; var sv = String(Math.round(numFor(d))); while (sv.length < dg) sv = " " + sv; return segWrap(d, segDisplay(sv) + (d.unit ? ('<div class="seg-unit">' + esc(d.unit) + "</div>") : ""), {}); }
    if (t === "pump") { var po = bitFor(d); return '<div class="act act-pump' + (po ? " on" : "") + '"><div class="volute"><div class="impeller"></div></div><div class="act-meta"><div class="act-st">' + (po ? "КАЧАЕТ" : "СТОП") + "</div></div></div>"; }
    if (t === "valve") { var vo = bitFor(d); return '<div class="act act-valve' + (vo ? " on" : "") + '"><div class="bowtie"></div><div class="act-meta"><div class="act-st">' + (vo ? "ОТКРЫТ" : "ЗАКРЫТ") + "</div></div></div>"; }
    if (t === "motor") { var mo = bitFor(d); return '<div class="act act-motor' + (mo ? " on" : "") + '"><div class="mbody"><div class="mfins"></div></div><div class="mshaft"></div><div class="mfan"></div><div class="act-meta"><div class="act-st">' + (mo ? "РАБОТА" : "СТОП") + "</div></div></div>"; }
    if (t === "flow") { var fv = numFor(d), fon = (fv > 0); return '<div class="act act-flow' + (fon ? " on" : "") + '"><div class="fpipe"><div class="fstream"></div></div><div class="act-meta"><div class="act-val">' + esc(fmtNum(fv)) + (d.unit ? (" " + esc(d.unit)) : "") + "</div></div></div>"; }
    if (t === "heater" || t === "relay") { var ho = bitFor(d); return '<div class="act act-heat' + (ho ? " on" : "") + '"><div class="heat-ico"><i></i><i></i><i></i></div><div class="act-meta"><div class="act-st">' + (ho ? "НАГРЕВ" : "ВЫКЛ") + "</div></div></div>"; }
    if (t === "pressure") { var pv = numFor(d), pmin = (d.min != null ? d.min : 0), pmax = (d.max != null ? d.max : 10); var ppc = Math.max(0, Math.min(1, (pv - pmin) / ((pmax - pmin) || 1))); var pang = (-90 + ppc * 180).toFixed(1); return '<div class="act act-press"><div class="pgauge"><div class="pneedle" style="transform:translateX(-50%) rotate(' + pang + 'deg)"></div><div class="phub"></div></div><div class="act-meta"><div class="act-val">' + esc(fmtNum(pv)) + (d.unit ? (" " + esc(d.unit)) : " бар") + "</div></div></div>"; }
    if (t === "temperature" || t === "thermo") { var tv = numFor(d), tmin = (d.min != null ? d.min : 0), tmax = (d.max != null ? d.max : 100); var tpc = Math.max(0.05, Math.min(1, (tv - tmin) / ((tmax - tmin) || 1))); return '<div class="act act-temp"><div class="thermo"><div class="merc" style="height:' + Math.round(tpc * 100) + '%"></div><div class="bulb"></div></div><div class="act-meta"><div class="act-val">' + esc(fmtNum(tv)) + (d.unit ? (" " + esc(d.unit)) : " °C") + "</div></div></div>"; }
    if (t === "siren" || t === "buzzer") { var so = bitFor(d); return '<div class="act act-siren' + (so ? " on" : "") + '"><div class="siren"><i></i><i></i><i></i><span class="siren-core"></span></div><div class="act-meta"><div class="act-st">' + (so ? "СИРЕНА" : "ТИШИНА") + "</div></div></div>"; }
    if (t === "status") { var stv = String(d.value || d.text || "РАБОТА"); var sl = stv.toLowerCase(); var scls = (/авар|тревог|ошибк|стоп/.test(sl)) ? " alarm" : (/предупр|вниман|ожидан|пауза/.test(sl)) ? " warn" : " ok"; return '<span class="chip' + scls + '">' + esc(stv) + "</span>"; }
    if (t === "lamp") { var lon = (d.on !== false); return '<span class="lamp' + (lon ? " on" : "") + '" title="' + esc(d.title || "") + '"></span>'; }
    if (t === "lamps") return '<span class="chip">● вкл</span>';
    if (t === "button") return '<button class="opbtn">' + esc(String(d.title || d.uid || "").replace(/➕/g, "+")) + "</button>";
    if (t === "estop") return '<button class="opbtn estop">' + esc(d.title || "⚠ АВАРИЙНЫЙ СТОП") + "</button>";
    if (t === "gauge") {
      var gmn = (d.min != null ? d.min : 0), gmx = (d.max != null ? d.max : 100); var gv = numFor(d); var gpc = Math.max(0, Math.min(1, (gv - gmn) / ((gmx - gmn) || 1)));
      if (d.style === "needle" || d.style === "round") {
        var gid = "g" + Math.floor(Math.random() * 1e6); var gdeg = (-90 + gpc * 180).toFixed(1); var warn = (d.warn != null ? d.warn : null), alarm = (d.alarm != null ? d.alarm : null); var col = (alarm != null && gv >= alarm) ? "#ef4444" : ((warn != null && gv >= warn) ? "#f59e0b" : "#22c55e");
        return '<svg class="gauge" viewBox="0 0 200 132"><defs><linearGradient id="' + gid + '" x1="0%" y1="0%" x2="100%" y2="0%"><stop offset="0%" stop-color="#22c55e"/><stop offset="60%" stop-color="#f59e0b"/><stop offset="100%" stop-color="#ef4444"/></linearGradient></defs><path d="M20 100 A80 80 0 0 1 180 100" fill="none" stroke="#2b3d61" stroke-width="13" stroke-linecap="round"/><path d="M20 100 A80 80 0 0 1 180 100" fill="none" stroke="url(#' + gid + ')" stroke-width="11" stroke-linecap="round"/><line x1="100" y1="100" x2="100" y2="38" stroke="#eaf0ff" stroke-width="3" stroke-linecap="round" transform="rotate(' + gdeg + ' 100 100)"/><circle cx="100" cy="100" r="6" fill="#eaf0ff"/></svg><div class="val" style="color:' + col + '">' + esc(String(Math.round(gv))) + (d.unit ? (" " + esc(d.unit)) : "") + "</div>";
      }
      return '<div class="val">' + Math.round(gv) + (d.unit ? (" " + esc(d.unit)) : "") + '</div><div class="bar"><i style="width:' + Math.round(gpc * 100) + '%"></i></div>';
    }
    if (t === "bars") { var items = d.items || []; var mxv = Math.max.apply(null, items.map(function (i) { return parseFloat(i.value) || 0; }).concat([1])); return '<div class="bars">' + items.map(function (it) { var h = Math.round((parseFloat(it.value) || 0) / mxv * 100); return '<div class="bcol"><div class="bval">' + esc(String(it.value)) + '</div><div class="btrack"><div class="bfill" style="height:' + h + "%;background:" + (it.color || "#22c55e") + '"></div></div><div class="blab">' + esc(it.label || "") + "</div></div>"; }).join("") + "</div>"; }
    if (t === "progress") { var pmn = (d.min != null ? d.min : 0), pmx = (d.max != null ? d.max : 100); var pv2 = numFor(d); var ppc = Math.max(0, Math.min(1, (pv2 - pmn) / ((pmx - pmn) || 1))); return '<div class="val">' + Math.round(ppc * 100) + ' %</div><div class="bar"><i style="width:' + Math.round(ppc * 100) + '%"></i></div>'; }
    if (t === "level") { var lmn = (d.min != null ? d.min : 0), lmx = (d.max != null ? d.max : 100); var lv = numFor(d); var lpc = Math.max(0, Math.min(1, (lv - lmn) / ((lmx - lmn) || 1))); return '<div class="lvl"><div class="lvl-fill" style="height:' + Math.round(lpc * 100) + '%"></div></div><div class="val">' + esc(String(Math.round(lv))) + (d.unit ? (" " + esc(d.unit)) : "") + "</div>"; }
    if (t === "switch") { var onb = (d.on !== false); return '<label class="switch"><input type="checkbox"' + (onb ? " checked" : "") + " disabled><span></span></label>"; }
    if (t === "slider") { var smn = (d.min != null ? d.min : 0), smx = (d.max != null ? d.max : 100); return '<input class="svrange" type="range" min="' + smn + '" max="' + smx + '" value="' + Math.round(numFor(d)) + '" disabled><div class="val">' + Math.round(numFor(d)) + (d.unit ? (" " + esc(d.unit)) : "") + "</div>"; }
    if (t === "trend") { var pts = []; for (var i2 = 0; i2 <= 24; i2++) { var yv = (Math.sin(i2 / 2.6) * 0.5 + 0.5); var y = (100 - Math.round(yv * 74) - 12); pts.push((i2 / 24 * 100).toFixed(1) + "," + y); } return '<svg class="trendsvg" viewBox="0 0 100 100" preserveAspectRatio="none"><polyline points="' + pts.join(" ") + '" fill="none" stroke="#22c55e" stroke-width="2"/></svg>'; }
    if (t === "alarm") { return '<span class="chip alarm">🔔 авария</span>'; }
    if (t === "text") { return '<div class="textval">' + esc(d.text || d.value || d.title || "") + "</div>"; }
    if (t === "input" || t === "select") return fieldHtml(d);
    if (t === "form") { var fs = d.fields || [], html = "", i3 = 0; while (i3 < fs.length) { var a = fs[i3]; if (a.half && i3 + 1 < fs.length && fs[i3 + 1].half) { var b = fs[i3 + 1]; html += '<div class="frow2"><div class="fcell"><label class="fldl">' + esc(a.label || a.name || "") + "</label>" + fieldHtml(a, a.value) + '</div><div class="fcell"><label class="fldl">' + esc(b.label || b.name || "") + "</label>" + fieldHtml(b, b.value) + "</div></div>"; i3 += 2; } else { html += '<div class="frow"><label class="fldl">' + esc(a.label || a.name || "") + "</label>" + fieldHtml(a, a.value) + "</div>"; i3++; } } var sub = d.submit || {}; var acts = '<button class="opbtn">' + esc(sub.label || "Сохранить") + "</button>"; if (sub.cancel) { acts += '<button class="opbtn opbtn-2">' + esc(sub.cancel.label || "Отмена") + "</button>"; } return html + '<div class="formacts">' + acts + "</div>"; }
    if (t === "steps") { var curN = (typeof d.current === "number") ? d.current : 2; var srows = (d.rows || []).map(function (r, i4) { var isCur = ((i4 + 1) === curN); var mark = (isCur ? "▶" : "•") + (i4 + 1); var status = r.status || (isCur ? "сейчас" : "ждёт"); return '<tr class="' + (isCur ? "cur" : "") + '"><td class="stp">' + esc(mark) + '</td><td class="stx"><div class="sname">' + esc(r.name || "") + "</div>" + (r.desc ? ('<div class="sdesc">' + esc(r.desc) + "</div>") : "") + '</td><td class="sts">' + esc(status) + "</td></tr>"; }).join(""); return '<table class="st steps"><thead><tr><th>Шаг</th><th>Что делаем</th><th>Статус</th></tr></thead><tbody>' + srows + "</tbody></table>"; }
    if (t === "row") { var items2 = d.items || d.widgets || []; return '<div class="rowacts">' + items2.map(inner).join("") + "</div>"; }
    if (t === "list") { var cols = d.columns || []; var head = cols.map(function (c) { return "<th>" + esc(typeof c === "object" ? c.label : c) + "</th>"; }).join("") + (d.rowActions ? "<th></th>" : ""); var body = (d.rows || [{ record: {} }]).map(function (r) { var cells = cols.map(function (c, i5) { var k = (typeof c === "object" && c.key) ? c.key : ("c" + i5); return "<td>" + esc((r.record && r.record[k] != null) ? r.record[k] : "") + "</td>"; }).join(""); var ra = (d.rowActions || []).map(function (a) { return '<button class="mini">' + esc(String(a.label || "").replace(/➕/g, "+")) + "</button>"; }).join(" "); return "<tr>" + cells + (d.rowActions ? '<td class="rowact">' + ra + "</td>" : "") + "</tr>"; }).join(""); var acts2 = (d.actions || []).map(function (a) { return '<button class="opbtn">' + esc(String(a.label || "").replace(/➕/g, "+")) + "</button>"; }).join(" "); return (acts2 ? '<div class="listacts">' + acts2 + "</div>" : "") + '<table class="st list"><thead><tr>' + head + "</tr></thead><tbody>" + body + "</tbody></table>"; }
    return '<div class="val">' + esc(numFor(d)) + (d.unit ? (" " + esc(d.unit)) : "") + "</div>";
  }

  function widget(d) {
    if ((d.type || "") === "divider") return '<div class="div"></div>';
    var cap = (((d.type || "") === "button") || ((d.type || "") === "estop")) ? "" : ('<div class="cap">' + esc(d.title || d.uid || "") + "</div>");
    var wide = (d.wide === true) || (d.type === "list") || (d.type === "steps") || (d.type === "estop");
    return '<div class="w' + (wide ? " wide" : "") + '">' + cap + inner(d) + "</div>";
  }
  function page(d) {
    return '<div class="preview" style="padding:14px;background:transparent;overflow:visible"><div class="op" style="min-height:0"><div class="wgrid">' + widget(d) + "</div></div></div>";
  }
  function wrap(d) {
    return '<!doctype html><meta charset=utf-8><link rel="stylesheet" href="panel.css"><body style="margin:0;background:transparent">' + page(d) + "</body>";
  }
  window.WBox = { inner: inner, widget: widget, page: page, wrap: wrap };
})();
