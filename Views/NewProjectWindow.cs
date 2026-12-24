/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.FbdMini.Services;

namespace SiaPLC.AiStudio.Views;

/// <summary>Маленькое окно создания проекта: имя → папка Projects\&lt;id&gt;.</summary>
public sealed class NewProjectWindow : Window
{
    private readonly TextBox _name;

    public NewProjectWindow()
    {
        Title = "Копия проекта";
        Width = 460;
        Height = 230;
        CanResize = false;
        UiBrush.Apply(this);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiBrush.Res("SurfaceBackground", "#FFFFFF");

        _name = new TextBox
        {
            PlaceholderText = "Например: Насосная станция",
            Margin = new Thickness(0, 4, 0, 0)
        };

        var create = new Button { Content = "Создать копию", Padding = new Thickness(16, 6) };
        create.Click += (_, _) => Close(_name.Text?.Trim());

        var cancel = new Button { Content = "Отмена", Padding = new Thickness(16, 6) };
        cancel.Click += (_, _) => Close(null);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(create);
        buttons.Children.Add(cancel);

        var panel = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10
        };
        panel.Children.Add(new TextBlock
        {
            Text = "Название нового проекта",
            FontWeight = FontWeight.SemiBold,
            Foreground = UiBrush.Res("TextPrimary", "#000000")
        });
        panel.Children.Add(_name);
        panel.Children.Add(new TextBlock
        {
            Text = "Будет создана копия открытого проекта. Утверждения и собранная прошивка в копию не переносятся.",
            Foreground = UiBrush.Res("TextMuted", "#64748B")
        });
        panel.Children.Add(buttons);

        Content = panel;
        UiLocalizer.Attach(this);
        Opened += (_, _) => _name.Focus();
    }

    public static Task<string?> ShowAsync(Window owner) =>
        new NewProjectWindow().ShowDialog<string?>(owner);
}
