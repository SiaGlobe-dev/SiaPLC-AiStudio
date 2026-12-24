/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.ViewModels;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio.Views;

/// <summary>
/// Окно «Пути стандартов»: три карточки-секции (паспорта, виджеты, секреты),
/// у каждой статус-бейдж; в шапке — быстрый выбор папки Standards, в футере — действия.
/// Представление только рисует и биндится к ViewModel.
/// </summary>
public sealed class PathsWindow : Window
{
    // Цвета — из ресурсов темы: форма путей одинаково читаема в светлой и тёмной теме.
    private static IBrush TextBrush => UiBrush.Res("TextPrimary", "#1F2430");
    private static IBrush MutedBrush => UiBrush.Res("TextMuted", "#5B6472");
    private static IBrush CardBorder => UiBrush.Res("BorderBrushSoft", "#DCE3EE");
    private static IBrush CardBackground => UiBrush.Res("SurfaceBackground", "#FFFFFF");
    private static IBrush FooterBackground => UiBrush.Res("SecondaryBackground", "#F4F6FB");
    private static IBrush OkBrush => UiBrush.Res("SuccessForeground", "#15803D");
    private static IBrush EmptyBrush => UiBrush.Res("TextMuted", "#64748B");
    private static IBrush ErrorBrush => UiBrush.Res("DangerForeground", "#B91C1C");

    public PathsWindow(PathsViewModel viewModel)
    {
        Title = "Пути стандартов";
        Width = 920;
        Height = 700;
        MinWidth = 760;
        MinHeight = 520;
        CanResize = true;
        UiBrush.Apply(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiBrush.Res("SecondaryBackground", "#F4F6FB");
        DataContext = viewModel;

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto")
        };

        // ── шапка ──
        var headerLeft = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        headerLeft.Children.Add(new TextBlock
        {
            Text = "Пути стандартов",
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = TextBrush
        });
        headerLeft.Children.Add(new TextBlock
        {
            Text = "Откуда студия берёт паспорта и виджеты и где хранит секреты. Пустое поле — путь не выбран. Проекты создаёт SiaPLC-FBD-Mini.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = MutedBrush
        });

        var quick = new Button
        {
            Content = "Выбрать папку Standards…",
            Command = viewModel.SelectStandardsCommand,
            Padding = new Thickness(14, 7),
            VerticalAlignment = VerticalAlignment.Center
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(headerLeft);
        Grid.SetColumn(quick, 1);
        header.Children.Add(quick);

        var headerBorder = new Border
        {
            Background = UiBrush.Res("SurfaceBackground", "#FFFFFF"),
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 14),
            Child = header
        };
        Grid.SetRow(headerBorder, 0);
        root.Children.Add(headerBorder);

        // ── карточки путей ──
        var cards = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(20, 14, 20, 14)
        };
        foreach (var section in viewModel.Sections)
        {
            cards.Children.Add(BuildCard(section));
        }

        var scroll = new ScrollViewer
        {
            Content = cards,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        // ── строка статуса ──
        var status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 22,
            Margin = new Thickness(20, 0, 20, 6),
            Foreground = MutedBrush
        };
        status.Bind(TextBlock.TextProperty, new Binding(nameof(PathsViewModel.StatusText)) { Source = viewModel });
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PathsViewModel.StatusIsError))
            {
                status.Foreground = viewModel.StatusIsError ? ErrorBrush : MutedBrush;
            }
        };
        Grid.SetRow(status, 2);
        root.Children.Add(status);

        // ── футер ──
        var clear = new Button
        {
            Content = "Очистить всё",
            Command = viewModel.ResetCommand,
            Padding = new Thickness(16, 7)
        };

        var cancel = new Button { Content = "Отмена", Padding = new Thickness(16, 7) };
        cancel.Click += (_, _) => Close(false);

        var save = new Button
        {
            Content = "Сохранить",
            Command = viewModel.SaveCommand,
            Padding = new Thickness(18, 7),
            Background = Brushes.DodgerBlue,
            Foreground = UiBrush.Res("OnAccentBrush", "#FFFFFF")
        };

        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        right.Children.Add(cancel);
        right.Children.Add(save);

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(clear);
        Grid.SetColumn(right, 1);
        footerGrid.Children.Add(right);

        var footer = new Border
        {
            Background = FooterBackground,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12),
            Child = footerGrid
        };
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = root;
        UiLocalizer.Attach(this);
        viewModel.CloseRequested += saved => Close(saved);
    }

    public static Task<bool> ShowAsync(Window owner, PathsViewModel viewModel) =>
        new PathsWindow(viewModel).ShowDialog<bool>(owner);

    private static Control BuildCard(PathSectionViewModel section)
    {
        var title = new TextBlock
        {
            Text = section.Title,
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            Foreground = TextBrush,
            VerticalAlignment = VerticalAlignment.Center
        };

        var badge = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(title);
        Grid.SetColumn(badge, 1);
        head.Children.Add(badge);

        var hint = new TextBlock
        {
            Text = section.Hint,
            TextWrapping = TextWrapping.Wrap,
            Foreground = MutedBrush
        };

        var box = new TextBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 15
        };
        box.Bind(TextBox.TextProperty, new Binding(nameof(PathSectionViewModel.Path))
        {
            Source = section,
            Mode = BindingMode.TwoWay
        });

        var browse = new Button
        {
            Content = "Выбрать…",
            Command = section.BrowseCommand,
            Padding = new Thickness(12, 6),
            Margin = new Thickness(8, 0, 0, 0)
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        row.Children.Add(box);
        Grid.SetColumn(browse, 1);
        row.Children.Add(browse);

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(head);
        stack.Children.Add(hint);
        stack.Children.Add(row);

        void UpdateBadge()
        {
            badge.Text = section.Badge;
            badge.Foreground = section.BadgeOk ? OkBrush : section.BadgeEmpty ? EmptyBrush : ErrorBrush;
        }

        section.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PathSectionViewModel.Badge)
                || args.PropertyName == nameof(PathSectionViewModel.BadgeOk)
                || args.PropertyName == nameof(PathSectionViewModel.BadgeEmpty))
            {
                UpdateBadge();
            }
        };
        UpdateBadge();

        return new Border
        {
            Background = CardBackground,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Child = stack
        };
    }
}
