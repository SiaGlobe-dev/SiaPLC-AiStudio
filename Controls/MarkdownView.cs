/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using SiaPLC.AiStudio.Rendering;

namespace SiaPLC.AiStudio.Controls;

/// <summary>
/// Лёгкий Markdown-просмотрщик для Avalonia: заголовки, списки, цитаты,
/// таблицы и блоки кода с простой подсветкой. Без внешних зависимостей.
/// </summary>
public sealed class MarkdownView : ContentControl
{
    public static readonly StyledProperty<string?> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownView, string?>(nameof(Markdown));

    public MarkdownView()
    {
        Content = new StackPanel();
    }

    /// <summary>Тема поменялась — перерисовываем: кисти берутся из палитры кита при сборке.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Application.Current is { } app)
        {
            app.ActualThemeVariantChanged += OnThemeVariantChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Application.Current is { } app)
        {
            app.ActualThemeVariantChanged -= OnThemeVariantChanged;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeVariantChanged(object? sender, EventArgs e) =>
        Content = MarkdownRenderer.Render(Markdown);

    public string? Markdown
    {
        get => GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == MarkdownProperty)
        {
            Content = MarkdownRenderer.Render(change.GetNewValue<string?>());
        }
    }
}

internal static class MarkdownRenderer
{
    private static readonly Regex NumberedList = new(@"^\s*\d+\.\s+", RegexOptions.Compiled);

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "using", "namespace", "class", "struct", "void", "bool", "int", "float", "double",
        "string", "char", "const", "static", "public", "private", "protected", "internal",
        "new", "return", "if", "else", "for", "while", "switch", "case", "break", "continue",
        "true", "false", "null", "void", "setup", "loop", "digitalWrite", "digitalRead",
        "analogRead", "pinMode", "delay", "millis", "HIGH", "LOW", "INPUT", "OUTPUT",
        "constexpr", "auto", "include", "define", "uint8_t", "uint32_t", "int32_t"
    };

    public static Control Render(string? markdown)
    {
        var root = new StackPanel { Spacing = 8 };
        if (string.IsNullOrWhiteSpace(markdown))
        {
            root.Children.Add(Paragraph("Пустой документ"));
            return root;
        }

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var paragraph = new List<string>();

        void Flush()
        {
            if (paragraph.Count == 0)
            {
                return;
            }

            root.Children.Add(Paragraph(string.Join(" ", paragraph)));
            paragraph.Clear();
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                var language = trimmed[3..].Trim();
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Add(lines[i]);
                    i++;
                }

                root.Children.Add(CodeBlock(string.Join("\n", code), language));
                continue;
            }

            if (trimmed.StartsWith("|", StringComparison.Ordinal) && i + 1 < lines.Length
                && lines[i + 1].Contains("---", StringComparison.Ordinal))
            {
                Flush();
                var rows = new List<string> { line };
                i += 2;
                while (i < lines.Length && lines[i].TrimStart().StartsWith("|", StringComparison.Ordinal))
                {
                    rows.Add(lines[i]);
                    i++;
                }

                i--;
                root.Children.Add(Table(rows));
                continue;
            }

            if (trimmed.Length == 0)
            {
                Flush();
                continue;
            }

            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                Flush();
                var level = trimmed.TakeWhile(ch => ch == '#').Count();
                var text = trimmed[level..].Trim();
                root.Children.Add(Heading(text, level));
                continue;
            }

            if (trimmed.StartsWith(">", StringComparison.Ordinal))
            {
                Flush();
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith(">", StringComparison.Ordinal))
                {
                    quoteLines.Add(lines[i].TrimStart()[1..].Trim());
                    i++;
                }

                i--;
                root.Children.Add(Blockquote(string.Join(" ", quoteLines)));
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                Flush();
                var text = trimmed[2..];
                root.Children.Add(ListItem("•", text));
                continue;
            }

            if (NumberedList.IsMatch(trimmed))
            {
                Flush();
                var match = NumberedList.Match(trimmed);
                root.Children.Add(ListItem(match.Value.Trim(), trimmed[match.Length..]));
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                Flush();
                root.Children.Add(new Border
                {
                    Height = 1,
                    Background = UiBrush.Res("BorderBrushSoft"),
                    Margin = new Thickness(0, 6)
                });
                continue;
            }

            paragraph.Add(trimmed);
        }

        Flush();
        return root;
    }

    private static TextBlock Heading(string text, int level) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        Foreground = UiBrush.Res("TextPrimary"),
        Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, 2),
        TextWrapping = TextWrapping.Wrap
    };

    private static TextBlock Paragraph(string text)
    {
        var block = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 27,
            Foreground = UiBrush.Res("TextPrimary")
        };

        AddInline(block, text);
        return block;
    }

    private static Control ListItem(string marker, string text)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*") };
        grid.Children.Add(new TextBlock
        {
            Text = marker,
            LineHeight = 27,
            Foreground = UiBrush.Res("AccentBrush")
        });

        var content = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 27,
            Foreground = UiBrush.Res("TextPrimary")
        };
        AddInline(content, text);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }

    private static Control Blockquote(string text)
    {
        var block = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 27,
            Foreground = UiBrush.Res("TextPrimary")
        };
        AddInline(block, text);

        return new Border
        {
            Background = UiBrush.Res("SecondaryBackground"),
            BorderBrush = UiBrush.Res("BorderBrushSoft"),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 9),
            Child = block
        };
    }

    private static Control Table(IReadOnlyList<string> rows)
    {
        var parsed = rows
            .Select(row => row.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray())
            .ToList();

        var columns = parsed.Max(row => row.Length);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", columns))),
            RowDefinitions = new RowDefinitions(string.Join(",", Enumerable.Repeat("Auto", parsed.Count)))
        };

        for (var r = 0; r < parsed.Count; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var text = c < parsed[r].Length ? parsed[r][c] : string.Empty;
                var cell = new Border
                {
                    BorderBrush = UiBrush.Res("BorderBrushSoft"),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 5),
                    Background = r == 0 ? UiBrush.Res("SecondaryBackground") : Brushes.Transparent,
                    Child = new TextBlock
                    {
                        Text = text,
                        FontWeight = r == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = UiBrush.Res("TextPrimary"),
                        TextWrapping = TextWrapping.Wrap
                    }
                };

                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return new Border
        {
            BorderBrush = UiBrush.Res("BorderBrushSoft"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Child = grid
        };
    }

    private static Control CodeBlock(string code, string language)
    {
        var codeBlock = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            LineHeight = 17,
            Foreground = new SolidColorBrush(Color.Parse("#DCE5F2")),
            TextWrapping = TextWrapping.NoWrap
        };

        AddHighlightedCode(codeBlock, code, language);

        var panel = new StackPanel { Spacing = 4 };
        if (!string.IsNullOrWhiteSpace(language))
        {
            panel.Children.Add(new TextBlock
            {
                Text = language.ToUpperInvariant(),
                FontWeight = FontWeight.SemiBold,
                Foreground = UiBrush.Res("TextMuted")
            });
        }

        panel.Children.Add(new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = codeBlock
        });

        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#171C26")),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8),
            Child = panel
        };
    }

    private static void AddHighlightedCode(TextBlock block, string code, string language)
    {
        var keywords = language is "csharp" or "cs" or "cpp" or "c" or "arduino";
        var json = language is "json" or "jsonc";
        var index = 0;

        while (index < code.Length)
        {
            var ch = code[index];

            if (ch == '/' && index + 1 < code.Length && code[index + 1] == '/')
            {
                var end = code.IndexOf('\n', index);
                end = end < 0 ? code.Length : end;
                Add(block, code[index..end], "#6A9955");
                index = end;
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                var quote = ch;
                var end = index + 1;
                while (end < code.Length)
                {
                    if (code[end] == '\\')
                    {
                        end += 2;
                        continue;
                    }

                    if (code[end] == quote)
                    {
                        end++;
                        break;
                    }

                    end++;
                }

                Add(block, code[index..Math.Min(end, code.Length)], "#C3E88D");
                index = Math.Min(end, code.Length);
                continue;
            }

            if (char.IsDigit(ch) && (index == 0 || !char.IsLetterOrDigit(code[index - 1])))
            {
                var end = index + 1;
                while (end < code.Length && (char.IsDigit(code[end]) || code[end] is '.' or 'x' or 'X' or 'a' or 'b' or 'c' or 'd' or 'e' or 'f' or 'A' or 'B' or 'C' or 'D' or 'E' or 'F'))
                {
                    end++;
                }

                Add(block, code[index..end], "#F78C6C");
                index = end;
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                var end = index + 1;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_'))
                {
                    end++;
                }

                var word = code[index..end];
                var color = json
                    ? word is "true" or "false" or "null" ? "#C792EA" : "#DCE5F2"
                    : keywords && Keywords.Contains(word) ? "#82AAFF" : "#DCE5F2";
                Add(block, word, color);
                index = end;
                continue;
            }

            if (json && (ch is '{' or '}' or '[' or ']' or ':' or ','))
            {
                Add(block, ch.ToString(), "#89DDFF");
                index++;
                continue;
            }

            Add(block, ch.ToString(), "#DCE5F2");
            index++;
        }
    }

    private static void Add(TextBlock block, string text, string color) =>
        block.Inlines?.Add(new Run(text) { Foreground = new SolidColorBrush(Color.Parse(color)) });

    private static void AddInline(TextBlock block, string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            var bold = text.IndexOf("**", index, StringComparison.Ordinal);
            var code = text.IndexOf('`', index);
            var next = MinPositive(bold, code);
            if (next < 0)
            {
                block.Inlines?.Add(new Run(text[index..]));
                break;
            }

            if (next > index)
            {
                block.Inlines?.Add(new Run(text[index..next]));
            }

            if (next == bold)
            {
                var end = text.IndexOf("**", bold + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    block.Inlines?.Add(new Run(text[bold..]));
                    break;
                }

                block.Inlines?.Add(new Run(text[(bold + 2)..end]) { FontWeight = FontWeight.SemiBold });
                index = end + 2;
            }
            else
            {
                var end = text.IndexOf('`', code + 1);
                if (end < 0)
                {
                    block.Inlines?.Add(new Run(text[code..]));
                    break;
                }

                block.Inlines?.Add(new Run(text[(code + 1)..end])
                {
                    FontFamily = new FontFamily("Consolas"),
                    Foreground = UiBrush.Res("AccentBrush")
                });
                index = end + 1;
            }
        }
    }

    private static int MinPositive(int a, int b)
    {
        if (a < 0)
        {
            return b;
        }

        if (b < 0)
        {
            return a;
        }

        return Math.Min(a, b);
    }
}
