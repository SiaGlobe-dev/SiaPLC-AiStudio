/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Локальные настройки студии: выбранные пользователем пути к стандартам
/// (паспорта, виджеты) и к месту хранения секретов. Хранятся в local.json.
/// </summary>
public interface IStudioSettingsService
{
    /// <summary>Текущие пути; пока пользователь ничего не выбрал — пустые.</summary>
    StudioPaths Paths { get; }

    /// <summary>Файл, в котором лежат настройки (local.json рядом с exe или в профиле).</summary>
    string SettingsFile { get; }

    /// <summary>Причина последней ошибки чтения/записи; пусто — ошибок не было.</summary>
    string LastError { get; }

    /// <summary>Прочитать настройки с диска. Нет файла — остаются пустые пути, это норма.</summary>
    void Load();

    /// <summary>Сохранить настройки. false — не удалось, причина в LastError.</summary>
    bool Save(StudioPaths paths);
}
