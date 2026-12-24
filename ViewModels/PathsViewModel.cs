/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// Форма «Пути стандартов»: паспорта, виджеты и секреты. Папки проектов у Аудита нет.
/// Проверяет каждый путь, сохраняет выбор в local.json и перечитывает каталог паспортов.
/// </summary>
public sealed class PathsViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folders;
    private readonly IStudioSettingsService _settings;
    private readonly IPassportCatalogService _catalog;

    private string _statusText = string.Empty;
    private bool _statusIsError;

    public PathsViewModel(
        IFolderPickerService folders,
        IStudioSettingsService settings,
        IPassportCatalogService catalog)
    {
        _folders = folders;
        _settings = settings;
        _catalog = catalog;

        PassportsSection = new PathSectionViewModel(
            StudioPathKind.Passports,
            "Паспорта",
            "Папка стандарта: внутри hardware\\ и logic\\ с JSON-паспортами.",
            PickAsync);

        WidgetsSection = new PathSectionViewModel(
            StudioPathKind.Widgets,
            "Виджеты",
            "Папка стандарта виджетов HMI: папки с widget.json и STANDARD.json.",
            PickAsync);

        SecretsSection = new PathSectionViewModel(
            StudioPathKind.Secrets,
            "Секреты",
            "Папка или файл secrets.json: пароли и ключи не попадают в API и в экспорт.",
            PickAsync);

        ProjectsSection = new PathSectionViewModel(
            StudioPathKind.Projects,
            "Проекты",
            "Папка Projects семейства: внутри папки проектов по id, у каждого свои Passports.",
            PickAsync);

        Sections = new ObservableCollection<PathSectionViewModel>
        {
            PassportsSection,
            WidgetsSection,
            SecretsSection
        };

        foreach (var section in Sections)
        {
            section.PathChanged += (_, _) => RefreshStatuses();
        }

        PassportsSection.Path = settings.Paths.PassportsDirectory;
        WidgetsSection.Path = settings.Paths.WidgetsDirectory;
        SecretsSection.Path = settings.Paths.SecretsPath;
        ProjectsSection.Path = settings.Paths.ProjectsDirectory;

        SelectStandardsCommand = new AsyncRelayCommand(
            SelectStandardsAsync, null, exception => Fail("Выбор папки Standards: " + exception.Message));
        CheckCommand = new RelayCommand(RefreshStatuses);
        SaveCommand = new RelayCommand(Save);
        ResetCommand = new RelayCommand(Reset);

        RefreshStatuses();
    }

    /// <summary>Окно закрывается; true — пути сохранены и каталог перечитан.</summary>
    public event Action<bool>? CloseRequested;

    public ObservableCollection<PathSectionViewModel> Sections { get; }

    public PathSectionViewModel PassportsSection { get; }

    public PathSectionViewModel WidgetsSection { get; }

    public PathSectionViewModel SecretsSection { get; }

    public PathSectionViewModel ProjectsSection { get; }

    public string SettingsFile => _settings.SettingsFile;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool StatusIsError
    {
        get => _statusIsError;
        private set => SetProperty(ref _statusIsError, value);
    }

    public AsyncRelayCommand SelectStandardsCommand { get; }

    public RelayCommand CheckCommand { get; }

    public RelayCommand SaveCommand { get; }

    public RelayCommand ResetCommand { get; }

    // Удобные свойства для кода и проверок.
    public string PassportsPath
    {
        get => PassportsSection.Path;
        set => PassportsSection.Path = value;
    }

    public string WidgetsPath
    {
        get => WidgetsSection.Path;
        set => WidgetsSection.Path = value;
    }

    public string SecretsPath
    {
        get => SecretsSection.Path;
        set => SecretsSection.Path = value;
    }

    public string ProjectsPath
    {
        get => ProjectsSection.Path;
        set => ProjectsSection.Path = value;
    }

    private async Task<string?> PickAsync(PathSectionViewModel section)
    {
        var (title, start) = section.Kind switch
        {
            StudioPathKind.Passports => ("Папка паспортов — Standards\\Passports", section.Path),
            StudioPathKind.Widgets => ("Папка виджетов — Standards\\widgets", section.Path),
            StudioPathKind.Secrets => ("Место для секретов: папка или файл secrets.json", section.Path),
            _ => ("Папка проектов — Projects", section.Path)
        };

        return await _folders.PickFolderAsync(title, start);
    }

    /// <summary>Быстрый выбор общей папки Standards: подставляет и паспорта, и виджеты.</summary>
    private async Task SelectStandardsAsync()
    {
        var picked = await _folders.PickFolderAsync("Папка Standards (внутри Passports и widgets)", PassportsSection.Path);
        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        var standards = ResolveStandards(picked);
        if (standards is null)
        {
            Fail("В выбранной папке нет Passports и widgets: " + picked);
            return;
        }

        var passports = Path.Combine(standards, "Passports");
        var widgets = Path.Combine(standards, "widgets");
        if (Directory.Exists(passports))
        {
            PassportsSection.Path = passports;
        }

        if (Directory.Exists(widgets))
        {
            WidgetsSection.Path = widgets;
        }

        RefreshStatuses();
    }

    private static string? ResolveStandards(string picked)
    {
        var trimmed = picked.TrimEnd('\\', '/');
        if (Directory.Exists(Path.Combine(trimmed, "Passports"))
            && Directory.Exists(Path.Combine(trimmed, "widgets")))
        {
            return trimmed;
        }

        if (string.Equals(Path.GetFileName(trimmed), "Standards", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var nested = Path.Combine(trimmed, "Standards");
        return Directory.Exists(Path.Combine(nested, "Passports")) ? nested : null;
    }

    private void RefreshStatuses()
    {
        foreach (var section in Sections)
        {
            var check = Check(section.Kind, section.Path);
            if (check.IsEmpty)
            {
                section.SetStatus("Не выбрано", false, true);
            }
            else if (check.Ok)
            {
                section.SetStatus("✓ " + check.Text, true, false);
            }
            else
            {
                section.SetStatus("⚠ " + check.Text, false, false);
            }
        }

        var problems = Sections
            .Where(section => !section.BadgeOk && !section.BadgeEmpty)
            .Select(section => section.Badge)
            .ToList();

        if (problems.Count > 0)
        {
            StatusText = "Исправьте пути:\n" + string.Join("\n", problems);
            StatusIsError = true;
            return;
        }

        var chosen = Sections.Count(section => !section.BadgeEmpty);
        StatusText = chosen == 0
            ? "Пока ничего не выбрано — студия будет пустой."
            : "Выбрано путей: " + chosen + " из " + Sections.Count + ". «Сохранить» запишет выбор в local.json.";
        StatusIsError = false;
    }

    private static PathCheck Check(StudioPathKind kind, string path) => kind switch
    {
        StudioPathKind.Passports => StudioPathValidator.CheckPassports(path),
        StudioPathKind.Widgets => StudioPathValidator.CheckWidgets(path),
        StudioPathKind.Secrets => StudioPathValidator.CheckSecrets(path),
        _ => StudioPathValidator.CheckProjects(path)
    };

    private void Save()
    {
        RefreshStatuses();
        if (StatusIsError)
        {
            StatusText = "Пути не сохранены — исправьте:\n" + StatusText;
            return;
        }

        var paths = new StudioPaths
        {
            PassportsDirectory = PassportsSection.Path.Trim(),
            WidgetsDirectory = WidgetsSection.Path.Trim(),
            SecretsPath = SecretsSection.Path.Trim(),
            ProjectsDirectory = string.Empty
        };

        if (!_settings.Save(paths))
        {
            Fail("Не сохранено: " + _settings.LastError);
            return;
        }

        _catalog.Reload(_catalog.ProjectId);
        StatusText = "Сохранено в " + _settings.SettingsFile + ". Каталог: "
                     + _catalog.Catalog.Hardware.Count + " hardware + "
                     + _catalog.Catalog.Logic.Count + " logic"
                     + (_catalog.Problems.Count > 0 ? "; проблем: " + _catalog.Problems.Count : ".");
        StatusIsError = false;
        CloseRequested?.Invoke(true);
    }

    private void Reset()
    {
        foreach (var section in Sections)
        {
            section.Path = string.Empty;
        }

        RefreshStatuses();
        StatusText = "Все пути очищены — нажмите «Сохранить», чтобы студия осталась пустой.";
        StatusIsError = false;
    }

    private void Fail(string text)
    {
        StatusText = text;
        StatusIsError = true;
    }
}
