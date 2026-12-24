/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
/* Два редактора одной вкладки: рецепты/группы/очередь и общие настройки проекта. */

(function () {
  var params = new URLSearchParams(location.search);
  var section = params.get("section") || "programs";
  var programs = params.get("programs") || "";
  var settings = params.get("settings") || "";
  var content = document.getElementById("content");

  if (!content || (!programs && !settings)) {
    return;
  }

  var items = [];
  if (programs) {
    items.push({ key: "programs", template: programs, title: "Рецепты и группы" });
  }
  if (settings) {
    items.push({ key: "settings", template: settings, title: "Общие настройки" });
  }
  if (items.length < 2) {
    return;
  }

  var nav = document.createElement("nav");
  nav.className = "editor-switch";
  nav.setAttribute("aria-label", "Разделы редактора");
  items.forEach(function (item) {
    var link = document.createElement("a");
    link.className = "editor-tab" + (item.key === section ? " active" : "");
    link.textContent = item.title;
    if (item.key === section) {
      link.setAttribute("aria-current", "page");
    }

    var next = new URLSearchParams();
    next.set("section", item.key);
    next.set("template", item.template);
    next.set("programs", programs);
    next.set("settings", settings);
    link.href = location.pathname + "?" + next.toString();
    nav.appendChild(link);
  });

  content.parentNode.insertBefore(nav, content);
})();
