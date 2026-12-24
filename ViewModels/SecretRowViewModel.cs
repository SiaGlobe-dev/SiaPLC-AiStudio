/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Threading.Tasks;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// Строка вкладки «Секреты»: название, значение, маска и кнопка «показать».
/// Значение видно только после подтверждения; в API программы не уходит.
/// </summary>
public sealed class SecretRowViewModel : ViewModelBase
{
    private const char Mask = '\u25CF';

    private readonly IConfirmationService _confirm;
    private string _value;
    private bool _isRevealed;

    public SecretRowViewModel(SecretEntry entry, IConfirmationService confirm)
    {
        Id = entry.Id;
        Title = entry.Title;
        IsSecret = entry.IsSecret;
        _value = entry.Value;
        _confirm = confirm;

        ToggleRevealCommand = new AsyncRelayCommand(ToggleRevealAsync, () => IsSecret);
    }

    public string Id { get; }

    public string Title { get; }

    public bool IsSecret { get; }

    public string Value
    {
        get => _value;
        set => SetProperty(ref _value, value ?? string.Empty);
    }

    public bool IsRevealed
    {
        get => _isRevealed;
        private set
        {
            if (SetProperty(ref _isRevealed, value))
            {
                OnPropertyChanged(nameof(PasswordChar));
                OnPropertyChanged(nameof(RevealText));
            }
        }
    }

    /// <summary>Символ маски; '\0' — значение показывается открыто.</summary>
    public char PasswordChar => IsSecret && !IsRevealed ? Mask : '\0';

    public string RevealText => IsRevealed ? "скрыть" : "показать";

    public AsyncRelayCommand ToggleRevealCommand { get; }

    public SecretEntry ToEntry() => new()
    {
        Id = Id,
        Title = Title,
        IsSecret = IsSecret,
        Value = _value
    };

    private async Task ToggleRevealAsync()
    {
        if (_isRevealed)
        {
            IsRevealed = false;
            return;
        }

        var confirmed = await _confirm.ConfirmAsync(
            "Показать секрет",
            "«" + Title + "» будет виден на экране. Показать?");

        if (confirmed)
        {
            IsRevealed = true;
        }
    }
}
