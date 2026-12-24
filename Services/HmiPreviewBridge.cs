/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Hmi;

namespace SiaPLC.AiStudio.Services;

/// <summary>
/// Мост между HMI-симулятором студии и редактором интерфейса: редактор
/// показывает те же данные, что уйдут на панель, не поднимая отдельный сервер.
/// </summary>
public static class HmiPreviewBridge
{
    private sealed class Entry
    {
        public string Ui { get; init; } = string.Empty;
        public JsonObject State { get; init; } = new();
        public Func<JsonObject?, HmiCommandResult>? Command { get; init; }
    }

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    public static void Publish(string caseId, string ui, JsonObject state)
    {
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return;
        }

        var snapshot = state.DeepClone() as JsonObject ?? new JsonObject();
        lock (Gate)
        {
            var command = Entries.TryGetValue(caseId, out var previous) ? previous.Command : null;
            Entries[caseId] = new Entry
            {
                Ui = ui ?? string.Empty,
                State = snapshot,
                Command = command
            };
        }
    }

    public static void RegisterCommand(string caseId, Func<JsonObject?, HmiCommandResult> command)
    {
        if (string.IsNullOrWhiteSpace(caseId))
        {
            return;
        }

        lock (Gate)
        {
            var ui = Entries.TryGetValue(caseId, out var previous) ? previous.Ui : string.Empty;
            var state = previous?.State ?? new JsonObject();
            Entries[caseId] = new Entry { Ui = ui, State = state, Command = command };
        }
    }

    public static JsonObject? State(string caseId)
    {
        lock (Gate)
        {
            return Entries.TryGetValue(caseId, out var entry) ? entry.State.DeepClone() as JsonObject : null;
        }
    }

    public static string? Ui(string caseId)
    {
        lock (Gate)
        {
            return Entries.TryGetValue(caseId, out var entry) ? entry.Ui : null;
        }
    }

    public static HmiCommandResult? Command(string caseId, JsonObject? command)
    {
        Func<JsonObject?, HmiCommandResult>? handler;
        lock (Gate)
        {
            handler = Entries.TryGetValue(caseId, out var entry) ? entry.Command : null;
        }

        return handler?.Invoke(command);
    }
}
