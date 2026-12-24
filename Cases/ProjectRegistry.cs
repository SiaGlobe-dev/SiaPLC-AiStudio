/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: siaplc.ru · MANIFEST-CODE-MIT */
using System.Collections.Generic;

namespace SiaPLC.AiStudio.Cases;

/// <summary>Описание папки проекта для старого рабочего пространства (совместимость API).</summary>
public sealed record ProjectInfo(string Id, string Title, string Directory);

/// <summary>
/// SiaPLC-AiStudio — только «Аудит». Он не создаёт и не хранит собственные проекты:
/// проекты живут в SiaPLC-FBD-Mini\Projects\&lt;пользователь&gt;\&lt;проект&gt;, а студия
/// открывает папку готового FBD-проекта только для чтения (AuditFolderView).
/// Старый реестр оставлен пустым, чтобы прежние модули не искали Projects рядом с AiStudio.
/// </summary>
public static class ProjectRegistry
{
    private const string AuditOnly =
        "SiaPLC-AiStudio — программа Аудита и не создаёт проекты. " +
        "Проект создаётся в SiaPLC-FBD-Mini, затем папка проекта открывается в Аудите.";

    public static string ProjectsRoot => string.Empty;

    public static IReadOnlyList<ProjectInfo> List() => System.Array.Empty<ProjectInfo>();

    public static ProjectInfo? Get(string id) => null;

    public static string EnsureProject(string id) => throw new System.InvalidOperationException(AuditOnly);

    public static ProjectInfo Create(string name, string? sourceId = null) => throw new System.InvalidOperationException(AuditOnly);
}
