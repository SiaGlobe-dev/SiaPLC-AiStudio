/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using SiaPLC.AiStudio.ViewModels;

namespace SiaPLC.AiStudio.Controls;

/// <summary>
/// Мини-превью страницы панели: рисует прямоугольники раскладки (планшет или телефон)
/// без вложенных ItemsControl — так проще и без ошибок привязок в XAML.
/// </summary>
public sealed class ProjectPreview : Control
{
    public static readonly StyledProperty<IReadOnlyList<PreviewBox>?> BoxesProperty =
        AvaloniaProperty.Register<ProjectPreview, IReadOnlyList<PreviewBox>?>(nameof(Boxes));

    static ProjectPreview()
    {
        AffectsRender<ProjectPreview>(BoxesProperty);
    }

    public IReadOnlyList<PreviewBox>? Boxes
    {
        get => GetValue(BoxesProperty);
        set => SetValue(BoxesProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var boxes = Boxes;
        if (boxes is null)
        {
            return;
        }

        foreach (var box in boxes)
        {
            context.DrawRectangle(box.Brush, null, new Rect(box.X, box.Y, box.W, box.H), 3, 3);
        }
    }
}
