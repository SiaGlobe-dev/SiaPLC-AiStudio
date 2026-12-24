/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using SiaPLC.AiStudio.Cases;

namespace SiaPLC.AiStudio.Hmi;

public sealed record HmiBundleFile(string Name, long Bytes, string Sha256);

public sealed record HmiBundle(
    string Directory,
    HmiProjectModel Model,
    string OperatorJson,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<HmiBundleFile> Files)
{
    public string OperatorJsonPath => Path.Combine(Directory, "operator.json");

    public string PanelPath => Path.Combine(Directory, "panel.html");

    public string ManifestPath => Path.Combine(Directory, "hmi.manifest.json");
}

/// <summary>
/// Собирает реальные HMI-файлы (panel.html, operator.css/js/json) из IR.
/// Эти же файлы потом встраиваются в прошивку ESP32-S3.
/// </summary>
public static class HmiGenerator
{
    public static readonly string[] TemplateNames = { "panel.html", "operator.css", "operator.js" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver()
    };

    public static HmiBundle Generate(CaseRepository repository, string? outputDirectory = null)
    {
        var model = HmiProjectModel.FromCase(repository);
        Directory.CreateDirectory(outputDirectory ?? DefaultDirectory(repository.CaseId));
        var directory = Path.GetFullPath(outputDirectory ?? DefaultDirectory(repository.CaseId));

        foreach (var template in TemplateNames)
        {
            File.Copy(FindTemplate(template), Path.Combine(directory, template), overwrite: true);
        }

        var operatorJson = model.BuildOperatorJson().ToJsonString(JsonOptions);
        WriteUtf8(Path.Combine(directory, "operator.json"), operatorJson);
        WriteUtf8(Path.Combine(directory, "README.md"), BuildReadme(model));

        var now = DateTimeOffset.Now;
        var files = new List<HmiBundleFile>();
        foreach (var name in TemplateNames.Concat(new[] { "operator.json", "README.md" }))
        {
            files.Add(Describe(Path.Combine(directory, name)));
        }

        var bundle = new HmiBundle(directory, model, operatorJson, now, files);
        WriteUtf8(bundle.ManifestPath, BuildManifest(model, now, files));

        return bundle;
    }

    public static string DefaultDirectory(string caseId) =>
        Path.Combine(ProjectRegistry.ProjectsRoot, caseId, "hmi");

    public static string FindTemplate(string name)
    {
        var local = Path.Combine(AppContext.BaseDirectory, "hmi-templates", name);
        if (File.Exists(local))
        {
            return local;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "Hmi", "Templates", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(
            $"Не найден шаблон HMI «{name}». Ожидался hmi-templates\\{name} рядом с программой.",
            local);
    }

    private static HmiBundleFile Describe(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return new HmiBundleFile(
            Path.GetFileName(path),
            bytes.LongLength,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    private static string BuildManifest(HmiProjectModel model, DateTimeOffset generatedAt, IReadOnlyList<HmiBundleFile> files)
    {
        var manifest = new
        {
            format = "siaplc-aistudio/hmi-manifest/1",
            caseId = model.CaseId,
            project = model.Title,
            device = model.Device,
            board = model.BoardId,
            source = "project.ir.json",
            generatedBy = "SiaPLC-AiStudio",
            generatedAt = generatedAt.ToString("O"),
            files = files.Select(f => new { name = f.Name, bytes = f.Bytes, sha256 = f.Sha256 }).ToArray()
        };

        return JsonSerializer.Serialize(manifest, JsonOptions);
    }

    private static string BuildReadme(HmiProjectModel model) =>
        $$"""
        # HMI «{{model.Title}}»

        Файлы сгенерированы SiaPLC-AiStudio из `project.ir.json` кейса `{{model.CaseId}}`.
        Это реальный HTML/CSS/JS, а не макет Avalonia.

        | Файл | Назначение |
        |---|---|
        | `panel.html` | оболочка панели оператора |
        | `operator.css` | оформление, телефон и планшет |
        | `operator.js` | строит интерфейс из `operator.json` и опрашивает API |
        | `operator.json` | описание виджетов, страниц, таблицы, пресетов, настроек и СТЕНД-датчиков |
        | `hmi.manifest.json` | SHA-256 файлов на момент генерации |

        API демо-сервера Studio:

        ```text
        GET  /hmi/api/state
        POST /hmi/api/command   {"action":"start"}
        ```

        На ESP32-S3 те же `panel.html`, `operator.css`, `operator.js` и
        `operator.json` встраиваются в прошивку и отдаются с корня `/`.
        Относительные пути (`api/state`) работают и в Studio, и на плате.

        На плате в разделе «Настройки» доступен **Стендовый режим**: он
        подменяет только чтение датчиков, не отключает защиты и не
        сохраняется в NVS. В демо-сервере Studio этот блок скрыт.
        """;

    private static void WriteUtf8(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
}
