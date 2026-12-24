/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using Avalonia.Controls;
using SiaPLC.AiStudio.Views;

namespace SiaPLC.AiStudio.Services;

/// <summary>Подтверждение через маленькое окно (например «показать секрет»).</summary>
public sealed class ConfirmationService : IConfirmationService
{
    private readonly Func<Window?> _owner;

    public ConfirmationService(Func<Window?> owner)
    {
        _owner = owner;
    }

    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var owner = _owner();
        if (owner is null)
        {
            return false;
        }

        return await ConfirmWindow.ShowAsync(owner, title, message);
    }
}
