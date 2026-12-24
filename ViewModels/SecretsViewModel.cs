/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.ObjectModel;
using System.Linq;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.ViewModels;

/// <summary>
/// Вкладка «Секреты»: secrets.json по месту, выбранному в «Путях».
/// Пароли под маской, показ — по подтверждению; через API программы не отдаются.
/// </summary>
public sealed class SecretsViewModel : ViewModelBase
{
    private readonly ISecretsService _secrets;
    private readonly IConfirmationService _confirm;

    private string _pathText = string.Empty;
    private string _hintText = string.Empty;
    private string _statusText = string.Empty;
    private bool _statusIsError;

    public SecretsViewModel(ISecretsService secrets, IConfirmationService confirm)
    {
        _secrets = secrets;
        _confirm = confirm;

        SaveCommand = new RelayCommand(Save);
        ReloadCommand = new RelayCommand(Reload);
    }

    public ObservableCollection<SecretRowViewModel> Rows { get; } = new();

    public string PathText
    {
        get => _pathText;
        private set => SetProperty(ref _pathText, value);
    }

    public string HintText
    {
        get => _hintText;
        private set => SetProperty(ref _hintText, value);
    }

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

    public RelayCommand SaveCommand { get; }

    public RelayCommand ReloadCommand { get; }

    public void Reload()
    {
        Rows.Clear();
        foreach (var entry in _secrets.Load())
        {
            Rows.Add(new SecretRowViewModel(entry, _confirm));
        }

        if (!_secrets.IsConfigured)
        {
            PathText = "Место для секретов не выбрано — откройте кнопку «Пути».";
            HintText = "Пока место не выбрано, секретам некуда сохраняться. Студия работает и без них.";
            Fail("Секреты некуда сохранять: не выбрано место в «Путях».");
            return;
        }

        PathText = "Файл секретов: " + _secrets.SecretsFile;
        HintText = _secrets.Exists
            ? "Значения лежат в файле. В API программы и в экспорт не попадают; пароли показываются по кнопке «показать» после подтверждения."
            : "Файл ещё не создан. Заполните поля и нажмите «Сохранить». Проект собирается и без файла — подставляются заглушки.";
        StatusText = _secrets.LastError.Length > 0 ? "⚠ " + _secrets.LastError : string.Empty;
        StatusIsError = _secrets.LastError.Length > 0;
    }

    private void Save()
    {
        if (!_secrets.IsConfigured)
        {
            Fail("Не сохранено: не выбрано место для секретов.");
            return;
        }

        var entries = Rows.Select(row => row.ToEntry()).ToList();
        if (!_secrets.Save(entries))
        {
            Fail("Не сохранено: " + _secrets.LastError);
            return;
        }

        HintText = "Секреты сохранены в " + _secrets.SecretsFile;
        StatusText = "Сохранено записей: " + entries.Count + ".";
        StatusIsError = false;
    }

    private void Fail(string text)
    {
        StatusText = text;
        StatusIsError = true;
    }
}
