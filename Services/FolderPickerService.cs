/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace SiaPLC.AiStudio.Services;

/// <summary>Системный выбор папки (Avalonia StorageProvider) для формы «Пути».</summary>
public sealed class FolderPickerService : IFolderPickerService
{
    private readonly Func<Window?> _owner;

    public FolderPickerService(Func<Window?> owner)
    {
        _owner = owner;
    }

    public async Task<string?> PickFolderAsync(string title, string? startPath = null)
    {
        var owner = _owner();
        if (owner?.StorageProvider is not { } storage)
        {
            return null;
        }

        IStorageFolder? start = null;
        if (!string.IsNullOrWhiteSpace(startPath))
        {
            try
            {
                var candidate = startPath.Trim();
                if (Directory.Exists(candidate))
                {
                    start = await storage.TryGetFolderFromPathAsync(candidate);
                }
                else if (File.Exists(candidate) && Path.GetDirectoryName(candidate) is { Length: > 0 } parent)
                {
                    start = await storage.TryGetFolderFromPathAsync(parent);
                }
            }
            catch
            {
                start = null;
            }
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = start
        });

        var folder = folders.FirstOrDefault();
        return folder?.TryGetLocalPath();
    }
}
