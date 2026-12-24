/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Inspector;

namespace SiaPLC.AiStudio.Inspector;

/// <summary>
/// История сканов и фиксов — JSON в %LOCALAPPDATA%\SiaWidgetInspector\.
/// План предполагал SQLite (Microsoft.Data.Sqlite), но пакета нет в офлайн-кэше
/// NuGet — поэтому история JSON-файлами с той же формой таблиц (scans, fixes).
/// </summary>
public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _file;

    public HistoryStore()
    {
        _file = Path.Combine(AppPaths.LocalDataRoot(), "history.json");
    }

    public void RecordScan(ScanJob job, string scanFolder)
    {
        try
        {
            var history = LoadDocument();
            if (history["scans"] is not JsonArray scans)
            {
                scans = new JsonArray();
                history["scans"] = scans;
            }

            var results = new JsonArray();
            foreach (var result in job.Results)
            {
                results.Add(new JsonObject
                {
                    ["widgetId"] = result.WidgetId,
                    ["scanId"] = result.ScanId,
                    ["at"] = result.At.ToString("yyyy-MM-dd HH:mm:ss"),
                    ["issues"] = result.Issues.Count,
                    ["high"] = CountSeverity(result, Severity.High),
                    ["medium"] = CountSeverity(result, Severity.Medium),
                    ["low"] = CountSeverity(result, Severity.Low)
                });
            }

            scans.Add(new JsonObject
            {
                ["id"] = job.Id,
                ["at"] = job.StartedAt.ToString("yyyy-MM-dd HH:mm:ss"),
                ["root"] = job.Root,
                ["state"] = job.State,
                ["widgets"] = job.Widgets,
                ["cells"] = job.TotalCells,
                ["folder"] = scanFolder,
                ["results"] = results
            });

            while (scans.Count > 100)
            {
                scans.RemoveAt(0);
            }

            WriteDocument(history);
        }
        catch (Exception ex)
        {
            Program.Log("история: " + ex.Message);
        }
    }

    public void RecordFix(string widgetId, string ruleId, string folder, string backupFile, bool applied)
    {
        try
        {
            var history = LoadDocument();
            if (history["fixes"] is not JsonArray fixes)
            {
                fixes = new JsonArray();
                history["fixes"] = fixes;
            }

            fixes.Add(new JsonObject
            {
                ["at"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["widgetId"] = widgetId,
                ["ruleId"] = ruleId,
                ["folder"] = folder,
                ["backup"] = backupFile,
                ["applied"] = applied
            });

            while (fixes.Count > 200)
            {
                fixes.RemoveAt(0);
            }

            WriteDocument(history);
        }
        catch (Exception ex)
        {
            Program.Log("история фиксов: " + ex.Message);
        }
    }

    public JsonArray RecentScans(int limit = 10)
    {
        try
        {
            return LoadDocument()["scans"] as JsonArray ?? new JsonArray();
        }
        catch
        {
            return new JsonArray();
        }
    }

    private JsonObject LoadDocument()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonNode.Parse(File.ReadAllText(_file)) as JsonObject ?? new JsonObject();
            }
        }
        catch
        {
            // битый файл истории — начнём заново
        }

        return new JsonObject();
    }

    private void WriteDocument(JsonObject document)
    {
        var folder = Path.GetDirectoryName(_file);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temp = _file + ".tmp";
        File.WriteAllText(temp, document.ToJsonString(JsonOptions));
        File.Move(temp, _file, overwrite: true);
    }

    private static int CountSeverity(ScanResult result, Severity severity)
    {
        var count = 0;
        foreach (var issue in result.Issues)
        {
            if (issue.Severity == severity)
            {
                count++;
            }
        }

        return count;
    }
}
