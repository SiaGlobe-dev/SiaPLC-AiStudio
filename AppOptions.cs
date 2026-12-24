/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaPLC.AiStudio;

/// <summary>
/// Параметры запуска SiaPLC.AiStudio.
///   --hmi              открыть рабочее место сразу на вкладке «Редактор интерфейса»
///   --widgets          то же самое (старый ключ, оставлен для совместимости)
///   --drawing          открыть «Цифровой чертёж»
///   --project &lt;id&gt;   открыть конкретный проект из выбранной папки Projects (или projects-work)
/// </summary>
public sealed class AppOptions
{
    public bool HmiPreview { get; init; }

    public bool WidgetsPreview { get; init; }

    public bool Workshop { get; init; }
    /// <summary>Открыть сразу раздел «Цифровой чертёж» (для проверки/показа).</summary>
    public bool Drawing { get; init; }

    public string ProjectId { get; init; } = string.Empty;

    /// <summary>Папка готового FBD-проекта для чтения Аудитом: --audit &lt;folder&gt;.</summary>
    public string AuditFolder { get; init; } = string.Empty;

    public static AppOptions Parse(string[] args)
    {
        var hmiPreview = false;
        var widgetsPreview = false;
        var workshop = false;
        var drawing = false;
        var projectId = string.Empty;
        var auditFolder = string.Empty;
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg.Equals("--hmi", StringComparison.OrdinalIgnoreCase))
            {
                hmiPreview = true;
            }
            else if (arg.Equals("--widgets", StringComparison.OrdinalIgnoreCase))
            {
                widgetsPreview = true;
            }
            else if (arg.Equals("--workshop", StringComparison.OrdinalIgnoreCase))
            {
                workshop = true;
            }
            else if (arg.Equals("--drawing", StringComparison.OrdinalIgnoreCase))
            {
                drawing = true;
            }
            else if (arg.Equals("--project", StringComparison.OrdinalIgnoreCase)
                     && index + 1 < args.Length)
            {
                projectId = args[++index];
            }
            else if (arg.StartsWith("--project=", StringComparison.OrdinalIgnoreCase))
            {
                projectId = arg["--project=".Length..];
            }
            else if (arg.Equals("--audit", StringComparison.OrdinalIgnoreCase)
                     && index + 1 < args.Length)
            {
                auditFolder = args[++index].Trim('"');
            }
            else if (arg.StartsWith("--audit=", StringComparison.OrdinalIgnoreCase))
            {
                auditFolder = arg["--audit=".Length..].Trim('"');
            }
        }

        return new AppOptions
        {
            HmiPreview = hmiPreview,
            WidgetsPreview = widgetsPreview,
            Workshop = workshop,
            Drawing = drawing,
            ProjectId = projectId,
            AuditFolder = auditFolder
        };
    }
}
