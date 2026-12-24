/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia.Media;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Rendering;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>Карточка паспорта в галерее: объяснение для человека, а не таблица полей.</summary>
public sealed class PassportCardViewModel
{
    private readonly Passport _passport;

    public PassportCardViewModel(Passport passport, bool implemented)
    {
        _passport = passport;
        Implemented = implemented;
    }

    public bool Implemented { get; }

    public string Icon => string.IsNullOrWhiteSpace(_passport.Human?.Icon) ? "📄" : _passport.Human!.Icon;

    public string Title => string.IsNullOrWhiteSpace(_passport.Name) ? _passport.Id : _passport.Name;

    public string IdVersion => _passport.Id + " · v" + (string.IsNullOrWhiteSpace(_passport.Version) ? "1.0" : _passport.Version);

    /// <summary>Понятное имя категории вместо технического кода.</summary>
    public string CategoryLabel => _passport.Category switch
    {
        "logic" => "Логический блок",
        "web" => "Веб-панель",
        "sensor" => "Датчик",
        "actuator" => "Исполнитель",
        "display" => "Экран",
        "net" => "Сеть",
        "storage" => "Память",
        "safety" => "Защита",
        "power" => "Питание",
        "input" => "Кнопка",
        "output" => "Сигнал",
        "level" => "Уровни",
        "load" => "Нагрузка",
        _ => "Паспорт"
    };

    public string Problem => string.IsNullOrWhiteSpace(_passport.Human?.Problem)
        ? "Описание в паспорте пока не заполнено."
        : _passport.Human!.Problem;

    public string How => string.IsNullOrWhiteSpace(_passport.Human?.How)
        ? "Как работает — в паспорте."
        : _passport.Human!.How;

    public string Tip => _passport.Human?.Tip ?? string.Empty;

    public bool HasTip => Tip.Length > 0;

    public string ScopeText => string.Equals(_passport.Scope, "project", StringComparison.Ordinal)
        ? "проектный"
        : "стандарт";

    public IBrush StateBrush => Implemented ? AppTheme.SuccessBrush : AppTheme.WarningBrush;

    public string StateText => Implemented ? "есть драйвер" : "нет драйвера";
}