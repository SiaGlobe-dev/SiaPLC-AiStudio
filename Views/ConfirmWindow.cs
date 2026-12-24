/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio.Views;

/// <summary>Маленькое окно подтверждения: «Да» / «Отмена».</summary>
public sealed class ConfirmWindow : Window
{
    private ConfirmWindow(string title, string message, string confirmText)
    {
        Title = title;
        Width = 520;
        Height = 210;
        CanResize = false;
        UiBrush.Apply(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiBrush.Res("SurfaceBackground", "#FFFFFF");

        var confirm = new Button
        {
            Content = confirmText,
            Padding = new Thickness(16, 6),
            Background = UiBrush.Res("AccentBrush", "#0050FA"),
            Foreground = UiBrush.Res("OnAccentBrush", "#FFFFFF")
        };
        confirm.Click += (_, _) => Close(true);

        var cancel = new Button { Content = "Отмена", Padding = new Thickness(16, 6) };
        cancel.Click += (_, _) => Close(false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(confirm);
        buttons.Children.Add(cancel);

        var panel = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 12
        };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiBrush.Res("TextPrimary", "#000000")
        });
        panel.Children.Add(buttons);

        Content = panel;
        UiLocalizer.Attach(this);
        Opened += (_, _) => confirm.Focus();
    }

    public static Task<bool> ShowAsync(Window owner, string title, string message, string confirmText = "Показать")
        => new ConfirmWindow(title, message, confirmText).ShowDialog<bool>(owner);
}
