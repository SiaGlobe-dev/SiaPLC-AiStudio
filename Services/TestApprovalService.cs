/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Cases;

namespace SiaPLC.AiStudio.Services;

public sealed class TestApprovalEntry
{
    public string QuestionId { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public string DelegationId { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string IrHash { get; set; } = string.Empty;
    public string PassportsHash { get; set; } = string.Empty;
}

public sealed record TestApprovalResult(
    bool Allowed,
    bool TestOnly,
    string DelegationId,
    bool AllowFlash,
    IReadOnlyList<string> Reasons);

/// <summary>
/// Тестовые подтверждения ИИ. Живут отдельно от answers.json и никогда не
/// становятся человеческими утверждениями. Действуют только при активном
/// test-допуске и совпадении IR/паспортов.
/// </summary>
public static class TestApprovalService
{
    public const string FileName = "test-approvals.json";
    public const string Format = "siaplc-aistudio/test-approvals/1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed class TestApprovalDocument
    {
        public string Format { get; set; } = TestApprovalService.Format;
        public List<TestApprovalEntry> Approvals { get; set; } = new();
    }

    public static string FilePath(CaseRepository repository) =>
        Path.Combine(repository.SourceDirectory, FileName);

    public static (bool Ok, string Error) Approve(
        CaseRepository repository,
        string token,
        string questionId,
        string answer)
    {
        var delegation = TestDelegationService.Shared.ValidateToken(token, repository.CaseId, "answers");
        if (delegation is null)
        {
            return (false, "тестовый допуск недействителен или истёк");
        }

        questionId = (questionId ?? string.Empty).Trim();
        answer = (answer ?? string.Empty).Trim();
        if (questionId.Length == 0 || answer.Length == 0)
        {
            return (false, "нужны questionId и answer");
        }

        if (!QuestionExists(repository, questionId))
        {
            return (false, "вопрос не найден в requirements.json: " + questionId);
        }

        if (IsSafetyCritical(repository, questionId) && !delegation.AllowSafety)
        {
            return (false, "вопрос " + questionId + " силовой: нужен отдельный допуск safety");
        }

        var (irHash, passportsHash) = UiApproval.ProjectHashes(repository);
        var entry = new TestApprovalEntry
        {
            QuestionId = questionId,
            Answer = answer,
            DelegationId = delegation.Id,
            Subject = delegation.Subject,
            ApprovedAt = DateTimeOffset.Now,
            ExpiresAt = delegation.ExpiresAt,
            IrHash = irHash,
            PassportsHash = passportsHash
        };

        var document = Load(repository);
        document.Approvals.RemoveAll(x =>
            string.Equals(x.QuestionId, questionId, StringComparison.Ordinal)
            && string.Equals(x.DelegationId, delegation.Id, StringComparison.Ordinal));
        document.Approvals.Add(entry);
        Save(repository, document);
        return (true, string.Empty);
    }

    public static TestApprovalResult Evaluate(CaseRepository repository, BuildApproval human)
    {
        if (human.Allowed)
        {
            return new TestApprovalResult(false, false, string.Empty, false, Array.Empty<string>());
        }

        var blocking = BlockingQuestionIds(repository);
        if (blocking.Count == 0)
        {
            return new TestApprovalResult(false, false, string.Empty, false, new[] { "нет блокирующих вопросов" });
        }

        var document = Load(repository);
        var (irHash, passportsHash) = UiApproval.ProjectHashes(repository);
        var missing = new List<string>();
        var usedDelegations = new List<TestDelegationRecord>();

        foreach (var questionId in blocking)
        {
            var entry = document.Approvals
                .Where(x => string.Equals(x.QuestionId, questionId, StringComparison.Ordinal))
                .OrderByDescending(x => x.ApprovedAt)
                .FirstOrDefault();

            if (entry is null)
            {
                missing.Add(questionId + " (нет тестового подтверждения)");
                continue;
            }

            var delegation = TestDelegationService.Shared.FindById(entry.DelegationId);
            if (!TestDelegationService.Shared.IsActive(delegation))
            {
                missing.Add(questionId + " (допуск истёк/отозван)");
                continue;
            }

            if (delegation is not null && IsSafetyCritical(repository, questionId) && !delegation.AllowSafety)
            {
                missing.Add(questionId + " (силовой вопрос без safety-допуска)");
                continue;
            }

            if (!string.Equals(entry.IrHash, irHash, StringComparison.Ordinal)
                || !string.Equals(entry.PassportsHash, passportsHash, StringComparison.Ordinal))
            {
                missing.Add(questionId + " (IR/паспорта изменились)");
                continue;
            }

            if (entry.ExpiresAt <= DateTimeOffset.Now)
            {
                missing.Add(questionId + " (тестовое подтверждение истекло)");
                continue;
            }

            if (delegation is not null && !delegation.Permissions.Contains("generate"))
            {
                missing.Add(questionId + " (допуск без разрешения генерации)");
                continue;
            }

            if (delegation is not null)
            {
                usedDelegations.Add(delegation);
            }
        }

        var allowed = missing.Count == 0;
        var delegationIds = usedDelegations.Select(x => x.Id).Distinct().ToArray();
        var allowFlash = usedDelegations.Any(x => x.Permissions.Contains("flash-bench"));
        return new TestApprovalResult(
            allowed,
            allowed,
            string.Join(",", delegationIds),
            allowFlash,
            allowed ? Array.Empty<string>() : missing);
    }

    public static bool IsSafetyCritical(CaseRepository repository, string questionId)
    {
        try
        {
            var answers = repository.ProposedAnswersRoot?["answers"] as JsonArray;
            var node = answers?.OfType<JsonObject>()
                .FirstOrDefault(x => string.Equals(Text(x, "questionId"), questionId, StringComparison.Ordinal));
            return node is not null && Flag(node, "safetyCritical");
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<string> BlockingQuestionIds(CaseRepository repository)
    {
        var result = new List<string>();
        try
        {
            if (repository.Requirements?["openQuestions"] is JsonArray questions)
            {
                foreach (var question in questions.OfType<JsonObject>())
                {
                    var id = Text(question, "id");
                    if (id.Length > 0 && Flag(question, "blocking"))
                    {
                        result.Add(id);
                    }
                }
            }
        }
        catch
        {
            // нет requirements — нет тестового допуска
        }

        return result;
    }

    private static bool QuestionExists(CaseRepository repository, string questionId)
    {
        try
        {
            return repository.Requirements?["openQuestions"] is JsonArray questions
                   && questions.OfType<JsonObject>().Any(x => string.Equals(Text(x, "id"), questionId, StringComparison.Ordinal));
        }
        catch
        {
            return false;
        }
    }

    private static TestApprovalDocument Load(CaseRepository repository)
    {
        try
        {
            var path = FilePath(repository);
            if (!File.Exists(path))
            {
                return new TestApprovalDocument();
            }

            return JsonSerializer.Deserialize<TestApprovalDocument>(File.ReadAllText(path)) ?? new TestApprovalDocument();
        }
        catch
        {
            return new TestApprovalDocument();
        }
    }

    private static void Save(CaseRepository repository, TestApprovalDocument document)
    {
        var path = FilePath(repository);
        if (File.Exists(path))
        {
            try
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }
            catch
            {
                // бэкап не обязателен
            }
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(document, JsonOptions),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, path, overwrite: true);
    }

    private static string Text(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue jsonValue
        && jsonValue.TryGetValue<string>(out var text)
            ? text
            : string.Empty;

    private static bool Flag(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue jsonValue
        && jsonValue.TryGetValue<bool>(out var flag)
        && flag;
}
