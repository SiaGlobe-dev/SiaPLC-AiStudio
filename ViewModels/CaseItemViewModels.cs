/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json.Nodes;
using System.Windows.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SiaPLC.AiStudio.Rendering;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// Карточка вопроса ТЗ. Предложение ИИ читается из answers.proposed.json,
/// а статус «Утверждено» — только из answers.json с подписью ручного клика в студии.
/// </summary>
public sealed class CaseQuestionViewModel : ViewModelBase
{
    private readonly JsonObject _answerNode;
    private readonly Action<CaseQuestionViewModel> _approve;
    private readonly Action<CaseQuestionViewModel, string> _saveCustom;
    private readonly Action<string> _announce;

    private readonly string _irHash;
    private readonly string _passportsHash;
    private bool _stale;
    private bool _safetyConfirmed;
    private bool _isEditing;
    private string _draftAnswer;
    private string _status;
    private string _answerText;
    private bool _isApproved;

    public CaseQuestionViewModel(
        string id,
        string requirementId,
        string text,
        bool blocking,
        bool safetyCritical,
        JsonObject answerNode,
        JsonObject? proposedNode,
        string irHash,
        string passportsHash,
        Action<CaseQuestionViewModel> approve,
        Action<CaseQuestionViewModel, string> saveCustom,
        Action<string> announce)
    {
        Id = id;
        RequirementId = requirementId;
        Text = text;
        IsBlocking = blocking;
        IsSafetyCritical = safetyCritical;
        _answerNode = answerNode;
        _irHash = irHash;
        _passportsHash = passportsHash;
        _stale = UiApproval.IsStaleApproval(answerNode);
        _approve = approve;
        _saveCustom = saveCustom;
        _announce = announce;

        var approvedAnswer = GetString(answerNode, "answer", string.Empty);
        var proposedAnswer = proposedNode is null
            ? string.Empty
            : GetString(proposedNode, "answer", string.Empty);
        Rationale = proposedNode is null
            ? GetString(answerNode, "rationale", string.Empty)
            : GetString(proposedNode, "rationale", string.Empty);

        _isApproved = UiApproval.IsHumanApproved(answerNode, id, approvedAnswer, irHash, passportsHash);
        _status = _isApproved ? "approved" : (_stale ? "stale" : "proposed");
        _answerText = _isApproved
            ? approvedAnswer
            : (proposedAnswer.Length > 0 ? proposedAnswer : "Ответ ещё не предложен.");
        _draftAnswer = _answerText;
        _safetyConfirmed = _isApproved && GetBool(answerNode, "safetyConfirmed");

        ApproveCommand = new RelayCommand(Approve, () => CanApprove);
        EditCommand = new RelayCommand(BeginEdit, () => !IsEditing);
        SaveCommand = new RelayCommand(SaveDraft, () => IsEditing);
        CancelCommand = new RelayCommand(CancelEdit, () => IsEditing);
        ToggleEditCommand = new RelayCommand(() => IsEditing = !IsEditing);
    }

    public string Id { get; }

    public string RequirementId { get; }

    public string Text { get; }

    public bool IsBlocking { get; }

    public bool IsSafetyCritical { get; }

    public string Rationale { get; }

    public string AnswerText
    {
        get => _answerText;
        private set
        {
            if (SetProperty(ref _answerText, value))
            {
                OnPropertyChanged(nameof(DisplayAnswer));
            }
        }
    }

    public string DisplayAnswer => IsEditing ? DraftAnswer : AnswerText;

    /// <summary>Статус берётся только из подписи ручного утверждения в answers.json.</summary>
    public bool IsApproved => _isApproved;

    public bool IsCustom => IsApproved && string.Equals(_status, "custom", StringComparison.OrdinalIgnoreCase);

    public string StatusText => IsApproved
        ? (IsCustom ? "Свой ответ" : "Утверждено")
        : (IsStale ? "Требует повторного утверждения" : "Предложено ИИ");

    /// <summary>Подпись была, но IR/паспорта изменились (или это старое утверждение v1).</summary>
    public bool IsStale => _stale;

    public bool ShowStaleHint => _stale && !IsApproved;

    public string StaleHint => "IR или паспорта изменились после утверждения — утвердите заново.";

