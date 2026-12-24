/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Text.Json.Nodes;

namespace SiaPLC.AiStudio.Cases;

/// <summary>
/// Загружает рабочий проект из папки проектов семейства: Projects\&lt;id&gt; (или projects-work\&lt;id&gt;,
/// если папка проектов не выбрана). Ответы, HMI и generated лежат
/// в той же папке проекта — каждый проект самодостаточен.
/// </summary>
public sealed class CaseRepository
{
    public const string AutoclaveCaseId = "autoclave";

    private CaseRepository(
        string caseId,
        string sourceDirectory,
        string answersPath,
        JsonObject answersRoot,
        string proposedAnswersPath,
        JsonObject? proposedAnswersRoot)
    {
        CaseId = caseId;
        SourceDirectory = sourceDirectory;
        AnswersPath = answersPath;
        AnswersRoot = answersRoot;
        ProposedAnswersPath = proposedAnswersPath;
        ProposedAnswersRoot = proposedAnswersRoot;
    }

    public string CaseId { get; }

    public string SourceDirectory { get; }

    /// <summary>Чистовик ручных утверждений. ИИ не создаёт и не редактирует содержимое.</summary>
    public string AnswersPath { get; }

    public JsonObject AnswersRoot { get; }

    /// <summary>Предложения ИИ, только для чтения (answers.proposed.json).</summary>
    public string ProposedAnswersPath { get; }

    public JsonObject? ProposedAnswersRoot { get; }

    public string Title
    {
        get
        {
            try
            {
                return Requirements["title"]?.GetValue<string>() is { Length: > 0 } title
                    ? title
                    : CaseId;
            }
            catch
            {
                return CaseId;
            }
        }
    }

    public string BriefMarkdown => ReadText("brief.md");

    public string DesignMarkdown => ReadText("design.md");

    public JsonNode Requirements => ReadJson("requirements.json");

    public JsonNode Ir => ReadJson("project.ir.json");

    public JsonNode Passports => ReadJson("passports.proposed.json");

    public static bool Exists(string caseId = AutoclaveCaseId) =>
        ProjectRegistry.Get(caseId) is not null;

    public static CaseRepository Load(string caseId = AutoclaveCaseId)
    {
        var source = ProjectRegistry.EnsureProject(caseId);
        var answersPath = Path.Combine(source, "answers.json");

        // answers.json — только ручные утверждения. Пустой файл создаём без копирования
        // предложений ИИ: утверждать может только человек кнопкой в интерфейсе.
        if (!File.Exists(answersPath))
        {
            var seed = new JsonObject
            {
                ["format"] = "siaplc-aistudio/answers/1",
                ["caseId"] = caseId,
                ["answers"] = new JsonArray()
            };
            File.WriteAllText(
                answersPath,
                seed.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        var answersRoot = JsonNode.Parse(File.ReadAllText(answersPath, Encoding.UTF8)) as JsonObject
                          ?? throw new InvalidOperationException("answers.json должен быть JSON-объектом");

        // Миграция формата чистовика после переименования. Меняем только поле format,
        // сами утверждения и подписи не трогаем. Чужие рабочие проекты с прежними
        // approvedBy не переписываем: миграция выполняется, когда все ответы уже в новом формате UI.
        MigrateAnswersFormat(answersRoot, answersPath);

        var proposedPath = Path.Combine(source, "answers.proposed.json");
        JsonObject? proposedRoot = null;
        if (File.Exists(proposedPath))
        {
            try
            {
                proposedRoot = JsonNode.Parse(File.ReadAllText(proposedPath, Encoding.UTF8)) as JsonObject;
            }
            catch
            {
                proposedRoot = null;
            }
        }

        return new CaseRepository(caseId, source, answersPath, answersRoot, proposedPath, proposedRoot);
    }

    /// <summary>
    /// Переводит формат answers.json на siaplc-aistudio/answers/1, но только если все
    /// непустые ответы уже утверждены новым UI. Это миграция схемы, а не подмена утверждений.
    /// </summary>
    private static void MigrateAnswersFormat(JsonObject root, string path)
    {
        var format = root["format"]?.GetValue<string>() ?? string.Empty;
        if (format != "siaaistudio/answers/1")
        {
            return;
        }

        var answers = root["answers"] as JsonArray;
        if (answers is null || answers.Count == 0)
        {
            return;
        }

        foreach (var item in answers.OfType<JsonObject>())
        {
            if (!string.Equals(item["approvedBy"]?.GetValue<string>(), "SiaPLC-AiStudio.UI", StringComparison.Ordinal))
            {
                return;
            }
        }

        root["format"] = "siaplc-aistudio/answers/1";
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public void SaveAnswers()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        File.WriteAllText(
            AnswersPath,
            AnswersRoot.ToJsonString(options),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>Снять все ручные утверждения: чистовик снова пустой, предложения ИИ не трогаем.</summary>
    public void ResetAnswers()
    {
        AnswersRoot["answers"] = new JsonArray();
        SaveAnswers();
    }

    /// <summary>Найти или создать узел чистовика для вопроса. Заполняет его только UI-команда.</summary>
    public JsonObject EnsureAnswerNode(string questionId)
    {
        var answers = AnswersRoot["answers"] as JsonArray;
        if (answers is null)
        {
            answers = new JsonArray();
            AnswersRoot["answers"] = answers;
        }

        foreach (var item in answers.OfType<JsonObject>())
        {
            if (string.Equals(Text(item, "questionId"), questionId, StringComparison.Ordinal))
            {
                return item;
            }
        }

        var created = new JsonObject { ["questionId"] = questionId };
        answers.Add(created);
        return created;
    }

    /// <summary>Предложение ИИ по вопросу (из answers.proposed.json), если есть.</summary>
    public JsonObject? ProposedAnswer(string questionId)
    {
        var answers = ProposedAnswersRoot?["answers"] as JsonArray;
        return answers?.OfType<JsonObject>()
            .FirstOrDefault(item => string.Equals(Text(item, "questionId"), questionId, StringComparison.Ordinal));
    }

    private static string Text(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is not null
            ? value.GetValue<string>()
            : string.Empty;

    private string ReadText(string fileName)
    {
        var path = Path.Combine(SourceDirectory, fileName);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
    }

    private JsonNode ReadJson(string fileName)
    {
        var path = Path.Combine(SourceDirectory, fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"В кейсе нет файла {fileName}", path);
        }

        return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8))
               ?? throw new InvalidOperationException($"Файл {fileName} пуст или некорректен");
    }

}
