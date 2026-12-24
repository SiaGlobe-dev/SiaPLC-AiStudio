/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Секреты студии в secrets.json по месту, которое выбрал пользователь.
/// Значения живут в файле и в памяти формы; через API программы не отдаются.
/// </summary>
public interface ISecretsService
{
    /// <summary>Файл секретов; пусто — место для секретов не выбрано.</summary>
    string SecretsFile { get; }

    bool IsConfigured { get; }

    bool Exists { get; }

    string LastError { get; }

    /// <summary>Прочитать записи. Файла нет — вернуть пустые значения по умолчанию.</summary>
    IReadOnlyList<SecretEntry> Load();

    /// <summary>Записать записи. false — не удалось, причина в LastError.</summary>
    bool Save(IReadOnlyList<SecretEntry> entries);
}
