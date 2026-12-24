/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Threading.Tasks;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>Какой путь настраивается карточкой в форме «Пути».</summary>
public enum StudioPathKind
{
    Passports,
    Widgets,
    Secrets,
    Projects
}

/// <summary>
/// Карточка одного пути в форме «Пути»: заголовок, подсказка, поле пути,
/// кнопка «Выбрать…» и статус-бейдж проверки.
/// </summary>
public sealed class PathSectionViewModel : ViewModelBase
{
    private readonly Func<PathSectionViewModel, Task<string?>> _pick;
    private string _path = string.Empty;
    private string _badge = "Не выбрано";
    private bool _badgeOk;
    private bool _badgeEmpty = true;

    public PathSectionViewModel(
        StudioPathKind kind,
        string title,
        string hint,
        Func<PathSectionViewModel, Task<string?>> pick)
    {
        Kind = kind;
        Title = title;
        Hint = hint;
        _pick = pick;
        BrowseCommand = new AsyncRelayCommand(BrowseAsync);
    }

    public StudioPathKind Kind { get; }

    public string Title { get; }

    public string Hint { get; }

    public AsyncRelayCommand BrowseCommand { get; }

    public event EventHandler? PathChanged;

    public string Path
    {
        get => _path;
        set
        {
            if (SetProperty(ref _path, value ?? string.Empty))
            {
                PathChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string Badge
    {
        get => _badge;
        private set => SetProperty(ref _badge, value);
    }

    public bool BadgeOk
    {
        get => _badgeOk;
        private set => SetProperty(ref _badgeOk, value);
    }

    public bool BadgeEmpty
    {
        get => _badgeEmpty;
        private set => SetProperty(ref _badgeEmpty, value);
    }

    public void SetStatus(string badge, bool ok, bool empty)
    {
        Badge = badge;
        BadgeOk = ok;
        BadgeEmpty = empty;
    }

    private async Task BrowseAsync()
    {
        var picked = await _pick(this);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            Path = picked;
        }
    }
}