    public IBrush StatusBrush => IsApproved ? AppTheme.SuccessBrush : AppTheme.WarningBrush;

    public bool SafetyConfirmed
    {
        get => _safetyConfirmed;
        set
        {
            if (SetProperty(ref _safetyConfirmed, value))
            {
                OnPropertyChanged(nameof(CanApprove));
                OnPropertyChanged(nameof(ShowSafetyHint));
                OnPropertyChanged(nameof(ShowSafetyConfirmed));
                ((RelayCommand)ApproveCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanApprove => !IsApproved && (!IsSafetyCritical || SafetyConfirmed);

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (SetProperty(ref _isEditing, value))
            {
                OnPropertyChanged(nameof(DisplayAnswer));
                OnPropertyChanged(nameof(AnswerText));
                ((RelayCommand)EditCommand).RaiseCanExecuteChanged();
                ((RelayCommand)SaveCommand).RaiseCanExecuteChanged();
                ((RelayCommand)CancelCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public string DraftAnswer
    {
        get => _draftAnswer;
        set
        {
            if (SetProperty(ref _draftAnswer, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(DisplayAnswer));
            }
        }
    }

    public ICommand ApproveCommand { get; }

    public ICommand EditCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand ToggleEditCommand { get; }

    public string SafetyHint => IsSafetyCritical
        ? "Требует подтверждения специалистом. Отметьте проверку перед утверждением."
        : string.Empty;

    /// <summary>Подсказка видна, пока проверка специалистом не подтверждена и ответ не утверждён.</summary>
    public bool ShowSafetyHint => IsSafetyCritical && !SafetyConfirmed && !IsApproved;

    /// <summary>Зелёная строка после подтверждения проверки специалистом или утверждения.</summary>
    public bool ShowSafetyConfirmed => IsSafetyCritical && (SafetyConfirmed || IsApproved);

    public string SafetyConfirmedText => "Проверка специалистом подтверждена";

    private void Approve()
    {
        if (!CanApprove)
        {
            _announce($"{Id}: сначала подтвердите проверку безопасности.");
            return;
        }

        UiApproval.MarkApproved(_answerNode, Id, AnswerText, SafetyConfirmed, _irHash, _passportsHash);
        _stale = false;
        _status = "approved";
        _isApproved = true;
        NotifyApproval();
        _approve(this);
    }

    private void BeginEdit()
    {
        _draftAnswer = AnswerText;
        OnPropertyChanged(nameof(DraftAnswer));
        IsEditing = true;
    }

    private void SaveDraft()
    {
        var text = DraftAnswer.Trim();
        if (text.Length == 0)
        {
            _announce("Ответ не может быть пустым.");
            return;
        }

        // Человек сам ввёл ответ и нажал «Сохранить» — это и есть его утверждение.
        UiApproval.MarkApproved(_answerNode, Id, text, SafetyConfirmed, _irHash, _passportsHash);
        _stale = false;
        _answerNode["status"] = "custom";
        _status = "custom";
        _isApproved = true;
        AnswerText = text;
        IsEditing = false;
        NotifyApproval();
        _saveCustom(this, text);
    }

    private void CancelEdit()
    {
        _draftAnswer = AnswerText;
        OnPropertyChanged(nameof(DraftAnswer));
        IsEditing = false;
    }

    private void NotifyApproval()
    {
        OnPropertyChanged(nameof(IsApproved));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(IsStale));
        OnPropertyChanged(nameof(ShowStaleHint));
        OnPropertyChanged(nameof(CanApprove));
        OnPropertyChanged(nameof(ShowSafetyHint));
        OnPropertyChanged(nameof(ShowSafetyConfirmed));
        ((RelayCommand)ApproveCommand).RaiseCanExecuteChanged();
    }

    private static string GetString(JsonObject node, string key, string fallback) =>
        node.TryGetPropertyValue(key, out var value) && value is not null
            ? value.GetValue<string>()
            : fallback;

    private static bool GetBool(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value)
        && value is not null
        && value.GetValueKind() == System.Text.Json.JsonValueKind.True;
}

public sealed class RequirementRowViewModel
{
    public RequirementRowViewModel(string id, string text, string priority, string status, string acceptance, string implementsText, string tests)
    {
        Id = id;
        Text = text;
        Priority = priority;
        Status = status;
        Acceptance = acceptance;
        ImplementsText = implementsText;
        Tests = tests;
    }

    public string Id { get; }

    public string Text { get; }

    public string Priority { get; }

    public string Status { get; }

    public string Acceptance { get; }

    public string ImplementsText { get; }

    public string Tests { get; }

    public string StatusText => Status switch
    {
        "accepted" => "Принято",
        "blocked" => "Заблокировано",
        "needs_clarification" => "Нужны уточнения",
        _ => "Черновик"
    };

    public IBrush StatusBrush => Status switch
    {
        "accepted" => AppTheme.SuccessBrush,
        "blocked" => AppTheme.DangerBrush,
        "needs_clarification" => AppTheme.WarningBrush,
        _ => AppTheme.MutedBrush
    };
}

public sealed class HardwareRowViewModel
{
    public HardwareRowViewModel(string id, string passport, string status, string implementation, string requirements)
    {
        Id = id;
        Passport = passport;
        Status = status;
        Implementation = implementation;
        Requirements = requirements;
    }

    public string Id { get; }

    public string Passport { get; }

    public string Status { get; }

    public string Implementation { get; }

    public string Requirements { get; }

    public bool Implemented => string.Equals(Implementation, "implemented", StringComparison.OrdinalIgnoreCase);

    public string StatusText => Implemented ? "Реализовано" : "Нет драйвера";

    public IBrush StatusBrush => Implemented ? AppTheme.SuccessBrush : AppTheme.WarningBrush;
}

public sealed class LogicRowViewModel
{
    public LogicRowViewModel(string id, string passport, string status, bool implemented)
    {
        Id = id;
        Passport = passport;
        Status = status;
        Implemented = implemented;
    }

    public string Id { get; }

    public string Passport { get; }

    public string Status { get; }

    public bool Implemented { get; }

    public string StatusText => Implemented ? "Реализовано" : "Нет драйвера";

    public IBrush StatusBrush => Implemented ? AppTheme.SuccessBrush : AppTheme.WarningBrush;
}

public sealed class PresetRowViewModel
{
    public PresetRowViewModel(string id, string name, int temperatureC, int durationSeconds, bool purge)
    {
        Id = id;
        Name = name;
        TemperatureC = temperatureC;
        DurationSeconds = durationSeconds;
        Purge = purge;
    }

    public string Id { get; }

    public string Name { get; }

    public int TemperatureC { get; }

    public int DurationSeconds { get; }

    public bool Purge { get; }

    public string TemperatureText => $"{TemperatureC} °C";

    public string DurationText => TimeSpan.FromSeconds(DurationSeconds)
        .ToString(DurationSeconds >= 3600 ? @"h\:mm\:ss" : @"mm\:ss");

    public string PurgeText => Purge ? "да" : "нет";
}

public sealed class DiagnosticRowViewModel
{
    public DiagnosticRowViewModel(string severity, string code, string message, string detail)
    {
        Severity = severity;
        Code = code;
        Message = message;
        Detail = detail;
    }

    public string Severity { get; }

    public string Code { get; }

    public string Message { get; }

    public string Detail { get; }

    public string Icon => Severity == "error" ? "✕" : Severity == "warning" ? "!" : "i";

    public IBrush Brush => Severity switch
    {
        "error" => AppTheme.DangerBrush,
        "warning" => AppTheme.WarningBrush,
        _ => AppTheme.InfoBrush
    };
}

public sealed class ChatMessageViewModel
{
    public ChatMessageViewModel(string author, string text, bool isUser)
    {
        Author = author;
        Text = text;
        IsUser = isUser;
    }

    public string Author { get; }

    public string Text { get; }

    public bool IsUser { get; }

    public HorizontalAlignment Alignment => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public IBrush BubbleBackground => IsUser
        ? AppTheme.AccentBrush
        : SiaPLC.AiStudio.Rendering.UiBrush.Res("SecondaryBackground", "#F1F4F9");

    public IBrush BubbleForeground => IsUser
        ? SiaPLC.AiStudio.Rendering.UiBrush.Res("OnAccentBrush", "#FFFFFF")
        : SiaPLC.AiStudio.Rendering.UiBrush.Res("TextPrimary", "#000000");

    public string AuthorLabel => IsUser ? "Вы" : "AI-помощник";
}
