/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio-TemplateBuilder (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
/* Страница раздела: читает /api/state и рисует данные. Путь, «Обновить» и «JSON» — в окне над страницей. */

(function () {
  var params = new URLSearchParams(location.search);
  var section = params.get("section") || "common";
  var file = params.get("template") || "";
  var state = null;
  var deviceKind = "tablet";
  var stageObserver = null;

  var content = document.getElementById("content");

  function esc(value) {
    return String(value == null ? "" : value)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function card(title, inner, hint) {
    return '<section class="card"><h2>' + esc(title) + "</h2>" +
      (hint ? '<div class="hint">' + esc(hint) + "</div>" : "") + inner + "</section>";
  }

  function table(headers, rows) {
    if (!rows || !rows.length) {
      return '<div class="empty">Пусто</div>';
    }
    var head = headers.map(function (x) { return "<th>" + esc(x) + "</th>"; }).join("");
    var body = rows.map(function (cells) {
      return "<tr>" + cells.map(function (c) { return "<td>" + esc(c) + "</td>"; }).join("") + "</tr>";
    }).join("");
    return '<table class="t"><thead><tr>' + head + "</tr></thead><tbody>" + body + "</tbody></table>";
  }

  function programById(id) {
    var list = (state && state.programs) || [];
    for (var i = 0; i < list.length; i++) {
      if (list[i].id === id) { return list[i]; }
    }
    return null;
  }

  function profileById(id) {
    var list = (state && state.purgeProfiles) || [];
    for (var i = 0; i < list.length; i++) {
      if (list[i].id === id) { return list[i]; }
    }
    return null;
  }

  function profileOptions(selected) {
    return ((state && state.purgeProfiles) || []).map(function (p) {
      var value = String(p.id);
      return '<option value="' + esc(value) + '"' + (String(selected) === value ? " selected" : "") + ">" +
        esc(p.name || value) + "</option>";
    }).join("");
  }

  /* Поле по схеме: type=select — список, type=number — число со стрелками; без type — по options. */
  function controlHtml(s) {
    var tag = esc(s.tag);
    var type = s.type || (Array.isArray(s.options) && s.options.length
      ? "select"
      : (typeof s.value === "number" ? "number" : "text"));

    if (type === "select" && Array.isArray(s.options)) {
      return '<select class="inp" data-tag="' + tag + '" data-type="select">' +
        s.options.map(function (o) {
          var value = String(o);
          var selected = String(s.value) === value ? " selected" : "";
          return '<option value="' + esc(value) + '"' + selected + ">" + esc(value) + "</option>";
        }).join("") + "</select>";
    }

    if (type === "number") {
      return '<input class="inp" type="number" data-tag="' + tag + '" data-type="number" value="' + esc(s.value) + '"' +
        (s.min != null ? ' min="' + esc(s.min) + '"' : "") +
        (s.max != null ? ' max="' + esc(s.max) + '"' : "") +
        (s.step != null ? ' step="' + esc(s.step) + '"' : "") + ">";
    }

    return '<input class="inp" data-tag="' + tag + '" data-type="text" value="' + esc(s.value) + '">';
  }

  /* ---------- «Общие»: о песочнице и где лежат шаблоны ---------- */

  function renderCommon(dir, templates, projects) {
    content.classList.remove("viewer-mode");
    var rows = (templates || []).map(function (t) {
      return [t.name || t.file, "v" + t.version, t.path || t.file];
    });

    var projectRows = (projects || []).map(function (p) {
      return [p.title || p.id, p.settingsPath || "—", p.programsPath || "—"];
    });

    content.innerHTML =
      '<section class="card">' +
        '<h2 class="intro-title">Песочница для разработки и отладки шаблонов программ</h2>' +
        '<div class="intro">Здесь отрабатывается структура JSON-шаблонов (Templates/*.json), ' +
          "по которым строятся списки программ и формы их редактирования в основном проекте.</div>" +
        '<div class="tasks-title">Основные задачи стенда:</div>' +
        '<ul class="tasks">' +
          "<li><b>Пресеты и настройки:</b> проверка отображения списков, параметров (температура, время, " +
            "продувка) и общих настроек устройства.</li>" +
          "<li><b>Группы и очереди:</b> отладка логики объединения пресетов в группы и формирования очереди запуска.</li>" +
          "<li><b>Визуализация и формы:</b> тестирование генерации таблиц и карточек редактирования " +
            "на основе выбранного шаблона.</li>" +
        "</ul>" +
      "</section>" +
      '<section class="card">' +
        "<h2>JSON-шаблоны</h2>" +
        '<div class="hint">Папка: ' + esc(dir || "—") + "</div>" +
        table(["Шаблон", "Версия", "Полный путь"], rows) +
      "</section>" +
      '<section class="card">' +
        "<h2>Проекты</h2>" +
        '<div class="hint">Проект — папка Templates\\projects\\&lt;id&gt;: настройки устройства и программы</div>' +
        table(["Проект", "Общие настройки", "Программы"], projectRows) +
      "</section>";
  }

  function loadCommon() {
    content.innerHTML = '<div class="empty">Загрузка…</div>';
    Promise.all([
      fetch("/api/templates").then(function (r) { return r.json(); }),
      fetch("/api/projects").then(function (r) { return r.json(); })
    ]).then(function (data) {
      renderCommon(data[0].dir || "", data[0].templates || [], data[1].projects || []);
    }).catch(function (e) {
      content.innerHTML = '<div class="err">API не отвечает: ' + esc(e.message) + "</div>";
    });
  }

  /* ---------- «Сценарий на пальцах»: гид для человека и контракт для ИИ ---------- */

  function code(text) {
    return '<pre class="code">' + esc(text) + "</pre>";
  }

  function renderScenario() {
    content.classList.remove("viewer-mode");

    var layers = [
      {
        title: "Общие настройки устройства",
        file: "device-settings.json",
        text: "Всё, что про «железо» и настраивается один раз: фильтр датчика, калибровка температуры, " +
          "импульс нагрева, продувка по умолчанию. На главном экране оператора этого нет."
      },
      {
        title: "Пресеты и профили",
        file: "programs.json → programs, purgeProfiles",
        text: "Готовые рецепты («Тушёнка 120 °C / 40 мин», «Рыба 115 °C / 30 мин», «Каша 112 °C / 25 мин») " +
          "и справочник продувок («Мясо», «Молоко», «Овощи»)."
      },
      {
        title: "Группы и очередь",
        file: "programs.json → groups, queue",
        text: "Программы объединяются в понятные папки («Мясо», «Рыба», «Овощи»), а запуск строится очередью. " +
          "Одна программа — частный случай очереди из одного элемента."
      }
    ].map(function (layer) {
      return '<div class="layer"><div class="layer-title">' + esc(layer.title) + "</div>" +
        '<div class="layer-file">' + esc(layer.file) + "</div>" +
        '<div class="layer-text">' + esc(layer.text) + "</div></div>";
    }).join("");

    var types = [
      ["number", "Числовое поле со стрелками вверх/вниз (input type=\"number\") и цифровой клавиатурой",
        "Плавные уставки: температура, время, калибровка, задержки, проценты", "value, min, max, step, unit"],
      ["select (строки)", "Выпадающий список текстовых вариантов",
        "Выбор режима, профиля, типа продукта, поведения при старте", "value, options (массив строк)"],
      ["select (числа)", "Выпадающий список фиксированных чисел",
        "Когда допустимы только конкретные значения: адреса, скорости, фиксированные тайминги", "value, options (массив чисел)"]
    ];

    var typeRows = types.map(function (row) {
      return [row[0], row[1], row[2], row[3]];
    });

    var filterSample = [
      "{",
      '  "tag": "filter",',
      '  "type": "number",',
      '  "label": "Фильтр α",',
      '  "unit": "",',
      '  "value": 0.25,',
      '  "min": 0.01,',
      '  "max": 1.0,',
      '  "step": 0.01',
      "}"
    ].join("\n");

    var selectSample = [
      "{",
      '  "tag": "purge",',
      '  "type": "select",',
      '  "label": "Продувка по умолчанию",',
      '  "unit": "",',
      '  "value": "meat",',
      '  "options": ["meat", "milk", "veg", "water"]',
      "}"
    ].join("\n");

    var numberSelectSample = [
      "{",
      '  "tag": "autoOffMin",',
      '  "type": "select",',
      '  "label": "Таймер автоотключения",',
      '  "unit": "мин",',
      '  "value": 60,',
      '  "options": [15, 30, 60, 120, 240]',
      "}"
    ].join("\n");

    var skeleton = [
      "{",
      '  "format": "siaplc/programs/2",',
      '  "schemaVersion": 2,',
      '  "id": "autoclave",',
      '  "name": "Автоклав",',
      '  "devices": ["autoclave"],',
      '  "queueEnabled": true,',
      '  "purgeProfiles": [',
      '    { "id": "meat", "name": "Пар: мясо / рыба", "cutoff": 99, "holdMin": 5, "valve": true }',
      "  ],",
      '  "programs": [',
      '    { "id": "p1", "no": 1, "name": "Инструменты 121°C / 20", "temp": 121, "holdMin": 20, "purge": "meat" }',
      "  ],",
      '  "groups": [',
      '    { "id": "g1", "name": "Хирургия", "programIds": ["p1"] }',
      "  ],",
      '  "queue": [',
      '    { "kind": "program", "programId": "p1" }',
      "  ]",
      "}"
    ].join("\n");

    content.innerHTML =
      '<section class="card">' +
        '<div class="intro">От слов заказчика до готовых экранов и JSON. Когда открывается новый чистый проект, ' +
          "пустые таблицы ничего не объясняют — эта страница показывает логику студии: заказчику не нужно " +
          "разбираться в программировании, таблицах и JSON, он описывает задачу бытовыми словами, " +
          "а система превращает их в понятный пульт в телефоне.</div>" +
        '<div class="callout">Автоклав здесь — эталонный пример. По такой же схеме разбирается любое устройство: ' +
          "теплица, коптильня, инкубатор, насосная станция, гирлянда.</div>" +
      "</section>" +

      '<section class="card">' +
        "<h2>Шаг 1. Сырое ТЗ «на пальцах»</h2>" +
        '<div class="hint">Слова заказчика — без терминов «очередь», «ПИД-регулятор», «профиль продувки»</div>' +
        '<blockquote class="quote">«У меня домашний автоклав. Варю тушёнку из мяса, рыбу и кашу. Хочу утром ' +
          "поставить партию мяса, а следом сразу партию каши — чтобы котёл сам всё сварил по очереди и остыл. " +
          "Ещё хочу с телефона подкрутить время варки, если банки поменьше, а в настройки ТЭНа и датчиков " +
          "вообще не лезть без нужды».</blockquote>" +
      "</section>" +

      '<section class="card">' +
        "<h2>Шаг 2. Разбор на три слоя</h2>" +
        '<div class="hint">ИИ задаёт 3–4 бытовых уточняющих вопроса (температуры, время, нужна ли продувка) ' +
          "и раскладывает задачу на независимые слои данных</div>" +
        '<div class="layers">' + layers + "</div>" +
      "</section>" +

      '<section class="card">' +
        "<h2>Шаг 3. Что получает оператор</h2>" +
        '<ol class="steps">' +
          "<li>Нажимает кнопку «Тушёнка» — она встаёт в очередь первой.</li>" +
          "<li>Нажимает «+ Добавить в очередь» на «Каше» — та встаёт второй.</li>" +
          "<li>Нажимает «ПУСК» — устройство само отрабатывает всю цепочку.</li>" +
        "</ol>" +
        '<div class="hint">Инженерные таблицы и JSON фермер не видит: только пульт и очередь.</div>' +
      "</section>" +

      '<section class="card">' +
        "<h2>Памятка для ИИ: как проектировать поля</h2>" +

        '<div class="rule-title">Правило 1. Тип элемента управления</div>' +
        table(["type в JSON", "Как рисуется", "Когда применять", "Обязательные поля"], typeRows) +

        '<div class="rule-title">Правило 2. Числовая сетка min / max / step</div>' +
        '<div class="hint">Для type = number значение и верхняя граница обязаны лежать на сетке шага: ' +
          "(value − min) / step и (max − min) / step — целые числа. Иначе браузер помечает поле недопустимым, " +
          "а стрелки уводят от нужного значения.</div>" +
        code(filterSample) +
        '<div class="hint">Проверка: (0.25 − 0.01) / 0.01 = 24; (1.0 − 0.01) / 0.01 = 99 — ровно на сетке.</div>' +
        code(selectSample) +
        code(numberSelectSample) +

        '<div class="rule-title">Правило 3. Подписи, единицы и метаданные</div>' +
        '<ul class="rules">' +
          "<li>Не дублировать единицы: при unit = «с» подпись «Автовыключение», иначе интерфейс склеит «Автовыключение, с с».</li>" +
          "<li>Ни одно поле не живёт в двух местах: параметр из device-settings.json запрещено дублировать " +
            "в programs.json или на главном экране пульта.</li>" +
          "<li>Заголовок и описание карточки устройства берутся из name и description текущего JSON, " +
            "а не зашиваются текстом в HTML.</li>" +
        "</ul>" +

        '<div class="rule-title">Правило 4. Группы, профили и очередь</div>' +
        '<ul class="rules">' +
          "<li>Вложенные профили (продувка, преднагрев) задаются внутри программы полем purge и отдельным шагом " +
            "в очередь не добавляются.</li>" +
          "<li>Группа разворачивается в программы: при добавлении группы в очередь в массив queue по порядку " +
            'пишутся её программы — {"kind": "program", "programId": "p2"}. Оператор видит полную цепочку и может ' +
            "убрать лишний шаг.</li>" +
          "<li>Каждый шаблон содержит devices с тем же deviceKind, что и в project.ir.json.</li>" +
        "</ul>" +

        '<div class="rule-title">Эталонный каркас programs.json</div>' +
        code(skeleton) +
      "</section>";
  }

  /* ---------- «Программы и профили»: таблица рецептов ---------- */

  /* Колонки формы программ берутся из programs.json → fields проекта:
     у автоклава это температура/выдержка/продувка, у ёлки — эффект/яркость/скорость. */
  function programFields() {
    return ((state && state.fields) || []).filter(function (f) { return f && f.id; });
  }

  function fieldInput(field, program, index) {
    var value = program[field.id] == null ? "" : program[field.id];
    var attrs = 'data-pi="' + index + '" data-field="' + esc(field.id) + '"';
    var type = String(field.type || "string").toLowerCase();

    if (type === "select") {
      var options = (field.options || []).map(function (opt, idx) {
        var label = optionLabel(opt, idx);
        var val = optionValue(opt, idx);
        var selected = String(val) === String(value) ? " selected" : "";
        return '<option value="' + esc(val) + '"' + selected + ">" + esc(label) + "</option>";
      }).join("");
      return '<select class="tinp" ' + attrs + ">" + options + "</select>";
    }

    // Поле-ссылка на профиль: список профилей шаблона, а не свободный текст.
    if (type === "profile") {
      var current = value == null ? "" : String(value);
      var profiles = (state && state.purgeProfiles) || [];
      var options = profiles.map(function (pr) {
        var selected = String(pr.id) === current ? " selected" : "";
        return '<option value="' + esc(pr.id) + '"' + selected + ">" + esc(pr.name || pr.id) + "</option>";
      }).join("");
      var known = profiles.some(function (pr) { return String(pr.id) === current; });
      if (current && !known) {
        options = '<option value="' + esc(current) + '" selected>' + esc(current) + "</option>" + options;
      }
      return '<select class="tinp" ' + attrs + ">" + options + "</select>";
    }

    if (isNumericType(type)) {
      var step = field.step == null ? 1 : field.step;
      return '<input class="tinp" type="number" step="' + esc(step) + '" ' + attrs +
        ' value="' + esc(value) + '">';
    }

    return '<input class="tinp" ' + attrs + ' value="' + esc(value) + '">';
  }

  /* Типы полей, которые в JSON — числа. Список типов, а не имена колонок:
     у автоклава temp/holdMin, у ёлки brightness/speed — новые шаблоны не ломаются. */
  function isNumericType(type) {
    return type === "number" || type === "temperature" || type === "duration";
  }

  function optionLabel(opt, idx) {
    return typeof opt === "string" ? opt : ((opt && opt.label) || String(idx));
  }

  function optionValue(opt, idx) {
    return typeof opt === "string" ? idx : (opt && opt.value != null ? opt.value : idx);
  }

  /* Значение поля для таблицы «Программы»: подпись варианта и единица измерения,
     всё — из схемы fields, без знания о конкретной технике. */
  function formatFieldValue(field, program) {
    var value = program[field.id];
    if (value == null || value === "") {
      return "";
    }

    var type = String(field.type || "string").toLowerCase();
    if (type === "select") {
      var list = field.options || [];
      for (var i = 0; i < list.length; i++) {
        if (String(optionValue(list[i], i)) === String(value)) {
          return optionLabel(list[i], i);
        }
      }
      return String(value);
    }

    // Поле-ссылка на профиль: показываем название профиля, а не его id.
    if (type === "profile") {
      var profiles = (state && state.purgeProfiles) || [];
      for (var j = 0; j < profiles.length; j++) {
        if (String(profiles[j].id) === String(value)) {
          return profiles[j].name || profiles[j].id;
        }
      }
      return String(value);
    }

    var text = String(value);
    if (field.unit) {
      text += " " + field.unit;
    }
    return text;
  }

  /* Значения новой строки — из полей fields: первый вариант выбора,
     минимальное число или пустая строка. Никаких «temp: 121» для всех. */
  function newProgramDefaults() {
    var row = { id: nextProgramId(), no: ((state && state.programs) || []).length + 1 };
    programFields().forEach(function (field) {
      var type = String(field.type || "string").toLowerCase();
      if (field.value != null && field.value !== "") {
        row[field.id] = field.value;
      } else if (type === "select") {
        var first = (field.options || [])[0];
        row[field.id] = first === undefined ? "" : optionValue(first, 0);
      } else if (isNumericType(type)) {
        row[field.id] = field.min != null ? Number(field.min) : 0;
      } else if (type === "color") {
        row[field.id] = "";
      } else {
        row[field.id] = "";
      }
    });
    return row;
  }

  /* Статус утверждения: «Требует проверки и утверждения» / «Утверждено» / «Не утверждено». */
  function approvalState() {
    var approval = (state && state.approval) || {};
    var status = String(approval.status || "");
    var actual = state && state.contentHash ? String(state.contentHash) : "";
    var stale = status === "approved" && approval.hash && actual && String(approval.hash) !== actual;

    if (stale) {
      return { ok: false, text: "Требует проверки и утверждения — программы изменены после утверждения" };
    }
    if (status === "approved") {
      return { ok: true, text: "Утверждено · " + (approval.by || "—") + " · " + (approval.at || "") };
    }
    if (status === "rejected") {
      return { ok: false, text: "Не утверждено · " + (approval.by || "—") + " · " + (approval.at || "") };
    }
    return { ok: false, text: "Требует проверки и утверждения" };
  }

  function programsEditor() {
    var fields = programFields();
    if (!fields.length) {
      return '<section class="card"><h2>Программы</h2><div class="empty">В programs.json нет блока fields — форма программ не описана.</div></section>';
    }

    var programs = (state && state.programs) || [];
    var head = "<th>№</th>" + fields.map(function (f) {
      return "<th>" + esc(f.label || f.id) + "</th>";
    }).join("") + "<th></th>";

    var rows = programs.map(function (p, i) {
      var cells = fields.map(function (f) { return "<td>" + fieldInput(f, p, i) + "</td>"; }).join("");
      return "<tr><td>" + (i + 1) + "</td>" + cells +
        '<td><button class="xbtn" data-action="del-program" data-pi="' + i + '" type="button">×</button></td></tr>';
    }).join("");

    var approval = approvalState();
    return '<section class="card"><h2>Программы</h2>' +
      '<div class="hint">Правь строки и сохрани: id программы остаётся, номера пересчитываются 1…N</div>' +
      '<table class="t"><thead><tr>' + head + "</tr></thead><tbody>" +
      (rows || '<tr><td colspan="' + (fields.length + 2) + '" class="muted">Программ нет</td></tr>') +
      "</tbody></table>" +
      '<div class="actions">' +
        '<button class="btn ghost" data-action="add-program" type="button">+ Программа</button>' +
        '<button class="btn" data-action="save-programs" type="button">Сохранить программы</button>' +
        '<span class="status" id="status"></span>' +
      "</div>" +
      '<div class="approval ' + (approval.ok ? "ok" : "wait") + '">' + esc(approval.text) + "</div>" +
      '<div class="actions">' +
        '<button class="btn primary" data-action="approve-programs" type="button">Утвердить</button>' +
        '<button class="btn ghost" data-action="reject-programs" type="button">Не утвердить</button>' +
        '<span class="status" id="status-approval"></span>' +
      "</div></section>";
  }

  function profilesCard() {
    return extrasCard("Профили", (state && state.purgeProfiles) || []);
  }

  function stepsCard() {
    return extrasCard("Этапы", (state && state.steps) || []);
  }

  /* ---------- «Группы и очередь» ---------- */

  function programsView() {
    var fields = programFields();
    if (!fields.length) {
      return '<section class="card"><h2>Программы</h2>' +
        '<div class="empty">В programs.json нет блока fields — колонки таблицы не описаны.</div></section>';
    }

    var head = ["№"].concat(fields.map(function (f) { return f.label || f.id; }));
    var rows = ((state && state.programs) || []).map(function (p) {
      return [p.no == null ? "" : p.no].concat(fields.map(function (f) {
        return formatFieldValue(f, p);
      }));
    });

    return card("Программы", table(head, rows),
      "Колонки и значения — из полей fields текущего шаблона");
  }

  /* Дополнительные блоки шаблона (профили, этапы) — без своих колонок:
     что бы ни лежало в JSON, показываем «Название» и значения как есть. */
  function itemSummary(item) {
    return Object.keys(item).filter(function (key) {
      return key !== "id" && key !== "name";
    }).map(function (key) {
      var value = item[key];
      if (value === true) { value = "да"; }
      if (value === false) { value = "нет"; }
      if (value == null) { value = ""; }
      return key + ": " + value;
    }).join(" · ");
  }

  function extrasCard(title, items) {
    var rows = (items || []).map(function (item) {
      return [item.name || item.id || "", itemSummary(item)];
    });
    return card(title, table(["Название", "Значения"], rows));
  }

  function groupsEditor() {
    var groups = (state && state.groups) || [];
    var programs = (state && state.programs) || [];

    var body = groups.map(function (g, gi) {
      var chips = (g.programIds || []).map(function (id) {
        var p = programById(id);
        return '<span class="chip">' + esc(p ? p.name : id) +
          ' <button class="xbtn" data-action="group-remove" data-gi="' + gi + '" data-pid="' + esc(id) + '" type="button">×</button></span>';
      }).join("");

      var options = '<option value="">добавить программу…</option>' +
        programs.map(function (p) { return '<option value="' + esc(p.id) + '">' + esc(p.name) + "</option>"; }).join("");

      return '<div class="grow">' +
        '<div class="ghead"><input class="tinp gname" data-gi="' + gi + '" data-field="name" value="' + esc(g.name) + '">' +
          '<button class="btn ghost sm" data-action="del-group" data-gi="' + gi + '" type="button">удалить</button></div>' +
        '<div class="chips">' + (chips || '<span class="muted">пусто</span>') + "</div>" +
        '<select class="tinp" data-add-to-group="' + gi + '">' + options + "</select>" +
      "</div>";
    }).join("");

    return '<section class="card"><h2>Группы</h2>' +
      '<div class="hint">Группа — набор программ подряд; оператор запускает группу целиком</div>' +
      (body || '<div class="empty">Групп нет</div>') +
      '<div class="actions">' +
        '<button class="btn ghost" data-action="add-group" type="button">+ Группа</button>' +
        '<button class="btn" data-action="save-groups" type="button">Сохранить группы</button>' +
        '<span class="status" id="status-groups"></span>' +
      "</div></section>";
  }

  function queueEditor() {
    var queue = (state && state.queue) || [];
    var programs = (state && state.programs) || [];
    var groups = (state && state.groups) || [];

    var rows = queue.map(function (step, qi) {
      var label;
      if (step.kind === "program") {
        var p = programById(step.programId);
        label = p ? p.name : step.programId;
      } else if (step.kind === "group") {
        var group = groups.filter(function (g) { return g.id === step.groupId; })[0];
        label = "Группа · " + (group ? group.name : step.groupId);
      } else {
        var legacy = profileById(step.profile);
        label = "Профиль · " + (legacy ? legacy.name : step.profile);
      }

      return "<tr><td>" + (qi + 1) + "</td><td>" + esc(label) + "</td>" +
        '<td class="qacts">' +
          '<button class="btn ghost sm" data-action="q-up" data-qi="' + qi + '" type="button">↑</button> ' +
          '<button class="btn ghost sm" data-action="q-down" data-qi="' + qi + '" type="button">↓</button> ' +
          '<button class="xbtn" data-action="q-del" data-qi="' + qi + '" type="button">×</button>' +
        "</td></tr>";
    }).join("");

    var programOptions = programs.map(function (p) {
      return '<option value="' + esc(p.id) + '">' + esc(p.name) + "</option>";
    }).join("");
    var groupOptions = groups.map(function (g) {
      return '<option value="' + esc(g.id) + '">' + esc(g.name) + "</option>";
    }).join("");

    // В селекте по умолчанию пустая заглушка: иначе первый пункт выглядит как уже добавленный шаг.
    var programSelect = '<select class="tinp" id="add-program-select">' +
      '<option value="">— Выберите программу —</option>' + programOptions + "</select>";
    var groupSelect = groups.length
      ? '<select class="tinp" id="add-group-select"><option value="">— Выберите группу —</option>' +
        groupOptions + "</select>"
      : '<select class="tinp" id="add-group-select" disabled><option value="">групп нет</option></select>';

    return '<section class="card"><h2>Очередь запуска</h2>' +
      '<div class="hint">Порядок задаёт оператор: очередь — это шаги, которые устройство выполняет подряд. ' +
        "Одна программа — частный случай очереди из одного шага; группа разворачивается в свои программы.</div>" +
      '<table class="t"><thead><tr><th>№</th><th>Шаг</th><th></th></tr></thead><tbody>' +
      (rows || '<tr><td colspan="3" class="muted">Очередь пуста</td></tr>') + "</tbody></table>" +
      '<div class="qadd-block">' +
        '<div class="qadd-title">Добавить шаг в очередь</div>' +
        '<div class="qadd">' +
          programSelect +
          '<button class="btn ghost sm" data-action="q-add-program" type="button" disabled>+ программу</button>' +
          groupSelect +
          '<button class="btn ghost sm" data-action="q-add-group" type="button" disabled>+ группу</button>' +
        "</div>" +
      "</div>" +
      '<div class="actions"><button class="btn" data-action="save-queue" type="button">Сохранить очередь</button>' +
      '<span class="status" id="status-queue"></span></div></section>';
  }

  /* Кнопки добавления включаются только после явного выбора: пустая заглушка — не выбор. */
  function bindQueueAdd() {
    var programSelect = document.getElementById("add-program-select");
    var groupSelect = document.getElementById("add-group-select");
    var programButton = content.querySelector('[data-action="q-add-program"]');
    var groupButton = content.querySelector('[data-action="q-add-group"]');

    function refresh() {
      if (programButton) {
        programButton.disabled = !(programSelect && programSelect.value);
      }
      if (groupButton) {
        groupButton.disabled = !(groupSelect && groupSelect.value);
      }
    }

    if (programSelect) {
      programSelect.value = "";
      programSelect.addEventListener("change", refresh);
    }
    if (groupSelect) {
      groupSelect.value = "";
      groupSelect.addEventListener("change", refresh);
    }

    refresh();
  }

  /* ---------- Просмотрщик настроек: экран планшета или телефона ---------- */

  function settingsViewer(state) {
    var settings = state.settings || [];
    var fields = settings.map(function (s) {
      var label = esc(s.label || s.tag) +
        (s.unit ? ' <span class="unit">' + esc(s.unit) + "</span>" : "");
      return '<div class="pfield"><span class="plabel">' + label + "</span>" + controlHtml(s) + "</div>";
    }).join("");

    return '<div class="viewer">' +
      '<div class="viewer-bar">' +
        '<span class="viewer-title">Так настройки увидят на устройстве</span>' +
        '<span class="devices">' +
          '<button class="devbtn' + (deviceKind === "tablet" ? " on" : "") + '" data-device="tablet" type="button">Планшет</button>' +
          '<button class="devbtn' + (deviceKind === "phone" ? " on" : "") + '" data-device="phone" type="button">Телефон</button>' +
        "</span>" +
      "</div>" +
      '<div class="stage" id="stage">' +
        '<div class="device ' + deviceKind + '" id="device">' +
          '<div class="screen">' +
            '<div class="statusbar"><span>08:45</span><span>Wi-Fi · 100%</span></div>' +
            '<div class="screen-head">' +
              '<div class="screen-title">Общие настройки</div>' +
              '<div class="screen-sub">' + esc(state.description || "") + "</div>" +
            "</div>" +
            '<div class="screen-body">' +
              '<div class="pgrid">' + (fields || '<div class="empty">В шаблоне нет блока settings</div>') + "</div>" +
              '<div class="pactions"><button class="btn" id="save" type="button">Сохранить</button>' +
              '<span class="status" id="status"></span></div>' +
            "</div>" +
          "</div>" +
        "</div>" +
      "</div>" +
    "</div>";
  }

  function fitDevice() {
    var stage = document.getElementById("stage");
    var device = document.getElementById("device");
    if (!stage || !device) {
      return;
    }

    device.style.transform = "none";
    var w = device.offsetWidth;
    var h = device.offsetHeight;
    if (!w || !h) {
      return;
    }

    var scale = Math.min(1.25, (stage.clientWidth - 16) / w, (stage.clientHeight - 16) / h);
    if (!(scale > 0)) {
      return;
    }

    device.style.transform = "scale(" + scale + ")";
    device.style.marginBottom = (-(h * (1 - scale))) + "px";
    device.style.marginLeft = (-(w * (1 - scale)) / 2) + "px";
    device.style.marginRight = (-(w * (1 - scale)) / 2) + "px";
  }

  function bindViewer() {
    content.querySelectorAll("[data-device]").forEach(function (button) {
      button.addEventListener("click", function () {
        deviceKind = button.dataset.device;
        render();
      });
    });

    fitDevice();
    setTimeout(fitDevice, 150);
    setTimeout(fitDevice, 500);

    if (window.ResizeObserver) {
      if (!stageObserver) {
        stageObserver = new ResizeObserver(function () { fitDevice(); });
      }
      stageObserver.disconnect();
      var stage = document.getElementById("stage");
      if (stage) {
        stageObserver.observe(stage);
      }
    }
  }

  /* ---------- Сохранение ---------- */

  function setStatus(id, text, ok) {
    var node = document.getElementById(id);
    if (!node) {
      return;
    }
    node.textContent = text;
    node.style.color = ok ? "var(--ok)" : "var(--danger)";
  }

  function postJson(url, payload, statusId, done) {
    fetch(url, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(payload)
    }).then(function (r) { return r.json(); }).then(function (data) {
      if (data.ok) {
        setStatus(statusId, "Сохранено", true);
        if (done) { done(); }
        loadState();
      } else {
        setStatus(statusId, data.error || "ошибка", false);
      }
    }).catch(function (e) {
      setStatus(statusId, "Ошибка: " + e.message, false);
    });
  }

  function saveSettings() {
    setStatus("status", "Сохраняю…", true);
    var values = {};
    content.querySelectorAll("[data-tag]").forEach(function (node) {
      var tag = node.dataset.tag;
      var type = node.dataset.type || "";
      var raw = node.value;
      if (type === "number") {
        var number = Number(raw);
        values[tag] = Number.isFinite(number) ? number : raw;
      } else {
        values[tag] = raw;
      }
    });
    postJson("/api/settings", { file: file, values: values }, "status", null);
  }

  function savePrograms() {
    setStatus("status", "Сохраняю…", true);
    var fields = programFields();
    var programs = (state.programs || []).map(function (p) {
      var row = { id: p.id };
      fields.forEach(function (f) {
        var value = p[f.id];
        var type = String(f.type || "string").toLowerCase();
        if (type === "number" || type === "temperature" || type === "duration") {
          var number = Number(value);
          row[f.id] = Number.isFinite(number) ? number : value;
        } else {
          row[f.id] = value;
        }
      });
      return row;
    });
    postJson("/api/programs/save", { file: file, programs: programs }, "status", null);
  }

  /* «Колхозник утвердил»: статус пишется в programs.json, студия читает его для гейта. */
  function approvePrograms(status) {
    setStatus("status-approval", status === "approved" ? "Утверждаю…" : "Отклоняю…", true);
    postJson("/api/programs/approval", { file: file, status: status, by: "Основатель" }, "status-approval", null);
  }


  function saveGroups() {
    setStatus("status-groups", "Сохраняю…", true);
    var groups = (state.groups || []).map(function (g) {
      return { id: g.id, name: g.name, programIds: g.programIds || [] };
    });
    postJson("/api/programs/save", { file: file, groups: groups }, "status-groups", null);
  }

  function saveQueue() {
    setStatus("status-queue", "Сохраняю…", true);
    postJson("/api/programs/save", { file: file, queue: state.queue || [] }, "status-queue", null);
  }

  /* ---------- События ---------- */

  function onInput(event) {
    var target = event.target;
    if (!target || !target.dataset) {
      return;
    }

    if (target.dataset.pi != null && target.dataset.field) {
      var program = state.programs[Number(target.dataset.pi)];
      if (!program) { return; }
      var fieldId = target.dataset.field;
      var schema = programFields().filter(function (f) { return f.id === fieldId; })[0];
      var fieldType = String(schema && schema.type || "string").toLowerCase();
      program[fieldId] = isNumericType(fieldType) ? Number(target.value) : target.value;
      return;
    }

    if (target.dataset.gi != null && target.dataset.field === "name") {
      var group = state.groups[Number(target.dataset.gi)];
      if (group) { group.name = target.value; }
    }
  }

  function onChange(event) {
    var target = event.target;
    if (!target || !target.dataset) {
      return;
    }

    if (target.dataset.addToGroup != null && target.value) {
      var group = state.groups[Number(target.dataset.addToGroup)];
      if (group) {
        group.programIds = group.programIds || [];
        if (group.programIds.indexOf(target.value) < 0) {
          group.programIds.push(target.value);
        }
        render();
      }
    }
  }

  function onClick(event) {
    var target = event.target.closest ? event.target.closest("[data-action]") : null;
    if (!target) { return; }

    var action = target.dataset.action;
    var pi = Number(target.dataset.pi);
    var gi = Number(target.dataset.gi);
    var qi = Number(target.dataset.qi);

    if (action === "save-programs") { savePrograms(); return; }
    if (action === "approve-programs") { approvePrograms("approved"); return; }
    if (action === "reject-programs") { approvePrograms("rejected"); return; }
    if (action === "save-groups") { saveGroups(); return; }
    if (action === "save-queue") { saveQueue(); return; }

    if (action === "add-program") {
      state.programs.push(newProgramDefaults());
      render();
      return;
    }

    if (action === "del-program") {
      var removed = state.programs[pi];
      if (!removed) { return; }
      state.programs.splice(pi, 1);
      state.groups = (state.groups || []).map(function (g) {
        g.programIds = (g.programIds || []).filter(function (id) { return id !== removed.id; });
        return g;
      });
      state.queue = (state.queue || []).filter(function (s) { return s.programId !== removed.id; });
      render();
      return;
    }

    if (action === "add-group") {
      state.groups.push({ id: nextGroupId(), name: "Новая группа", programIds: [] });
      render();
      return;
    }

    if (action === "del-group") {
      state.groups.splice(gi, 1);
      render();
      return;
    }

    if (action === "group-remove") {
      var g = state.groups[gi];
      if (g) {
        g.programIds = (g.programIds || []).filter(function (id) { return id !== target.dataset.pid; });
        render();
      }
      return;
    }

    if (action === "q-up" && qi > 0) {
      var up = state.queue.splice(qi, 1)[0];
      state.queue.splice(qi - 1, 0, up);
      render();
      return;
    }

    if (action === "q-down" && qi < state.queue.length - 1) {
      var down = state.queue.splice(qi, 1)[0];
      state.queue.splice(qi + 1, 0, down);
      render();
      return;
    }

    if (action === "q-del") {
      state.queue.splice(qi, 1);
      render();
      return;
    }

    if (action === "q-add-program") {
      var select = document.getElementById("add-program-select");
      if (select && select.value) {
        state.queue.push({ kind: "program", programId: select.value });
        render();
      }
      return;
    }

    if (action === "q-add-group") {
      var groupSelect = document.getElementById("add-group-select");
      var group = (state.groups || []).filter(function (g) { return g.id === (groupSelect ? groupSelect.value : ""); })[0];
      if (group) {
        (group.programIds || []).forEach(function (id) {
          state.queue.push({ kind: "program", programId: id });
        });
        render();
      }
    }
  }

  function firstProfileId() {
    var list = (state && state.purgeProfiles) || [];
    return list.length ? String(list[0].id) : "";
  }

  function nextProgramId() {
    var max = 0;
    (state.programs || []).forEach(function (p) {
      var match = /^p(\d+)$/.exec(String(p.id || ""));
      if (match) { max = Math.max(max, Number(match[1])); }
    });
    return "p" + (max + 1);
  }

  function nextGroupId() {
    var max = 0;
    (state.groups || []).forEach(function (g) {
      var match = /^g(\d+)$/.exec(String(g.id || ""));
      if (match) { max = Math.max(max, Number(match[1])); }
    });
    return "g" + (max + 1);
  }

  /* ---------- Рендер ---------- */

  function render() {
    if (section === "common") {
      loadCommon();
      return;
    }

    if (section === "scenario") {
      renderScenario();
      return;
    }

    if (!state) {
      content.innerHTML = '<div class="empty">Шаблон не выбран</div>';
      return;
    }

    content.classList.toggle("viewer-mode", section === "settings");

    if (section === "settings") {
      content.innerHTML = settingsViewer(state);
      bindViewer();
      var save = document.getElementById("save");
      if (save) {
        save.addEventListener("click", saveSettings);
      }
      return;
    }

    if (section === "programs") {
      var extras = "";
    if (((state && state.purgeProfiles) || []).length > 0 || ((state && state.steps) || []).length > 0) {
      extras = '<div class="grid2">' + profilesCard() + stepsCard() + "</div>";
    }
    content.innerHTML = programsEditor() + extras;
      return;
    }

    content.innerHTML = '<div class="grid2">' + programsView() + groupsEditor() + "</div>" + queueEditor();
    bindQueueAdd();
  }

  function loadState() {
    if (section === "common") {
      loadCommon();
      return;
    }

    if (section === "scenario") {
      renderScenario();
      return;
    }

    if (!file) {
      content.innerHTML = '<div class="empty">У выбранного проекта нет файла для этого раздела — ' +
        "выбери другой проект в шапке.</div>";
      return;
    }

    content.innerHTML = '<div class="empty">Загрузка…</div>';
    var url = "/api/state?section=" + encodeURIComponent(section) +
      (file ? "&file=" + encodeURIComponent(file) : "");
    fetch(url).then(function (r) { return r.json(); }).then(function (data) {
      if (data.ok === false) {
        content.innerHTML = '<div class="err">' + esc(data.error || "ошибка") + "</div>";
        return;
      }
      state = data;
      render();
    }).catch(function (e) {
      content.innerHTML = '<div class="err">API не отвечает: ' + esc(e.message) + "</div>";
    });
  }

  content.addEventListener("input", onInput);
  content.addEventListener("change", onChange);
  content.addEventListener("click", onClick);
  window.addEventListener("resize", fitDevice);

  if (section === "common") {
    loadCommon();
  } else {
    loadState();
  }
})();
