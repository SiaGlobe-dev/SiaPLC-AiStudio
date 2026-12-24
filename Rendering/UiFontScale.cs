/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace SiaPLC.AiStudio.Rendering;

/// <summary>
/// Увеличивает/уменьшает шрифт всего интерфейса. Базовый размер элемента
/// запоминается один раз, поэтому повторные применения не накапливают масштаб.
/// </summary>
public static class UiFontScale
{
    public const double BaseSize = 14.0;

    private static readonly ConditionalWeakTable<Control, StrongBox<double>> Bases = new();

    public static void Apply(Visual root, double targetSize)
    {
        var ratio = Math.Clamp(targetSize, 10, 32) / BaseSize;
        foreach (var visual in root.GetVisualDescendants())
        {
            // Масштабируем только сами текстовые элементы. Если менять ещё и
            // TemplatedControl (TreeViewItem, Button, TabItem), новые контейнеры
            // наследуют уже увеличенный размер и шрифт «разъезжается».
            // Один размер на всю форму: пользователь задаёт его кнопками A− / A+.
            // Никаких «своих» размеров у отдельных надписей быть не должно.
            switch (visual)
            {
                case TextBlock text:
                    Set(text, targetSize);
                    break;
                case TextBox textBox:
                    Set(textBox, targetSize);
                    break;
                case TemplatedControl templated when templated is Avalonia.Controls.Button or Avalonia.Controls.CheckBox or Avalonia.Controls.ComboBox:
                    Set(templated, targetSize);
                    break;
            }
        }
    }

    private static void Set(Control control, double target)
    {
        var size = Math.Round(Math.Clamp(target, 10, 32), 1);
        switch (control)
        {
            case TextBlock text when Math.Abs(text.FontSize - size) > 0.05:
                text.FontSize = size;
                break;
            case TemplatedControl templated when Math.Abs(templated.FontSize - size) > 0.05:
                templated.FontSize = size;
                break;
        }
    }

    private static void Scale(Control control, double current, double ratio)
    {
        if (!Bases.TryGetValue(control, out var box))
        {
            box = new StrongBox<double>(current > 0 ? current : 12);
            Bases.Add(control, box);
        }

        var size = Math.Round(box.Value * ratio, 1);
        if (double.IsNaN(size) || size <= 0)
        {
            return;
        }

        switch (control)
        {
            case TextBlock text when Math.Abs(text.FontSize - size) > 0.05:
                text.FontSize = size;
                break;
            case TemplatedControl templated when Math.Abs(templated.FontSize - size) > 0.05:
                templated.FontSize = size;
                break;
        }
    }
}
