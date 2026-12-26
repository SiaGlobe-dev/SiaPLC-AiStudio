/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SiaPLC.AiStudio.Controls;
using SiaPLC.AiStudio.Inspector;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Views;

/// <summary>
/// Аудит выбранной папки проекта прямо в главном окне: черновик ТЗ, вопросы,
/// требования, проект, проверка и состав файлов. Только чтение, без модальных окон.
/// </summary>
public sealed class AuditFolderView : UserControl
{
    private string _folder = string.Empty;
    private readonly List<AuditSection> _sections = new();
    private ContentControl? _sectionContent;
    private Grid? _editorHost;
    private WebView2Panel? _editorWeb;
    private string _selectedKey = string.Empty;

    /// <summary>Папка, открытая в Аудите; пустая, пока ничего не выбрано.</summary>
    public string CurrentFolder => _folder;
    public event Action<string>? FolderPicked;

    public AuditFolderView()
    {
        ShowEmpty();
    }

    public void Open(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        _folder = Path.GetFullPath(folder);
        App.EditorTemplates?.UseProjectFolder(_folder);
        Program.Log("JSON-редактор: активный проект " + Path.GetFileName(_folder.TrimEnd(Path.DirectorySeparatorChar)));
        Build();
    }

    private void ShowEmpty()
    {
        var open = new Button
        {
            Content = "Открыть папку проекта…",
            Padding = new Thickness(18, 9),
            HorizontalAlignment = HorizontalAlignment.Left,
            FontSize = 20,
            FontWeight = FontWeight.SemiBold
        };
        open.Classes.Add("primary");
        open.Click += async (_, _) =>
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null) return;
            var picked = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Папка проекта для Аудита",
                AllowMultiple = false
            });
            var path = picked.FirstOrDefault()?.Path.LocalPath;
            if (!string.IsNullOrWhiteSpace(path)) FolderPicked?.Invoke(path);
        };
        Content = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock
                {
                    Text = "Аудит проекта",
                    FontSize = 24,
                    FontWeight = FontWeight.Bold,
                    Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
                },
                new TextBlock
                {
                    Text = "Откройте папку готового проекта SiaPLC-FBD-Mini: здесь видны черновик ТЗ, вопросы и требования, рецепты, настройки, проверка и файлы.",
                    FontSize = 18,
                    Width = 760,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    TextWrapping = TextWrapping.Wrap
                },
                open
            }
        };
    }

    private void Build()
    {
        var meta = ReadJson("project.meta.json");
        var requirements = ReadJson("requirements.json");
        var answers = ReadAnswers();

        _sections.Clear();
        _sections.AddRange(BuildSections(requirements));
        _sectionContent = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        _editorHost = new Grid { IsVisible = false };
        _editorWeb = null;

        var workspace = new Grid();
        workspace.Children.Add(_sectionContent);
        workspace.Children.Add(_editorHost);

        var nav = new ListBox
        {
            ItemsSource = _sections.Select(item => item.Title).ToList(),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        nav.SelectionChanged += (_, _) =>
        {
            if (nav.SelectedIndex >= 0 && nav.SelectedIndex < _sections.Count)
            {
                ShowSection(_sections[nav.SelectedIndex]);
            }
        };
        var navStack = new StackPanel { Spacing = 8 };
        navStack.Children.Add(new TextBlock
        {
            Text = "РАЗДЕЛЫ ПРОЕКТА",
            Margin = new Thickness(10, 12, 10, 2),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiBrush.Res("TextSecondary", "#9FB3CE")
        });
        navStack.Children.Add(nav);
        var navScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = navStack
        };
        var navColumn = new Border
        {
            Background = UiBrush.Res("ChromeBackground", "#111827"),
            BorderBrush = UiBrush.Res("BorderBrushSoft", "#24344D"),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = navScroll
        };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*") };
        body.Children.Add(navColumn);
        Grid.SetColumn(workspace, 1);
        body.Children.Add(workspace);

        var header = new Border
        {
            Background = UiBrush.Res("ChromeBackground", "#111827"),
            BorderBrush = UiBrush.Res("BorderBrushSoft", "#24344D"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 14)
        };
        header.Child = BuildHeader(meta, requirements, answers);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        grid.Children.Add(header);
        Grid.SetRow(body, 1);
        grid.Children.Add(body);
        Content = grid;

        // Первым открывается первый доступный раздел; выбранный пользователем
        // раздел сохраняется при повторном чтении той же папки.
        var index = _sections.FindIndex(item => item.Key == _selectedKey);
        nav.SelectedIndex = index >= 0 ? index : 0;
    }

    private Control BuildHeader(JsonElement? meta, JsonElement? requirements, IReadOnlyDictionary<string, AnswerRow> answers)
    {
        var title = Path.GetFileName(_folder);
        var purpose = MetaString(meta, "purpose");
        var gate = MetaString(meta, "gate");
        var reqCount = ArrayLength(requirements, "requirements");
        var qCount = ArrayLength(requirements, "openQuestions");
        var blocking = 0;
        var approvedByGate = false;
        if (requirements is { } req && req.TryGetProperty("buildGate", out var bg))
        {
            if (bg.TryGetProperty("blockingQuestions", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            {
                blocking = blocks.GetArrayLength();
            }

            approvedByGate = bg.TryGetProperty("answersApproved", out var ok) && ok.ValueKind == JsonValueKind.True;
        }
        var answerTotal = answers.Count;
        var approvedCount = answers.Values.Count(answer =>
            answer.Status.Contains("approved", StringComparison.OrdinalIgnoreCase));
        var approved = approvedByGate && answerTotal > 0 && approvedCount == answerTotal;

        var stack = new StackPanel { Spacing = 6 };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        line.Children.Add(new TextBlock
        {
            Text = "АУДИТ · " + title,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
            VerticalAlignment = VerticalAlignment.Center
        });
        line.Children.Add(Badge(
            approved ? $"Утверждено · ответы {approvedCount}/{answerTotal}" : blocking > 0 ? $"Требует согласования · {blocking} блок." : "Черновик",
            approved ? "#15803D" : blocking > 0 ? "#F59E0B" : "#38BDF8"));
        line.Children.Add(Badge($"{reqCount} требований · {qCount} вопросов", "#334155"));
        stack.Children.Add(line);

        if (purpose.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = purpose,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
                MaxWidth = 920
            });
        }

        if (gate.Length > 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = gate,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
                FontWeight = FontWeight.SemiBold
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = _folder,
            FontFamily = new FontFamily("Consolas"),
            Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
            TextWrapping = TextWrapping.Wrap
        });
        return stack;
    }

    /// <summary>Состав разделов берётся из файлов и их JSON-контракта, а не из списка под Автоклав.</summary>
    private List<AuditSection> BuildSections(JsonElement? requirements)
    {
        var sections = new List<AuditSection>();
        if (ReadText(Path.Combine(_folder, "brief.md")).Trim().Length > 0)
        {
            sections.Add(new AuditSection("brief", "Черновик", "markdown", "brief.md"));
        }

        if (ArrayLength(requirements, "openQuestions") > 0)
        {
            sections.Add(new AuditSection("questions", "Вопросы", "questions"));
        }

        if (ArrayLength(requirements, "requirements") > 0)
        {
            sections.Add(new AuditSection("requirements", "Требования", "requirements"));
        }

        if (ReadJson("programs.json") is { } programs
            && HasArray(programs, "fields") && HasArray(programs, "programs"))
        {
            sections.Add(new AuditSection("programs", "Рецепты", "editor", "programs"));
        }

        if (ReadJson("device-settings.json") is { } settings && HasArray(settings, "settings"))
        {
            sections.Add(new AuditSection("settings", "Общие настройки", "editor", "settings"));
        }

        if (ReadText(Path.Combine(_folder, "design.md")).Trim().Length > 0)
        {
            sections.Add(new AuditSection("design", "Проект", "markdown", "design.md"));
        }

        if (ReadText(Path.Combine(_folder, "validation-report.md")).Trim().Length > 0
            || ReadText(Path.Combine(_folder, "acceptance.md")).Trim().Length > 0)
        {
            sections.Add(new AuditSection("check", "Проверка", "check"));
        }

        sections.Add(new AuditSection("files", "Файлы", "files"));
        return sections;
    }

    private void ShowSection(AuditSection section)
    {
        _selectedKey = section.Key;
        if (section.Kind == "editor")
        {
            ShowEditor(section);
            return;
        }

        _editorHost!.IsVisible = false;
        _sectionContent!.Content = section.Kind switch
        {
            "markdown" => MarkdownTab(section.Value),
            "questions" => QuestionsTab(ReadJson("requirements.json"), ReadAnswers()),
            "requirements" => RequirementsTab(ReadJson("requirements.json")),
            "check" => CheckTab(),
            "files" => FilesTab(),
            _ => Missing(section.Title)
        };
    }

    private Control MarkdownTab(string name)
    {
        var text = ReadText(Path.Combine(_folder, name));
        if (text.Length == 0)
        {
            return Missing(name);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(14),
            Content = new MarkdownView { Markdown = text }
        };
    }

    private Control QuestionsTab(JsonElement? requirements, IReadOnlyDictionary<string, AnswerRow> answers)
    {
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        if (requirements is not { } req || !req.TryGetProperty("openQuestions", out var questions)
            || questions.ValueKind != JsonValueKind.Array)
        {
            return Missing("requirements.json → openQuestions");
        }

        var index = 0;
        foreach (var q in questions.EnumerateArray())
        {
            index++;
            var id = Text(q, "id");
            var text = Text(q, "text");
            var blocking = Bool(q, "blocking");
            var safety = answers.TryGetValue(id, out var answer) && answer.SafetyCritical;
            var card = new Border
            {
                Background = UiBrush.Res("SurfaceBackground", "#111C2E"),
                BorderBrush = UiBrush.Res("BorderBrushSoft", "#24344D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14)
            };
            var stack = new StackPanel { Spacing = 7 };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            top.Children.Add(Badge(id, "#334155"));
            if (blocking)
            {
                top.Children.Add(Badge("блокирует", "#B91C1C"));
            }

            if (safety)
            {
                top.Children.Add(Badge("безопасность", "#B45309"));
            }

            if (answer is not null)
            {
                top.Children.Add(Badge(answer.Status, answer.Status.Contains("approved", StringComparison.OrdinalIgnoreCase)
                    ? "#15803D" : "#334155"));
            }

            stack.Children.Add(top);
            stack.Children.Add(new TextBlock
            {
                Text = $"{index}. {text}",
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
            });
            if (answer is not null)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "Предложенный ответ: " + answer.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
                });
            }

            card.Child = stack;
            panel.Children.Add(card);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = panel
        };
    }

    private Control RequirementsTab(JsonElement? requirements)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        if (requirements is not { } req || !req.TryGetProperty("requirements", out var list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return Missing("requirements.json → requirements");
        }

        foreach (var r in list.EnumerateArray())
        {
            var card = new Border
            {
                Background = UiBrush.Res("SurfaceBackground", "#111C2E"),
                BorderBrush = UiBrush.Res("BorderBrushSoft", "#24344D"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12)
            };
            var stack = new StackPanel { Spacing = 4 };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            top.Children.Add(new TextBlock
            {
                Text = Text(r, "id"),
                FontFamily = new FontFamily("Consolas"),
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
                FontWeight = FontWeight.SemiBold
            });
            top.Children.Add(Badge(Text(r, "status"), "#334155"));
            top.Children.Add(Badge(Text(r, "priority"), "#1E3A5F"));
            stack.Children.Add(top);
            stack.Children.Add(new TextBlock
            {
                Text = Text(r, "text"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
            });
            var acceptance = Text(r, "acceptance");
            if (acceptance.Length > 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "Приёмка: " + acceptance,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
                });
            }

            card.Child = stack;
            panel.Children.Add(card);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = panel
        };
    }

    private Control CheckTab()
    {
        var validation = ReadText(Path.Combine(_folder, "validation-report.md"));
        var acceptance = ReadText(Path.Combine(_folder, "acceptance.md"));
        if (validation.Length == 0 && acceptance.Length == 0)
        {
            return Missing("validation-report.md / acceptance.md");
        }

        var text = new StringBuilder();
        if (validation.Length > 0)
        {
            text.AppendLine(validation);
        }

        if (acceptance.Length > 0)
        {
            text.AppendLine();
            text.AppendLine("---");
            text.AppendLine();
            text.AppendLine(acceptance);
        }

        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(14),
            Content = new MarkdownView { Markdown = text.ToString() }
        };
    }

    private Control FilesTab()
    {
        var files = Directory.EnumerateFiles(_folder)
            .Select(path => new FileInfo(path))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = $"СОСТАВ ПАПКИ · {files.Count}",
            FontWeight = FontWeight.SemiBold,
            Foreground = UiBrush.Res("TextPrimary", "#E8F0FF"),
            Margin = new Thickness(0, 0, 0, 6)
        });
        foreach (var file in files)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var extension = Path.GetExtension(file.Name).TrimStart('.').ToUpperInvariant();
            row.Children.Add(Badge(extension.Length == 0 ? "ФАЙЛ" : extension, "#334155"));
            row.Children.Add(new TextBlock
            {
                Text = file.Name,
                FontFamily = new FontFamily("Consolas"),
                Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
            });
            row.Children.Add(new TextBlock
            {
                Text = "· " + FormatSize(file.Length),
                Foreground = UiBrush.Res("TextSecondary", "#9FB3CE")
            });
            panel.Children.Add(row);
        }

        if (files.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "В папке нет файлов.",
                Foreground = UiBrush.Res("TextSecondary", "#9FB3CE")
            });
        }

        return new ScrollViewer { Content = panel };
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " Б";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("0.0") + " КБ";
        }

        return (bytes / 1048576.0).ToString("0.0") + " МБ";
    }

    private Control Missing(string what) => new TextBlock
    {
        Text = "Нет файла: " + what,
        Margin = new Thickness(18),
        TextWrapping = TextWrapping.Wrap,
        Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
    };

    private static Border Badge(string text, string color)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse(color)),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(8, 2),
            Child = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White
            }
        };
    }

    private JsonElement? ReadJson(string name)
    {
        var path = Path.Combine(_folder, name);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Открыть редактор выбранного JSON-артефакта в единственном WebView2 Аудита.
    /// Страницы SandboxServer читают и сохраняют настоящие файлы открытой папки.
    /// </summary>
    private void ShowEditor(AuditSection section)
    {
        var server = App.EditorServer;
        var templates = App.EditorTemplates;
        if (server is null || templates is null)
        {
            ShowDocument(EditorMessage("Локальный редактор JSON не создан."));
            return;
        }

        if (!server.Started)
        {
            ShowDocument(EditorMessage("Локальный редактор JSON не запущен: " +
                                       (server.Error.Length == 0 ? "сервер не ответил" : server.Error)));
            return;
        }

        var project = templates.ActiveProject;
        if (project is null || (!project.HasPrograms && !project.HasSettings))
        {
            ShowDocument(EditorMessage("В папке активного проекта нет programs.json и device-settings.json."));
            return;
        }

        var programs = section.Value == "programs";
        if (programs && !project.HasPrograms)
        {
            ShowDocument(EditorMessage("В папке активного проекта нет programs.json."));
            return;
        }

        if (!programs && !project.HasSettings)
        {
            ShowDocument(EditorMessage("В папке активного проекта нет device-settings.json."));
            return;
        }

        var file = programs ? project.ProgramsFile : project.SettingsFile;
        var query = new StringBuilder();
        query.Append("section=").Append(section.Value);
        query.Append("&template=").Append(Uri.EscapeDataString(file));
        query.Append(programs ? "&programs=" : "&settings=").Append(Uri.EscapeDataString(file));
        query.Append("&project=").Append(Uri.EscapeDataString(project.Id));
        query.Append("&v=").Append(Uri.EscapeDataString(
            typeof(AuditFolderView).Assembly.GetName().Version?.ToString() ?? "0"));
        // Корень статики SandboxServer — web\json-editors; URL-префикс /web/ прежний,
        // чтобы относительные style.css и app.js из index.html разрешались тем же сервером.
        var url = server.BaseUrl + "/web/index.html?" + query;

        _sectionContent!.Content = null;
        _editorHost!.IsVisible = true;
        if (_editorWeb is null)
        {
            var host = _editorHost;
            var web = new WebView2Panel
            {
                UserDataName = "json-editors",
                BootstrapScript = JsErrorProbe.Script
            };
            web.Ready += (_, _) => Program.Log("JSON-редактор: WebView2 готов · " + url);
            web.Failed += (_, message) =>
            {
                Program.Log("JSON-редактор: сбой — " + message);
                host.Children.Add(EditorMessage("Редактор не открылся: " + message));
            };
            web.JsError += (_, message) => Program.Log("JSON-редактор JS: " + message);
            host.Children.Add(web);
            _editorWeb = web;
        }

        if (string.Equals(_editorWeb.Source, url, StringComparison.OrdinalIgnoreCase))
        {
            _editorWeb.Reload();
        }
        else
        {
            _editorWeb.Source = url;
        }

        Program.Log("JSON-редактор: раздел «" + section.Title + "» → " + url);
    }

    private void ShowDocument(Control content)
    {
        _editorHost!.IsVisible = false;
        _sectionContent!.Content = content;
    }

    private static Control EditorMessage(string text) => new TextBlock
    {
        Text = text,
        Margin = new Thickness(18),
        TextWrapping = TextWrapping.Wrap,
        Foreground = UiBrush.Res("TextPrimary", "#E8F0FF")
    };

    private IReadOnlyDictionary<string, AnswerRow> ReadAnswers()
    {
        var result = new Dictionary<string, AnswerRow>(StringComparer.OrdinalIgnoreCase);
        // Сначала утверждённые ответы, затем черновик только для незаполненных.
        foreach (var name in new[] { "answers.json", "answers.proposed.json" })
        {
            if (ReadJson(name) is not { } root || !root.TryGetProperty("answers", out var list)
                || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var a in list.EnumerateArray())
            {
                var id = Text(a, "questionId");
                if (id.Length == 0 || result.ContainsKey(id))
                {
                    continue;
                }

                result[id] = new AnswerRow(
                    Text(a, "answer"),
                    Text(a, "status"),
                    Bool(a, "safetyCritical"));
            }
        }

        return result;
    }

    private static string ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool HasArray(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array;

    private static int ArrayLength(JsonElement? element, string name) =>
        element is { } root && root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;

    private static string MetaString(JsonElement? meta, string name) =>
        meta is { } root ? Text(root, name) : string.Empty;

    private sealed record AnswerRow(string Text, string Status, bool SafetyCritical);

    private sealed record AuditSection(string Key, string Title, string Kind, string Value = "");
}
