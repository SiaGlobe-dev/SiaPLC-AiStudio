/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SiaPLC.AiStudio.Widgets;

public sealed record PanelSaveResult(bool Ok, string Id, string Error);

/// <summary>Панели оператора: JSON-файлы в %LOCALAPPDATA%\SiaPLC-AiStudio\widgets\panels.</summary>
public sealed class PanelStore
{
    private static readonly Regex IdPattern = new("^[a-zA-Z0-9_-]{1,64}$", RegexOptions.Compiled);

    private readonly string _directory;
    private readonly string _activeFile;
    private readonly object _gate = new();

    public PanelStore(string directory)
    {
        _directory = directory;
        _activeFile = Path.Combine(directory, ".active");
        Directory.CreateDirectory(_directory);
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return Directory.Exists(_directory)
                    ? Directory.EnumerateFiles(_directory, "*.json").Count()
                    : 0;
            }
        }
    }

    public PanelSaveResult Save(JsonObject panel)
    {
        var id = panel["id"]?.GetValue<string>()?.Trim() ?? string.Empty;
        if (!IdPattern.IsMatch(id))
        {
            return new PanelSaveResult(false, id, "id: нужен [a-zA-Z0-9_-], до 64 символов");
        }

        if (panel["widgets"] is not JsonArray)
        {
            panel["widgets"] = new JsonArray();
        }

        lock (_gate)
        {
            var file = Path.Combine(_directory, id + ".json");
            var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            var created = now;
            if (File.Exists(file))
            {
                try
                {
                    var existing = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
                    var value = existing?["created"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        created = value;
                    }
                }
                catch
                {
                    // битый файл перезаписываем
                }
            }

            panel["id"] = id;
            panel["created"] = created;
            panel["updated"] = now;

            try
            {
                var json = panel.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(file, json, WidgetPaths.Utf8NoBom);
                return new PanelSaveResult(true, id, string.Empty);
            }
            catch (Exception ex)
            {
                return new PanelSaveResult(false, id, ex.Message);
            }
        }
    }

    public JsonObject? Get(string id)
    {
        if (!IdPattern.IsMatch(id))
        {
            return null;
        }

        lock (_gate)
        {
            var file = Path.Combine(_directory, id + ".json");
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                return JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            }
            catch
            {
                return null;
            }
        }
    }

    public JsonArray List()
    {
        var result = new JsonArray();
        lock (_gate)
        {
            if (!Directory.Exists(_directory))
            {
                return result;
            }

            var active = ReadActiveId();
            foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
            {
                try
                {
                    var panel = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
                    if (panel is null)
                    {
                        continue;
                    }

                    var id = panel["id"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(file);
                    var widgets = panel["widgets"] as JsonArray;
                    result.Add(new JsonObject
                    {
                        ["id"] = id,
                        ["title"] = panel["title"]?.GetValue<string>() ?? string.Empty,
                        ["widgets"] = widgets?.Count ?? 0,
                        ["updated"] = panel["updated"]?.GetValue<string>() ?? string.Empty,
                        ["active"] = id.Equals(active, StringComparison.OrdinalIgnoreCase)
                    });
                }
                catch
                {
                    // битый файл не показываем
                }
            }
        }

        return result;
    }

    public bool Delete(string id)
    {
        if (!IdPattern.IsMatch(id))
        {
            return false;
        }

        lock (_gate)
        {
            var file = Path.Combine(_directory, id + ".json");
            if (!File.Exists(file))
            {
                return false;
            }

            try
            {
                File.Delete(file);
                if (ReadActiveId().Equals(id, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.Delete(_activeFile);
                    }
                    catch
                    {
                        // активная панель уже удалена — не критично
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool Activate(string id)
    {
        if (!IdPattern.IsMatch(id))
        {
            return false;
        }

        lock (_gate)
        {
            if (!File.Exists(Path.Combine(_directory, id + ".json")))
            {
                return false;
            }

            try
            {
                File.WriteAllText(_activeFile, id, WidgetPaths.Utf8NoBom);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public JsonObject? Active()
    {
        var id = ActiveId();
        return id.Length == 0 ? null : Get(id);
    }

    public string ActiveId()
    {
        lock (_gate)
        {
            return ReadActiveId();
        }
    }

    private string ReadActiveId()
    {
        try
        {
            if (!File.Exists(_activeFile))
            {
                return string.Empty;
            }

            var id = File.ReadAllText(_activeFile).Trim();
            return IdPattern.IsMatch(id) ? id : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}

/// <summary>Живые значения тегов: HMI/плата пишет сюда, виджеты читают.</summary>
public sealed class RuntimeState
{
    private readonly object _gate = new();
    private readonly JsonObject _values = new();
    private long _version;
    private string _updated = string.Empty;

    public (long Version, string Updated, JsonObject Values) Snapshot()
    {
        lock (_gate)
        {
            return (_version, _updated, Clone(_values));
        }
    }

    public (long Version, string Updated, JsonObject Values) Set(JsonObject values)
    {
        lock (_gate)
        {
            foreach (var pair in values)
            {
                _values[pair.Key] = pair.Value?.DeepClone();
            }

            _version++;
            _updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            return (_version, _updated, Clone(_values));
        }
    }

    public (long Version, string Updated, JsonObject Values) Reset()
    {
        lock (_gate)
        {
            _values.Clear();
            _version++;
            _updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            return (_version, _updated, Clone(_values));
        }
    }

    private static JsonObject Clone(JsonObject source)
    {
        var clone = new JsonObject();
        foreach (var pair in source)
        {
            clone[pair.Key] = pair.Value?.DeepClone();
        }

        return clone;
    }
}

/// <summary>Журнал команд и событий: последние 300 записей, с монотонным id.</summary>
public sealed class EventLog
{
    private const int Capacity = 300;
    private readonly object _gate = new();
    private readonly List<JsonObject> _events = new();
    private long _nextId = 1;

    public long LastId
    {
        get
        {
            lock (_gate)
            {
                return _nextId - 1;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _events.Count;
            }
        }
    }

    public long Add(string kind, string widget, string name, JsonNode? payload)
    {
        lock (_gate)
        {
            var id = _nextId++;
            var item = new JsonObject
            {
                ["id"] = id,
                ["time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["kind"] = kind,
                ["widget"] = widget,
                ["name"] = name,
                ["payload"] = payload?.DeepClone()
            };
            _events.Add(item);
            if (_events.Count > Capacity)
            {
                _events.RemoveAt(0);
            }

            return id;
        }
    }

    public JsonArray Since(long since)
    {
        var result = new JsonArray();
        lock (_gate)
        {
            foreach (var item in _events)
            {
                var id = item["id"]?.GetValue<long>() ?? 0;
                if (id > since)
                {
                    result.Add(item.DeepClone());
                }
            }
        }

        return result;
    }
}

/// <summary>Локальные лицензии виджетов. Ключ не проверяется криптографически — это учёт.</summary>
public sealed class LicenseStore
{
    private readonly string _file;
    private readonly object _gate = new();
    private readonly JsonObject _items;

    public LicenseStore(string file)
    {
        _file = file;
        _items = Load();
    }

    public JsonObject All()
    {
        lock (_gate)
        {
            return Clone(_items);
        }
    }

    public void Set(string widget, string license, string key)
    {
        lock (_gate)
        {
            _items[widget] = new JsonObject
            {
                ["widget"] = widget,
                ["license"] = string.IsNullOrWhiteSpace(license) ? "free" : license,
                ["key"] = key,
                ["activated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            Save();
        }
    }

    public bool Delete(string widget)
    {
        lock (_gate)
        {
            var removed = _items.Remove(widget);
            if (removed)
            {
                Save();
            }

            return removed;
        }
    }

    private JsonObject Load()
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
            // битый файл — начинаем с пустого
        }

        return new JsonObject();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temp = _file + ".tmp";
        File.WriteAllText(
            temp,
            _items.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            }),
            WidgetPaths.Utf8NoBom);
        File.Move(temp, _file, overwrite: true);
    }

    private static JsonObject Clone(JsonObject source)
    {
        var clone = new JsonObject();
        foreach (var pair in source)
        {
            clone[pair.Key] = pair.Value?.DeepClone();
        }

        return clone;
    }
}
