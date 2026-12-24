/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SiaPLC.AiStudio.Cases;
using SiaPLC.AiStudio.Hardware;
using SiaPLC.AiStudio.Hmi;
using SiaPLC.AiStudio.Models;
using SiaPLC.AiStudio.Services;

namespace SiaPLC.AiStudio.Codegen;

/// <summary>
/// BlockComposer: статическая композиция паспортных C++-блоков по графу
/// hardware[] + logic[] + wires[]. HMI и API собираются автоматически.
/// </summary>
public sealed class BlockComposerProjectGenerator : IProjectCodegenProfile
{
    public const string ProfileKey = "block-composer";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public string Key => ProfileKey;

    public bool Matches(JsonNode? ir, PassportCatalog catalog) =>
        string.Equals(
            ir?["codegen"]?["profile"]?.GetValue<string>(),
            ProfileKey,
            StringComparison.OrdinalIgnoreCase);

    public GeneratedProject Generate(
        CaseRepository repository,
        IPassportCatalogService passports,
        string? outputDirectory = null)
    {
        var ir = repository.Ir
            ?? throw new InvalidOperationException("BlockComposer: нет project.ir.json");
        var blocks = ReadBlocks(ir, passports);
        ValidateResources(blocks);
        if (blocks.Count == 0)
        {
            throw new InvalidOperationException(
                "BlockComposer: в hardware[]/logic[] нет блоков с паспортным codegen-контрактом.");
        }

        // buildGate общий для всех профилей: ответы, IR и (новое) утверждённые
        // программы проекта. Без этого профиль считал любую сборку разрешённой.
        var gate = ReadBuildGate(repository);

        var directory = Path.GetFullPath(outputDirectory ?? Esp32ProjectGenerator.DefaultDirectory(repository.CaseId));
        if (Directory.Exists(directory))
        {
            CleanOutputDirectory(directory);
        }

        Directory.CreateDirectory(Path.Combine(directory, "src"));

        var generatedAt = DateTimeOffset.Now;
        var hmiDirectory = Path.Combine(directory, "hmi");
        Directory.CreateDirectory(hmiDirectory);

        // Оператор HMI — реальная модель проекта (пресеты/программы/настройки),
        // а не пустая заглушка: иначе HMI-таблицы на устройстве показывают
        // пустые пресеты/очередь, хотя данные есть в project.ir.json.
        var model = HmiProjectModel.FromCase(repository);
        var operatorJson = model.BuildOperatorJson().ToJsonString();
        File.WriteAllText(Path.Combine(hmiDirectory, "operator.json"), operatorJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var bundle = new HmiBundle(
            hmiDirectory,
            model,
            operatorJson,
            generatedAt,
            Array.Empty<HmiBundleFile>());
        var deviceHtml = Esp32ProjectGenerator.BuildDeviceHtml(repository, bundle, hmiDirectory);

        var hmiKeys = ReadHmiStateKeys(repository.SourceDirectory);
        var mainCpp = BuildMainCpp(repository, ir, blocks, hmiKeys, generatedAt);
        var platformio = BuildPlatformIo(repository, ir, blocks, generatedAt);
        var assetsHeader = Esp32ProjectGenerator.BuildAssetsHeader(deviceHtml, generatedAt);

        WriteUtf8(Path.Combine(directory, "src", "main.cpp"), mainCpp);
        WriteUtf8(Path.Combine(directory, "src", "hmi_assets.h"), assetsHeader);
        WriteUtf8(Path.Combine(directory, "platformio.ini"), platformio);
        WriteUtf8(Path.Combine(directory, "README.md"), BuildReadme(repository, blocks, gate, generatedAt));

        var files = CollectFiles(directory, "project.lock");
        var lockPath = Path.Combine(directory, "project.lock");
        WriteUtf8(lockPath, BuildLock(repository, blocks, gate, files, generatedAt));

        return new GeneratedProject(
            directory,
            Path.Combine(directory, "src", "main.cpp"),
            lockPath,
            files,
            gate.DeploymentAllowed,
            gate.Reasons,
            generatedAt,
            gate.TestOnly);
    }

    /// <summary>
    /// Тот же смысл, что у Esp32ProjectGenerator.ReadBuildGate: единственный
    /// источник разрешения — ручные утверждения человека (ответы/IR/программы),
    /// тестовый допуск ИИ — только для стенда.
    /// </summary>
    private static BuildGate ReadBuildGate(CaseRepository repository)
    {
        var human = UiApproval.Evaluate(repository);
        var test = TestApprovalService.Evaluate(repository, human);
        var testOnly = !human.Allowed && test.Allowed;
        var allowed = human.Allowed || testOnly;

        var reasons = new List<string>();
        if (!allowed)
        {
            reasons.AddRange(human.Reasons);
            reasons.AddRange(test.Reasons.Where(reason => !reasons.Contains(reason)));
        }

        return new BuildGate(allowed, allowed, reasons.Distinct().ToArray(), testOnly);
    }

    private static string BuildMainCpp(
        CaseRepository repository,
        JsonNode ir,
        IReadOnlyList<BlockDefinition> blocks,
        IReadOnlySet<string> hmiKeys,
        DateTimeOffset generatedAt)
    {
        var byId = blocks.ToDictionary(block => block.Id, StringComparer.Ordinal);
        var wires = ReadWires(ir, byId);
        var order = TopologicalOrder(blocks, wires);

        var includes = new HashSet<string>(StringComparer.Ordinal);
        var instances = new StringBuilder();
        var setup = new StringBuilder();
        var updates = new StringBuilder();
        var states = new StringBuilder();
        var commands = new StringBuilder();

        foreach (var block in blocks)
        {
            includes.Add(!string.IsNullOrWhiteSpace(block.InlineCode)
                ? block.InlineCode
                : Esp32ProjectGenerator.ReadTemplate(block.Snippet));
            // OrGate or1(); — это объявление функции (most vexing parse); для
            // блока без аргументов используем value-initialization {}.
            var constructor = block.Constructor == "()" ? "{}" : block.Constructor;
            instances.AppendLine($"    {block.ClassName} {block.Id}{constructor};");
            setup.AppendLine($"    {block.Id}.{block.Init}();");
        }

        foreach (var id in order)
        {
            var block = byId[id];
            foreach (var (input, port) in block.Inputs)
            {
                var expression = InputExpression(block, input, port, wires);
                updates.AppendLine($"    {block.Id}.{port.Method}({expression});");
            }
            updates.AppendLine($"    {block.Id}.{block.Update}(now);");

            foreach (var (key, type) in block.State)
            {
                var stateKey = $"{block.Id}_{key}";
                if (hmiKeys.Count > 0 && !hmiKeys.Contains(stateKey))
                {
                    continue;
                }
                states.AppendLine($"    values[\"{stateKey}\"] = {StateExpression(block.Id, key)};");
            }

            foreach (var (key, type) in block.Commands)
            {
                var action = $"{block.Id}_{key}";
                var method = CommandMethod(key);
                var argument = CommandArgument(type);
                commands.AppendLine($"    if (action == \"{action}\") {{ {block.Id}.{method}({argument}); }}");
            }
        }

        var network = NetworkStandard.Load()?.ForFirmware();
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ["@@PROJECT_TITLE@@"] = EscapeCpp(repository.Title),
            ["@@CASE_ID@@"] = EscapeCpp(repository.CaseId),
            ["@@BOARD_NAME@@"] = EscapeCpp(ModelBoard(ir)),
            ["@@BLOCK_INCLUDES@@"] = JoinStructDefinitions(ir) + string.Join(Environment.NewLine, includes),
            ["@@BLOCK_INSTANCES@@"] = instances.ToString().TrimEnd(),
            ["@@BLOCK_SETUP@@"] = setup.ToString().TrimEnd(),
            ["@@BLOCK_UPDATES@@"] = updates.ToString().TrimEnd(),
            ["@@DELAYED_WIRES@@"] = BuildDelayedDeclarations(wires, byId).TrimEnd(),
            ["@@DELAYED_SAMPLING@@"] = BuildDelayedSampling(wires).TrimEnd(),
            ["@@BLOCK_EVENTS@@"] = BuildBlockEvents(blocks).TrimEnd(),
            ["@@BENCH_RESET@@"] = BuildBenchReset(blocks).TrimEnd(),
            ["@@BENCH_COMMANDS@@"] = BuildBenchCommands(blocks).TrimEnd(),
            ["@@BENCH_SENSORS@@"] = BuildBenchSensors(blocks).TrimEnd(),
            ["@@BENCH_SAFE@@"] = BuildBenchSafe(blocks).TrimEnd(),
            ["@@BENCH_SENSOR_RESET@@"] = BuildBenchSensorReset(blocks).TrimEnd(),
            ["@@HMI_ALIASES@@"] = BuildHmiAliases(blocks, ReadProgramNames(ir)).TrimEnd(),
            ["@@BLOCK_STATES@@"] = states.ToString().TrimEnd(),
            ["@@BLOCK_COMMANDS@@"] = commands.ToString().TrimEnd(),
            ["@@WIFI_SSID@@"] = EscapeCpp(network?.Ssid ?? string.Empty),
            ["@@WIFI_PASSWORD@@"] = EscapeCpp(network?.Password ?? string.Empty),
            ["@@NVS_NAMESPACE@@"] = EscapeCpp(Text(ir?["codegen"], "nvsNamespace", "autoclave")),
            ["@@WIFI_AP_SSID@@"] = EscapeCpp("BlockPilot-01"),
            ["@@WIFI_AP_PASSWORD@@"] = EscapeCpp("blockpilot"),
        };

        var template = Esp32ProjectGenerator.ReadTemplate("block_composer_main.cpp.tpl");
        var result = Esp32ProjectGenerator.ApplyTemplate(template, replacements, "block_composer_main.cpp.tpl");
        if (result.Contains("@@", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("BlockComposer: в шаблоне main.cpp остался маркер.");
        }

        return result;
    }

    private static IReadOnlyList<string> TopologicalOrder(
        IReadOnlyList<BlockDefinition> blocks,
        IReadOnlyDictionary<string, WireSource> wires)
    {
        var byId = blocks.ToDictionary(block => block.Id, StringComparer.Ordinal);
        var indegree = blocks.ToDictionary(block => block.Id, _ => 0, StringComparer.Ordinal);
        var outgoing = blocks.ToDictionary(block => block.Id, _ => new List<string>(), StringComparer.Ordinal);

        foreach (var wire in wires.Values)
        {
            if (wire.Delayed)
            {
                // Разорванная связь: значение читается с задержкой на цикл,
                // в графе зависимостей этого ребра нет.
                continue;
            }

            if (!outgoing.TryGetValue(wire.BlockId, out var targets))
            {
                continue;
            }

            var target = wire.Target.Split('.', 2)[0];
            if (byId.ContainsKey(target))
            {
                targets.Add(target);
                indegree[target]++;
            }
        }

        var ready = new Queue<string>(blocks.Select(block => block.Id).Where(id => indegree[id] == 0));
        var order = new List<string>(blocks.Count);
        while (ready.Count > 0)
        {
            var id = ready.Dequeue();
            order.Add(id);
            foreach (var target in outgoing[id])
            {
                if (--indegree[target] == 0)
                {
                    ready.Enqueue(target);
                }
            }
        }

        if (order.Count != blocks.Count)
        {
            throw new InvalidOperationException(
                "BlockComposer: в графе wires[] обнаружен цикл — топологическая сортировка невозможна.");
        }

        return order;
    }

    private static string DelayedVariable(string target) =>
        "delayedVal_" + SanitizeIdentifier(target.Replace('.', '_'));

    /// <summary>
    /// Объявления статических переменных для delayed-проводов: значение
    /// источника прошлого цикла. Цикл «нагрев → имитатор → датчик» рвётся here.
    /// </summary>
    private static string BuildDelayedDeclarations(
        IReadOnlyDictionary<string, WireSource> wires,
        IReadOnlyDictionary<string, BlockDefinition> byId)
    {
        var code = new StringBuilder();
        foreach (var wire in wires.Values.Where(w => w.Delayed).OrderBy(w => w.Target, StringComparer.Ordinal))
        {
            var parts = wire.Target.Split('.', 2);
            var type = byId[parts[0]].Inputs[parts[1]].Type;
            var (cpp, init) = type switch
            {
                "bool" => ("bool", "false"),
                "real" => ("float", "0.0f"),
                _ => ("int", "0"),
            };
            code.AppendLine($"  static {cpp} {DelayedVariable(wire.Target)} = {init};");
        }
        return code.ToString();
    }

    /// <summary>Отбор отложенных значений в конце цикла: после всех блоков и событий.</summary>
    private static string BuildDelayedSampling(IReadOnlyDictionary<string, WireSource> wires)
    {
        var code = new StringBuilder();
        foreach (var wire in wires.Values.Where(w => w.Delayed).OrderBy(w => w.Target, StringComparer.Ordinal))
        {
            code.AppendLine($"  {DelayedVariable(wire.Target)} = {wire.BlockId}.{wire.Method}();");
        }
        return code.ToString();
    }

    private static string InputExpression(
        BlockDefinition block,
        string input,
        PortDefinition port,
        IReadOnlyDictionary<string, WireSource> wires)
    {
        if (wires.TryGetValue($"{block.Id}.{input}", out var source))
        {
            // Отложенная связь: значение возьмём из переменной прошлого цикла —
            // так разрывается петля «нагрев → имитатор → датчик».
            return source.Delayed ? DelayedVariable(source.Target) : $"{source.BlockId}.{source.Method}()";
        }

        if (!string.IsNullOrWhiteSpace(port.DefaultParam)
            && block.Parameters[port.DefaultParam] is JsonNode parameter)
        {
            return Literal(parameter, port.Type);
        }

        if (!string.IsNullOrWhiteSpace(port.Default))
        {
            return port.Default;
        }

        return port.Type switch
        {
            "bool" => "false",
            "string" => "\"\"",
            // Массивы передаются по ссылке; пустой массив — временный объект с count=0.
            "array_integer" => "IntArray()",
            "array_real" => "RealArray()",
            "array_string" => "StringArray()",
            "record" => "SiaRecord()",
            _ when port.Type.StartsWith("struct:", StringComparison.Ordinal) =>
                port.Type["struct:".Length..] + "()",
            _ => "0"
        };
    }

    private static bool IsCompositeType(string type) =>
        type.StartsWith("array_", StringComparison.Ordinal)
        || string.Equals(type, "record", StringComparison.Ordinal)
        || type.StartsWith("struct:", StringComparison.Ordinal);

    private static string Literal(JsonNode node, string type)
    {
        if (type == "bool")
        {
            return node.GetValue<bool>() ? "true" : "false";
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue<double>(out var number))
            {
                return number.ToString("0.###", CultureInfo.InvariantCulture);
            }
        }

        return node.ToJsonString();
    }

    private static IReadOnlySet<string> ReadHmiStateKeys(string sourceDirectory)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var panelPath = Path.Combine(sourceDirectory, "panel.json");
        if (!File.Exists(panelPath))
        {
            return keys;
        }

        try
        {
            if (JsonNode.Parse(File.ReadAllText(panelPath, Encoding.UTF8)) is not JsonNode panel)
            {
                return keys;
            }
            CollectBinds(panel, keys);
        }
        catch
        {
            // Панель проверит редактор интерфейса; здесь не роняем генерацию.
        }

        return keys;
    }

    private static void CollectBinds(JsonNode? node, ISet<string> keys)
    {
        if (node is JsonObject obj)
        {
            foreach (var (name, value) in obj)
            {
                if ((name == "bind" || name == "can") && value is JsonValue json
                    && json.TryGetValue<string>(out var text) && text.Length > 0)
                {
                    keys.Add(text);
                }
                CollectBinds(value, keys);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                CollectBinds(item, keys);
            }
        }
    }

    private static void ValidateResources(IReadOnlyList<BlockDefinition> blocks)
    {
        var pins = new Dictionary<int, string>();
        var addresses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var channels = new Dictionary<int, string>();
        foreach (var block in blocks)
        {
            var pin = Int(block.Parameters, "pin", -1);
            var isOneWire = block.ClassName == "Ds18b20";
            if (pin >= 0 && !isOneWire)
            {
                if (pins.TryGetValue(pin, out var owner))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: конфликт GPIO {pin}: «{owner}» и «{block.Id}».");
                }
                pins[pin] = block.Id;
            }

            var address = Text(block.Parameters, "address");
            if (address.Length > 0)
            {
                if (addresses.TryGetValue(address, out var owner))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: конфликт I2C-адреса {address}: «{owner}» и «{block.Id}».");
                }
                addresses[address] = block.Id;
            }

            if (block.ClassName is "PwmOut" or "ServoAxis")
            {
                var channel = Int(block.Parameters, "channel", 0);
                if (channels.TryGetValue(channel, out var owner))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: конфликт LEDC-канала {channel}: «{owner}» и «{block.Id}».");
                }
                channels[channel] = block.Id;
            }
        }
    }

    private static Dictionary<string, WireSource> ReadWires(
        JsonNode ir,
        IReadOnlyDictionary<string, BlockDefinition> blocks)
    {
        var wires = new Dictionary<string, WireSource>(StringComparer.Ordinal);
        if (ir["wires"] is not JsonArray list)
        {
            return wires;
        }

        foreach (var node in list.OfType<JsonObject>())
        {
            var from = Text(node, "from");
            var to = Text(node, "to");
            var source = SplitPort(from, "wires.from");
            var target = SplitPort(to, "wires.to");
            if (!blocks.TryGetValue(source.BlockId, out var sourceBlock))
            {
                throw new InvalidOperationException($"BlockComposer: провод {from} → {to}: нет блока «{source.BlockId}».");
            }
            if (!blocks.TryGetValue(target.BlockId, out var targetBlock))
            {
                throw new InvalidOperationException($"BlockComposer: провод {from} → {to}: нет блока «{target.BlockId}».");
            }
            if (!sourceBlock.Outputs.TryGetValue(source.Port, out var output))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: у блока «{source.BlockId}» нет выхода «{source.Port}».");
            }
            if (!targetBlock.Inputs.TryGetValue(target.Port, out var input))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: у блока «{target.BlockId}» нет входа «{target.Port}».");
            }

            // Массивы и записи нельзя смешивать с одиночными значениями и между
            // типами: wire integer -> array_integer/record скомпилировался бы в мусор.
            var sourceIsComposite = IsCompositeType(output.Type);
            var targetIsComposite = IsCompositeType(input.Type);
            if ((sourceIsComposite || targetIsComposite)
                && !string.Equals(output.Type, input.Type, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: провод {from} → {to}: тип «{output.Type}» не совместим с «{input.Type}» (массивы/записи не приводятся).");
            }

            var key = $"{target.BlockId}.{target.Port}";
            if (wires.ContainsKey(key))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: в вход «{key}» идёт больше одного источника (правило IR).");
            }

            // Провод с "delay": true разрывает цикл: приёмник читает значение
            // прошлого цикла loop(). Так замыкают контур «нагрев → датчик»
            // (имитатор теплового объекта), не ломая топологическую сортировку.
            var delayed = Bool(node, "delay", false);

            wires[key] = new WireSource(source.BlockId, output.Method, to, delayed);
        }

        return wires;
    }

    private static (string BlockId, string Port) SplitPort(string reference, string field)
    {
        var parts = reference.Split('.', 2);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
        {
            throw new InvalidOperationException(
                $"BlockComposer: {field} должен быть «блок.порт», получено «{reference}».");
        }

        return (parts[0], parts[1]);
    }

    private static string StateExpression(string id, string key) => key switch
    {
        "temperature" => $"{id}.temperature()",
        "on" => $"{id}.isOn()",
        "brightness" => $"{id}.brightness()",
        "color" => $"{id}.color()",
        _ => $"{id}.{key}()"
    };

    /// <summary>
    /// Человеческие события из логики: переходы булевых состояний (авария,
    /// датчик, нагрев, реле) и строковых статусов программы. Код вставляется
    /// в loop() после update(): журнал прошивки получает понятные записи.
    /// </summary>
    private static string BuildBlockEvents(IReadOnlyList<BlockDefinition> blocks)
    {
        var events = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block.PassportId.StartsWith("hmi.", StringComparison.Ordinal)
                || block.PassportId.StartsWith("struct:", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var (key, type) in block.State)
            {
                var variable = "event_" + SanitizeIdentifier(block.Id) + "_" + SanitizeIdentifier(key);
                if (type == "bool" && IsHumanBoolKey(key))
                {
                    var (onText, offText, onLevel, offLevel) = BoolEventText(key);
                    var expression = StateExpression(block.Id, key);
                    events.AppendLine("  {");
                    events.AppendLine($"    static bool {variable}Init = false;");
                    events.AppendLine($"    static bool {variable}Last = false;");
                    events.AppendLine($"    const bool {variable}Now = {expression};");
                    events.AppendLine($"    if (!{variable}Init) {{ {variable}Init = true; }}");
                    events.AppendLine($"    else if ({variable}Now != {variable}Last) {{");
                    events.AppendLine($"      firmwareLogAdd({variable}Now ? \"{onLevel}\" : \"{offLevel}\",");
                    events.AppendLine($"                     {variable}Now ? \"{block.Id}.{key}: {onText}\" : \"{block.Id}.{key}: {offText}\");");
                    events.AppendLine("    }");
                    events.AppendLine($"    {variable}Last = {variable}Now;");
                    events.AppendLine("  }");
                }
                else if (type == "string" && IsHumanStatusKey(key))
                {
                    var expression = StateExpression(block.Id, key);
                    var label = key switch
                    {
                        "status" => "статус",
                        "stage" => "этап",
                        "stageText" => "этап",
                        "state" => "состояние",
                        "mode" => "режим",
                        _ => key
                    };
                    events.AppendLine("  {");
                    events.AppendLine($"    static bool {variable}Init = false;");
                    events.AppendLine($"    static String {variable}Last;");
                    events.AppendLine($"    const String {variable}Now = {expression};");
                    events.AppendLine($"    if (!{variable}Init) {{ {variable}Init = true; }}");
                    events.AppendLine($"    else if ({variable}Now != {variable}Last) {{");
                    events.AppendLine($"      String {variable}Message = \"{block.Id}: {label}: \";");
                    events.AppendLine($"      {variable}Message += {variable}Now;");
                    events.AppendLine($"      firmwareLogAdd(\"info\", {variable}Message.c_str());");
                    events.AppendLine("    }");
                    events.AppendLine($"    {variable}Last = {variable}Now;");
                    events.AppendLine("  }");
                }
            }
        }

        return events.ToString();
    }

    private static bool IsHumanStatusKey(string key) =>
        key is "status" or "stage" or "stageText" or "state" or "mode";

    /// <summary>
    /// В журнал пишем только осмысленные булевы состояния, а не внутренние
    /// q/heat-выходы гейтов: иначе мини-журнал забивается строками вида andSafety.q.
    /// </summary>
    private static bool IsHumanBoolKey(string key) =>
        key is "fault" or "valid" or "heating" or "heat" or "purgeActive" or "purge"
            or "doorSafe" or "active" or "enabled" or "ready" or "relay" or "on";

    private static (string On, string Off, string OnLevel, string OffLevel) BoolEventText(string key) => key switch
    {
        "fault" => ("авария", "норма", "bad", "ok"),
        "valid" => ("норма", "нет сигнала", "ok", "bad"),
        "heating" or "heat" => ("нагрев вкл", "нагрев выкл", "warn", "info"),
        "purgeActive" or "purge" => ("продувка вкл", "продувка выкл", "warn", "info"),
        "doorSafe" => ("дверь безопасна", "дверь горячая", "ok", "warn"),
        "active" => ("активна", "не активна", "info", "info"),
        "enabled" => ("разрешено", "запрещено", "info", "info"),
        "ready" => ("готово", "не готово", "info", "info"),
        "relay" or "on" => ("вкл", "выкл", "info", "info"),
        _ => ("вкл", "выкл", "info", "info")
    };

    private static string SanitizeIdentifier(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(char.IsLetterOrDigit(character) ? character : '_');
        }
        return builder.ToString();
    }

    /// <summary>Метод стендовой подмены из codegen.bench паспорта (пусто, если контракта нет).</summary>
    private static string ReadBenchMethod(JsonObject codegen, string key) =>
        codegen["bench"] is JsonObject bench ? Text(bench, key) : string.Empty;

    /// <summary>Команды bench.temperature/bench.fault для блоков со стендовым контрактом.</summary>
    private static string BuildBenchCommands(IReadOnlyList<BlockDefinition> blocks)
    {
        var sensors = blocks
            .Where(block => block.BenchTemperatureMethod.Length > 0 || block.BenchFaultMethod.Length > 0)
            .ToArray();
        if (sensors.Length == 0)
        {
            return string.Empty;
        }

        var code = new StringBuilder();
        code.AppendLine("  if (action == \"bench.temperature\" || action == \"bench.fault\") {");
        code.AppendLine("    String benchSensor = doc[\"sensor\"] | \"\";");
        code.AppendLine("    if (benchMode) {");
        foreach (var block in sensors)
        {
            if (block.BenchTemperatureMethod.Length > 0)
            {
                code.AppendLine("      if (action == \"bench.temperature\" && benchSensor == \"" + block.Id + "\") {");
                code.AppendLine($"        {block.Id}.{block.BenchTemperatureMethod}(doc[\"value\"] | 0.0f);");
                code.AppendLine("      }");
            }
            if (block.BenchFaultMethod.Length > 0)
            {
                code.AppendLine("      if (action == \"bench.fault\" && benchSensor == \"" + block.Id + "\") {");
                code.AppendLine($"        {block.Id}.{block.BenchFaultMethod}(doc[\"enabled\"] | doc[\"fault\"] | false);");
                code.AppendLine("      }");
            }
        }
        code.AppendLine("    }");
        code.AppendLine("  }");
        return code.ToString();
    }

    /// <summary>
    /// Сброс стендовых подмен при входе в режим «Стенд»: датчик начинает с
    /// реального значения, а не с температуры/обрыва, выставленных в прошлый заход.
    /// Виртуальная температура «с нуля» — это блок logic.sim_thermal в схеме,
    /// а не скрытая подмена здесь.
    /// </summary>
    private static string BuildBenchSensorReset(IReadOnlyList<BlockDefinition> blocks)
    {
        var sensors = blocks.Where(block => block.BenchClearMethod.Length > 0).ToArray();
        if (sensors.Length == 0)
        {
            return string.Empty;
        }

        var code = new StringBuilder();
        foreach (var block in sensors)
        {
            code.AppendLine($"    {block.Id}.{block.BenchClearMethod}();");
            code.AppendLine($"    firmwareLogAdd(\"info\", \"Стенд: {block.Id} сброшен к реальному датчику\");");
        }
        return code.ToString();
    }

    /// <summary>Сброс стендовых подмен при выключении режима «Стенд».</summary>
    private static string BuildBenchReset(IReadOnlyList<BlockDefinition> blocks)
    {
        var sensors = blocks.Where(block => block.BenchClearMethod.Length > 0).ToArray();
        if (sensors.Length == 0)
        {
            return string.Empty;
        }

        var code = new StringBuilder();
        code.AppendLine("    if (!benchMode) {");
        foreach (var block in sensors)
        {
            code.AppendLine($"      {block.Id}.{block.BenchClearMethod}();");
        }
        code.AppendLine("    }");
        return code.ToString();
    }

    /// <summary>
    /// Безопасное состояние выходов при входе в стенд. Берём команду «выключить»
    /// из паспорта блока (set/power/brightness), а не пишем пин в LOW: у реле
    /// activeLow, и LOW включил бы ТЭН вместо отключения. Блоки без такой
    /// команды пропускаются — их выход просто перестаёт обновляться.
    /// </summary>
    private static string BuildBenchSafe(IReadOnlyList<BlockDefinition> blocks)
    {
        var code = new StringBuilder();
        foreach (var block in blocks)
        {
            // Безопасное состояние касается только выходов. Элементы ввода HMI
            // (web_switch) при входе в стенд остаются как есть: тумблер
            // виртуального контура — настройка схемы, а не клапан.
            if (block.PassportId.StartsWith("hmi.", StringComparison.Ordinal))
            {
                continue;
            }

            var line = block.Commands.Keys
                .Select(key => key switch
                {
                    "set" when block.Commands[key] == "bool" => $"{block.Id}.set(false);",
                    "power" when block.Commands[key] == "bool" => $"{block.Id}.setPower(false);",
                    "brightness" => $"{block.Id}.setBrightness(0);",
                    _ => string.Empty
                })
                .FirstOrDefault(text => text.Length > 0);
            if (line is not null)
            {
                code.AppendLine("    " + line);
            }
        }
        return code.ToString();
    }

    /// <summary>Состояние датчиков стенда для HMI-формы (id/value/fault).</summary>
    private static string BuildBenchSensors(IReadOnlyList<BlockDefinition> blocks)
    {
        var code = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block.BenchTemperatureMethod.Length == 0)
            {
                continue;
            }

            code.AppendLine("    {");
            code.AppendLine($"      JsonObject benchSensor = benchSensors.add<JsonObject>();");
            code.AppendLine($"      benchSensor[\"id\"] = \"{block.Id}\";");
            code.AppendLine($"      benchSensor[\"label\"] = \"{block.Id}\";");
            code.AppendLine($"      benchSensor[\"fault\"] = !{block.Id}.valid();");
            code.AppendLine($"      if ({block.Id}.valid()) {{ benchSensor[\"value\"] = {block.Id}.temperature(); }}");
            code.AppendLine($"      else {{ benchSensor[\"value\"] = nullptr; }}");
            code.AppendLine("    }");
        }
        return code.ToString();
    }

    /// <summary>
    /// HMI-алиасы: прошивка отдаёт те же имена, что HMI-симулятор редактора,
    /// иначе устройство показывает сырые true/false вместо «исправен/норма».
    /// </summary>
    /// <summary>Названия программ из IR (presets.items[].name): их показывает HMI.</summary>
    private static IReadOnlyList<string> ReadProgramNames(JsonNode ir)
    {
        var names = new List<string>();
        if (ir["presets"] is JsonObject presets && presets["items"] is JsonArray items)
        {
            foreach (var item in items.OfType<JsonObject>())
            {
                var name = Text(item, "name");
                names.Add(name.Length > 0 ? name : "Программа " + (names.Count + 1));
            }
        }
        return names;
    }

    private static string BuildHmiAliases(IReadOnlyList<BlockDefinition> blocks, IReadOnlyList<string> programNames)
    {
        var code = new StringBuilder();
        foreach (var block in blocks)
        {
            var id = block.Id;
            switch (block.PassportId)
            {
                case "sensor.ntc":
                    code.AppendLine($"  if ({id}.valid()) {{ values[\"temperature\"] = {id}.temperature(); }}");
                    code.AppendLine($"  else {{ values[\"temperature\"] = nullptr; }}");
                    code.AppendLine($"  values[\"temperatureTone\"] = {id}.valid() ? \"ok\" : \"bad\";");
                    code.AppendLine($"  values[\"temperatureStatus\"] = {id}.valid() ? \"норма\" : \"датчик\";");
                    code.AppendLine($"  values[\"sensorText\"] = {id}.valid() ? \"NTC исправен\" : \"NTC: обрыв\";");
                    code.AppendLine($"  values[\"sensorTone\"] = {id}.valid() ? \"ok\" : \"bad\";");
                    code.AppendLine($"  values[\"sensorStatus\"] = {id}.valid() ? \"исправен\" : \"обрыв\";");
                    break;
                case "logic.program":
                    code.AppendLine($"  values[\"target\"] = {id}.target();");
                    code.AppendLine($"  values[\"remaining\"] = {id}.remaining();");
                    code.AppendLine($"  values[\"progress\"] = {id}.progress();");
                    code.AppendLine($"  values[\"heating\"] = {id}.heating();");
                    code.AppendLine($"  values[\"heatingTone\"] = {id}.heating() ? \"warn\" : \"muted\";");
                    code.AppendLine($"  values[\"heatingStatus\"] = {id}.heating() ? \"включён\" : \"выключен\";");
                    code.AppendLine($"  String alias_{SanitizeIdentifier(id)}_stage = {id}.status();");
                    var stageVar = $"alias_{SanitizeIdentifier(id)}_stage";
                    code.AppendLine($"  if ({stageVar} == \"продувка\") {{ {stageVar} = \"Продувка\"; }}");
                    code.AppendLine($"  else if ({stageVar} == \"нагрев\") {{ {stageVar} = \"Нагрев\"; }}");
                    code.AppendLine($"  else if ({stageVar} == \"выдержка\") {{ {stageVar} = \"Стерилизация\"; }}");
                    code.AppendLine($"  else if ({stageVar} == \"ожидание\" || {stageVar} == \"сброс\") {{ {stageVar} = \"Ожидание\"; }}");
                    code.AppendLine($"  else if ({stageVar} == \"готово\") {{ {stageVar} = \"Готово\"; }}");
                    code.AppendLine($"  else if ({stageVar} == \"авария\") {{ {stageVar} = \"Авария\"; }}");
                    code.AppendLine($"  values[\"stageText\"] = {stageVar};");
                    code.AppendLine($"  values[\"stageStatus\"] = {id}.status() == \"ожидание\" || {id}.status() == \"сброс\" ? \"ожидание\" : ({id}.status() == \"готово\" ? \"готово\" : ({id}.status() == \"авария\" ? \"авария\" : \"выполняется\"));");
                    code.AppendLine(
                        $"  values[\"stageTone\"] = {id}.status() == \"готово\" ? \"ok\" : ({id}.status() == \"авария\" ? \"bad\" : ({id}.status() == \"ожидание\" || {id}.status() == \"сброс\" ? \"muted\" : \"warn\"));");
                    // Название выбранной программы для крупного заголовка панели:
                    // шаг процесса показывает отдельная лента, дублировать его незачем.
                    if (programNames.Count > 0)
                    {
                        code.AppendLine("  {");
                        code.AppendLine("    static const char* const siaProgramNames[] = { "
                            + string.Join(", ", programNames.Select(name => "\"" + EscapeCpp(name) + "\"")) + " };");
                        code.AppendLine($"    int siaPresetIndex = {id}.presetIndex();");
                        code.AppendLine($"    if (siaPresetIndex < 0 || siaPresetIndex >= {programNames.Count}) {{ siaPresetIndex = 0; }}");
                        code.AppendLine("    values[\"programName\"] = siaProgramNames[siaPresetIndex];");
                        code.AppendLine("  }");
                    }
                    break;
                case "logic.safety":
                    code.AppendLine($"  values[\"safetyText\"] = {id}.fault() ? \"авария\" : \"норма\";");
                    code.AppendLine($"  values[\"safetyTone\"] = {id}.fault() ? \"bad\" : \"ok\";");
                    code.AppendLine($"  values[\"safetyStatus\"] = {id}.fault() ? \"авария\" : \"норма\";");
                    break;
                case "actuator.relay":
                    code.AppendLine($"  values[\"relay\"] = {id}.isOn();");
                    code.AppendLine($"  values[\"relayTone\"] = {id}.isOn() ? \"warn\" : \"muted\";");
                    code.AppendLine($"  values[\"relayStatus\"] = {id}.isOn() ? \"вкл\" : \"выкл\";");
                    break;
            }
        }
        return code.ToString();
    }

    private static string CommandMethod(string key) => key switch
    {
        "power" => "setPower",
        "brightness" => "setBrightness",
        "color" => "setColor",
        "set" => "set",
        "toggle" => "toggle",
        "number" => "setNumber",
        _ => key
    };

    private static string CommandArgument(string type) => type switch
    {
        "bool" => "doc[\"value\"] | false",
        "int" or "integer" or "number" => "doc[\"value\"] | 0",
        "real" => "static_cast<float>(doc[\"value\"] | 0.0f)",
        "string" => "doc[\"value\"].as<String>()",
        _ => string.Empty
    };

    private static readonly Regex StructIdentifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    /// <summary>
    /// Читает именованные структуры проекта из IR (§structs) и проверяет имена/типы.
    /// Поля: bool/integer/real/string или struct:ДругаяСтруктура (вложенность).
    /// </summary>
    private static IReadOnlyList<StructDefinition> ReadStructDefinitions(JsonNode ir)
    {
        var result = new List<StructDefinition>();
        if (ir["structs"] is not JsonArray array)
        {
            return result;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in array.OfType<JsonObject>())
        {
            var name = Text(node, "name").Trim();
            if (!StructIdentifier.IsMatch(name))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: недопустимое имя структуры «{name}» (нужен C++-идентификатор).");
            }
            if (!names.Add(name))
            {
                throw new InvalidOperationException($"BlockComposer: структура «{name}» объявлена дважды.");
            }

            if (node["fields"] is not JsonArray fields || fields.Count == 0)
            {
                throw new InvalidOperationException($"BlockComposer: у структуры «{name}» нет полей.");
            }

            var fieldNames = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<StructField>();
            foreach (var fieldNode in fields.OfType<JsonObject>())
            {
                var fieldName = Text(fieldNode, "name").Trim();
                var fieldType = Text(fieldNode, "type").Trim();
                if (!StructIdentifier.IsMatch(fieldName))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: у структуры «{name}» недопустимое имя поля «{fieldName}».");
                }
                if (!fieldNames.Add(fieldName))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: у структуры «{name}» поле «{fieldName}» объявлено дважды.");
                }
                if (fieldType is not ("bool" or "integer" or "real" or "string")
                    && !fieldType.StartsWith("struct:", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"BlockComposer: у поля «{name}.{fieldName}» неизвестный тип «{fieldType}».");
                }
                list.Add(new StructField(fieldName, fieldType));
            }
            result.Add(new StructDefinition(name, list));
        }

        // Вложенные ссылки проверяем после чтения всех структур.
        var known = result.Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var definition in result)
        {
            foreach (var field in definition.Fields)
            {
                if (field.Type.StartsWith("struct:", StringComparison.Ordinal))
                {
                    var nested = field.Type["struct:".Length..];
                    if (!known.Contains(nested))
                    {
                        throw new InvalidOperationException(
                            $"BlockComposer: поле «{definition.Name}.{field.Name}» ссылается на неизвестную структуру «{nested}».");
                    }
                }
            }
        }

        return result;
    }

    private static string CppType(string type) => type switch
    {
        "bool" => "bool",
        "integer" => "int32_t",
        "real" => "float",
        "string" => "String",
        _ when type.StartsWith("struct:", StringComparison.Ordinal) => type["struct:".Length..],
        _ => throw new InvalidOperationException($"BlockComposer: неизвестный тип поля «{type}».")
    };

    private static string CppParameterType(string type) => type switch
    {
        "bool" => "bool",
        "integer" => "int",
        "real" => "float",
        "string" => "const String&",
        _ when type.StartsWith("struct:", StringComparison.Ordinal) => "const " + type["struct:".Length..] + "&",
        _ => throw new InvalidOperationException($"BlockComposer: неизвестный тип поля «{type}».")
    };

    private static string PascalCase(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    /// <summary>Порядок объявлений C++: вложенные структуры раньше внешних, циклы запрещены.</summary>
    private static IReadOnlyList<StructDefinition> OrderStructs(IReadOnlyList<StructDefinition> definitions)
    {
        var byName = definitions.ToDictionary(item => item.Name, StringComparer.Ordinal);
        var ordered = new List<StructDefinition>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);

        void Visit(StructDefinition definition)
        {
            if (visited.Contains(definition.Name))
            {
                return;
            }
            if (!active.Add(definition.Name))
            {
                throw new InvalidOperationException(
                    $"BlockComposer: цикл во вложенности структур через «{definition.Name}».");
            }
            foreach (var field in definition.Fields)
            {
                if (field.Type.StartsWith("struct:", StringComparison.Ordinal))
                {
                    Visit(byName[field.Type["struct:".Length..]]);
                }
            }
            active.Remove(definition.Name);
            visited.Add(definition.Name);
            ordered.Add(definition);
        }

        foreach (var definition in definitions)
        {
            Visit(definition);
        }
        return ordered;
    }

    private static string JoinStructDefinitions(JsonNode ir)
    {
        var ordered = OrderStructs(ReadStructDefinitions(ir));
        if (ordered.Count == 0)
        {
            return string.Empty;
        }
        var code = new StringBuilder();
        code.AppendLine("// Именованные структуры проекта (IR structs).");
        foreach (var definition in ordered)
        {
            code.AppendLine($"struct {definition.Name} {{");
            foreach (var field in definition.Fields)
            {
                code.AppendLine($"  {CppType(field.Type)} {field.Name}{{}};");
            }
            code.AppendLine("};");
        }

        // JSON-сериализация структур: нужна HMI-таблицам (массив структур -> JSON).
        code.AppendLine("String siaJsonEscape(const String& input) {");
        code.AppendLine("  String out = input;");
        code.AppendLine("  out.replace(\"\\\\\", \"\\\\\\\\\");");
        code.AppendLine("  out.replace(\"\\\"\", \"\\\\\\\"\");");
        code.AppendLine("  return out;");
        code.AppendLine("}");
        foreach (var definition in ordered)
        {
            code.AppendLine($"String siaJson(const {definition.Name}& value) {{");
            code.AppendLine("  String out = \"{\";");
            for (var index = 0; index < definition.Fields.Count; index++)
            {
                var field = definition.Fields[index];
                code.AppendLine($"  out += \"\\\"{field.Name}\\\":\";");
                code.AppendLine($"  out += {JsonValueExpression(field, "value." + field.Name)};");
                if (index + 1 < definition.Fields.Count)
                {
                    code.AppendLine("  out += \",\";");
                }
            }
            code.AppendLine("  out += \"}\";");
            code.AppendLine("  return out;");
            code.AppendLine("}");
        }
        return code.ToString();
    }

    private static string JsonValueExpression(StructField field, string access) => field.Type switch
    {
        "bool" => $"({access} ? \"true\" : \"false\")",
        "integer" => $"String({access})",
        "real" => $"String({access}, 3)",
        "string" => $"(\"\\\"\" + siaJsonEscape({access}) + \"\\\"\")",
        _ when field.Type.StartsWith("struct:", StringComparison.Ordinal) => $"siaJson({access})",
        _ => throw new InvalidOperationException($"BlockComposer: неизвестный тип поля «{field.Type}».")
    };

    /// <summary>
    /// Синтетические блоки для именованных структур: struct:Имя.make и struct:Имя.split.
    /// Движок сам генерирует C++-класс по полям из IR, паспорт не нужен.
    /// </summary>
    private static BlockDefinition BuildStructBlock(
        string id,
        string passportId,
        IReadOnlyList<StructDefinition> definitions,
        JsonObject parameters)
    {
        var rest = passportId["struct:".Length..];
        var dot = rest.LastIndexOf('.');
        if (dot <= 0 || dot >= rest.Length - 1)
        {
            throw new InvalidOperationException(
                $"BlockComposer: паспорт «{passportId}» должен быть struct:Имя.make или struct:Имя.split.");
        }

        var structName = rest[..dot];
        var mode = rest[(dot + 1)..].ToLowerInvariant();
        var definition = definitions.FirstOrDefault(item =>
            string.Equals(item.Name, structName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"BlockComposer: блок «{id}» ссылается на неизвестную структуру «{structName}».");

        var inputs = new Dictionary<string, PortDefinition>(StringComparer.Ordinal);
        var outputs = new Dictionary<string, PortDefinition>(StringComparer.Ordinal);
        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        var code = new StringBuilder();

        if (mode == "make")
        {
            code.AppendLine($"class {structName}MakeBlock {{");
            code.AppendLine(" public:");
            code.AppendLine("  void begin() {}");
            foreach (var field in definition.Fields)
            {
                inputs[field.Name] = new PortDefinition(
                    field.Type, "set" + PascalCase(field.Name), string.Empty, string.Empty);
                code.AppendLine(
                    $"  void set{PascalCase(field.Name)}({CppParameterType(field.Type)} value) {{ {field.Name}_ = value; }}");
            }
            code.AppendLine("  void update(uint32_t) {");
            foreach (var field in definition.Fields)
            {
                code.AppendLine($"    record_.{field.Name} = {field.Name}_;");
            }
            code.AppendLine("  }");
            code.AppendLine($"  const {structName}& record() const {{ return record_; }}");
            code.AppendLine(" private:");
            foreach (var field in definition.Fields)
            {
                code.AppendLine($"  {CppType(field.Type)} {field.Name}_{{}};");
            }
            code.AppendLine($"  {structName} record_{{}};");
            code.AppendLine("};");
            outputs["record"] = new PortDefinition("struct:" + structName, "record", string.Empty, string.Empty);
        }
        else if (mode == "split")
        {
            code.AppendLine($"class {structName}SplitBlock {{");
            code.AppendLine(" public:");
            code.AppendLine("  void begin() {}");
            code.AppendLine($"  void setRecord(const {structName}& value) {{ record_ = value; }}");
            code.AppendLine("  void update(uint32_t) {}");
            foreach (var field in definition.Fields)
            {
                outputs[field.Name] = new PortDefinition(
                    field.Type, field.Name, string.Empty, string.Empty);
                if (!IsCompositeType(field.Type))
                {
                    state[field.Name] = field.Type;
                }

                if (field.Type == "string")
                {
                    code.AppendLine($"  const String& {field.Name}() const {{ return record_.{field.Name}; }}");
                }
                else if (field.Type.StartsWith("struct:", StringComparison.Ordinal))
                {
                    code.AppendLine(
                        $"  const {field.Type["struct:".Length..]}& {field.Name}() const {{ return record_.{field.Name}; }}");
                }
                else
                {
                    code.AppendLine(
                        $"  {CppType(field.Type)} {field.Name}() const {{ return record_.{field.Name}; }}");
                }
            }
            code.AppendLine(" private:");
            code.AppendLine($"  {structName} record_{{}};");
            code.AppendLine("};");
            inputs["record"] = new PortDefinition(
                "struct:" + structName, "setRecord", structName + "()", string.Empty);
        }
        else if (mode == "table")
        {
            // Таблица из строк-структур: статический набор входов row0..rowN-1,
            // на выходе JSON (state), который рисует HMI-виджет hmi_table.
            var rowCount = Int(parameters, "rows", 4);
            if (rowCount < 1) { rowCount = 1; }
            if (rowCount > 8) { rowCount = 8; }

            code.AppendLine($"class {structName}TableBlock {{");
            code.AppendLine(" public:");
            code.AppendLine("  void begin() {}");
            for (var row = 0; row < rowCount; row++)
            {
                inputs["row" + row] = new PortDefinition(
                    "struct:" + structName, "setRow" + row, structName + "()", string.Empty);
                code.AppendLine(
                    $"  void setRow{row}(const {structName}& value) {{ rows_[{row}] = value; }}");
            }
            code.AppendLine("  void update(uint32_t) {");
            code.AppendLine("    String out = \"[\";");
            code.AppendLine($"    for (int index = 0; index < {rowCount}; ++index) {{");
            code.AppendLine("      if (index > 0) { out += \",\"; }");
            code.AppendLine($"      out += siaJson(rows_[index]);");
            code.AppendLine("    }");
            code.AppendLine("    out += \"]\";");
            code.AppendLine("    json_ = out;");
            code.AppendLine($"    count_ = {rowCount};");
            code.AppendLine("  }");
            code.AppendLine("  int count() const { return count_; }");
            code.AppendLine("  const String& json() const { return json_; }");
            code.AppendLine(" private:");
            code.AppendLine($"  {structName} rows_[{rowCount}];");
            code.AppendLine("  int count_ = 0;");
            code.AppendLine("  String json_;");
            code.AppendLine("};");
            outputs["count"] = new PortDefinition("integer", "count", string.Empty, string.Empty);
            outputs["json"] = new PortDefinition("string", "json", string.Empty, string.Empty);
            state["count"] = "integer";
            state["json"] = "string";
        }
        else
        {
            throw new InvalidOperationException(
                $"BlockComposer: неизвестный режим структуры «{mode}» (нужен make, split или table).");
        }

        return new BlockDefinition(
            id,
            passportId,
            structName + (mode == "make" ? "MakeBlock" : mode == "table" ? "TableBlock" : "SplitBlock"),
            string.Empty,
            "begin",
            "update",
            "()",
            inputs,
            outputs,
            new JsonObject(),
            state,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Array.Empty<string>(),
            code.ToString());
    }

    private static IReadOnlyList<BlockDefinition> ReadBlocks(JsonNode ir, IPassportCatalogService passports)
    {
        var result = new List<BlockDefinition>();
        var cache = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var structs = ReadStructDefinitions(ir);

        foreach (var group in new[] { ir["hardware"], ir["logic"] })
        {
            if (group is not JsonArray list)
            {
                continue;
            }

            foreach (var node in list.OfType<JsonObject>())
            {
                var id = Text(node, "id");
                var passportId = Text(node, "passport");
                if (id.Length == 0 || passportId.Length == 0)
                {
                    continue;
                }

                if (passportId.StartsWith("struct:", StringComparison.Ordinal))
                {
                    result.Add(BuildStructBlock(
                        id,
                        passportId,
                        structs,
                        node["parameters"] as JsonObject ?? new JsonObject()));
                    continue;
                }

                if (!cache.TryGetValue(passportId, out var passport))
                {
                    passport = FindPassport(passports, passportId) ?? new JsonObject();
                    cache[passportId] = passport;
                }

                if (passport["codegen"] is not JsonObject codegen)
                {
                    continue;
                }

                var className = Text(codegen, "class");
                var snippet = Text(codegen, "snippet");
                if (className.Length == 0 || snippet.Length == 0)
                {
                    continue;
                }

                var parameters = node["parameters"] as JsonObject ?? new JsonObject();
                result.Add(new BlockDefinition(
                    id,
                    passportId,
                    className,
                    snippet,
                    Text(codegen, "init", "begin"),
                    Text(codegen, "update", "update"),
                    BuildConstructor(codegen, passport, parameters),
                    ReadPorts(codegen["inputs"]),
                    ReadPorts(codegen["outputs"]),
                    parameters,
                    ReadMap(codegen["state"]),
                    ReadMap(codegen["commands"]),
                    ReadLibraries(codegen),
                    string.Empty,
                    ReadBenchMethod(codegen, "temperature"),
                    ReadBenchMethod(codegen, "fault"),
                    ReadBenchMethod(codegen, "clear")));
            }
        }

        return result;
    }

    private static string BuildConstructor(JsonObject codegen, JsonObject passport, JsonObject parameters)
    {
        var template = Text(codegen, "constructor", "()");
        if (template.Length == 0)
        {
            return "()";
        }

        return Regex.Replace(template, "@([A-Za-z0-9_]+)", match =>
        {
            var name = match.Groups[1].Value;
            var value = parameters[name] ?? passport["parameters"]?[name]?["default"];
            if (value is null)
            {
                throw new InvalidOperationException(
                    $"BlockComposer: в конструкторе блока «{Text(passport, "id")}» нет параметра «{name}».");
            }
            return ParameterLiteral(value);
        });
    }

    private static string ParameterLiteral(JsonNode value)
    {
        if (value is JsonValue json)
        {
            if (json.TryGetValue<bool>(out var flag))
            {
                return flag ? "true" : "false";
            }
            if (json.TryGetValue<double>(out var number))
            {
                return Inv(number);
            }
            if (json.TryGetValue<string>(out var text))
            {
                return "\"" + EscapeCpp(text) + "\"";
            }
        }

        return value.ToJsonString();
    }

    private static IReadOnlyList<string> ReadLibraries(JsonObject codegen)
    {
        if (codegen["libraries"] is not JsonArray libraries)
        {
            return Array.Empty<string>();
        }

        return libraries
            .Select(item => item?.GetValue<string>() ?? string.Empty)
            .Where(item => item.Length > 0)
            .ToArray();
    }

    private static Dictionary<string, PortDefinition> ReadPorts(JsonNode? node)
    {
        var ports = new Dictionary<string, PortDefinition>(StringComparer.Ordinal);
        if (node is not JsonObject obj)
        {
            return ports;
        }

        foreach (var (key, value) in obj)
        {
            if (value is not JsonObject port)
            {
                continue;
            }

            ports[key] = new PortDefinition(
                Text(port, "type", "bool"),
                Text(port, "method"),
                Text(port, "default"),
                Text(port, "defaultParam"));
        }

        return ports;
    }

    private static Dictionary<string, string> ReadMap(JsonNode? node)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is not JsonObject obj)
        {
            return map;
        }

        foreach (var (key, value) in obj)
        {
            map[key] = value is JsonValue ? value.GetValue<string>() : "action";
        }

        return map;
    }

    private static JsonObject? FindPassport(IPassportCatalogService passports, string id)
    {
        foreach (var root in new[] { passports.Directory, passports.ProjectDirectory })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var path in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is not JsonObject passport)
                    {
                        continue;
                    }

                    if (string.Equals(Text(passport, "id"), id, StringComparison.Ordinal))
                    {
                        return passport;
                    }
                }
                catch
                {
                    // Ошибку каталога покажет паспортный сервис, а не этот проход.
                }
            }
        }

        return null;
    }

    private static string BuildPlatformIo(
        CaseRepository repository,
        JsonNode ir,
        IReadOnlyList<BlockDefinition> blocks,
        DateTimeOffset generatedAt)
    {
        var board = ModelBoard(ir);
        var boardName = board.Contains("esp32-s3", StringComparison.OrdinalIgnoreCase)
            ? "esp32-s3-devkitc-1"
            : board;
        // Имя окружения — по плате: библиотеки общие для всех проектов на ней.
        var env = boardName;
        var libraries = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bblanchon/ArduinoJson@^7.0.4"
        };
        foreach (var block in blocks)
        {
            foreach (var library in block.Libraries)
            {
                libraries.Add(library);
            }
        }

        var template = Esp32ProjectGenerator.ReadTemplate("block_composer_platformio.ini.tpl");
        return Esp32ProjectGenerator.ApplyTemplate(template, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["@@GENERATED_AT@@"] = generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ["@@ENV_NAME@@"] = env,
            ["@@LIB_DEPS@@"] = Esp32ProjectGenerator.StandardLibDepsText(),
            ["@@BOARD@@"] = boardName,
            ["@@LIBDEPS_DIR@@"] = Esp32ProjectGenerator.SharedLibDepsDirectory(),
            ["@@LIBLIBS_DIR@@"] = Esp32ProjectGenerator.SharedLibsDirectory()
        }, "block_composer_platformio.ini.tpl");
    }

    private static string BuildReadme(
        CaseRepository repository,
        IReadOnlyList<BlockDefinition> blocks,
        BuildGate gate,
        DateTimeOffset generatedAt)
    {
        var status = gate.TestOnly ? "тест (допуск ИИ)" : gate.DeploymentAllowed ? "утверждено" : "черновик";
        var gateText = new StringBuilder();
        gateText.AppendLine("- buildGate: `" + status + "`");
        foreach (var reason in gate.Reasons)
        {
            gateText.AppendLine("- блокирует: " + reason);
        }

        return "# " + repository.Title + "\n\n" +
               "Сгенерировано BlockComposer " + generatedAt.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) + ".\n\n" +
               "Блоки:\n\n" +
               string.Join("\n", blocks.Select(b => "- `" + b.Id + "` → `" + b.PassportId + "` (" + b.ClassName + ")")) +
               "\n\n" + gateText +
               "\nСостояния и команды автоматически проброшены в `/api/state` и `/api/command`.\n";
    }

    private static string BuildLock(
        CaseRepository repository,
        IReadOnlyList<BlockDefinition> blocks,
        BuildGate gate,
        IReadOnlyList<GeneratedFile> files,
        DateTimeOffset generatedAt) =>
        new JsonObject
        {
            ["format"] = "siaplc/generated-project/1",
            ["profile"] = ProfileKey,
            ["caseId"] = repository.CaseId,
            ["project"] = repository.Title,
            ["generatedAt"] = generatedAt.ToString("O"),
            ["irSha256"] = IrHash.CanonicalHash(repository.SourceDirectory),
            ["irHashAlgorithm"] = IrHash.Algorithm,
            ["status"] = gate.TestOnly ? "test" : gate.DeploymentAllowed ? "approved" : "draft",
            ["buildGate"] = new JsonObject
            {
                ["allowed"] = gate.Allowed,
                ["deploymentAllowed"] = gate.DeploymentAllowed,
                ["testOnly"] = gate.TestOnly,
                ["reasons"] = new JsonArray(gate.Reasons.Select(reason => (JsonNode)reason).ToArray())
            },
            ["blocks"] = new JsonArray(blocks.Select(b => (JsonNode)new JsonObject
            {
                ["id"] = b.Id,
                ["passport"] = b.PassportId,
                ["class"] = b.ClassName
            }).ToArray()),
            ["files"] = new JsonArray(files.Select(f => (JsonNode)new JsonObject
            {
                ["path"] = f.RelativePath,
                ["bytes"] = f.Bytes,
                ["sha256"] = f.Sha256
            }).ToArray())
        }.ToJsonString(JsonOptions);

    /// <summary>Пересборка проекта не должна удалять .pio: иначе PlatformIO каждый раз собирает фреймворк заново.</summary>
    private static void CleanOutputDirectory(string directory)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (Path.GetFileName(entry).Equals(".pio", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    private static string ModelBoard(JsonNode ir) =>
        Text(ir?["board"], "name", Text(ir?["board"], "id", "ESP32-S3-DevKitC-1 N16R8"));

    private static IReadOnlyList<GeneratedFile> CollectFiles(string directory, params string[] exclude)
    {
        var result = new List<GeneratedFile>();
        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(directory, path).Replace('\\', '/');
            if (relative.StartsWith(".pio/", StringComparison.OrdinalIgnoreCase) ||
                exclude.Any(item => relative.Equals(item, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            result.Add(new GeneratedFile(relative, bytes.LongLength, Sha256(bytes)));
        }

        return result;
    }

    private static void WriteUtf8(string path, string text) =>
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string EscapeCpp(string text) =>
        text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");

    private static string Inv(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Text(JsonNode? node, string name, string fallback = "")
    {
        var value = node?[name];
        if (value is null)
        {
            return fallback;
        }

        try
        {
            return value.GetValue<string>();
        }
        catch
        {
            // Числовой параметр (например I2C-адрес 104) тоже должен читаться как текст:
            // раньше GetValue<string>() бросал исключение и валидация ресурсов падала.
            try
            {
                return value.ToJsonString().Trim('"');
            }
            catch
            {
                return fallback;
            }
        }
    }

    private static int Int(JsonNode? node, string name, int fallback) =>
        node?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : fallback;

    private static double Number(JsonNode? node, string name, double fallback) =>
        node?[name] is JsonValue value && value.TryGetValue<double>(out var number) ? number : fallback;

    private static bool Bool(JsonNode? node, string name, bool fallback) =>
        node?[name] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : fallback;

    /// <summary>Итог buildGate профиля: разрешена ли сборка/прошивка и почему нет.</summary>
    private sealed record BuildGate(bool Allowed, bool DeploymentAllowed, IReadOnlyList<string> Reasons, bool TestOnly);

    private sealed record WireSource(string BlockId, string Method, string Target, bool Delayed = false);    private sealed record PortDefinition(string Type, string Method, string Default, string DefaultParam);

    /// <summary>Поле именованной структуры проекта: имя + тип (bool/integer/real/string/struct:Имя).</summary>
    private sealed record StructField(string Name, string Type);

    /// <summary>Именованная структура из IR: порядок полей сохраняется.</summary>
    private sealed record StructDefinition(string Name, IReadOnlyList<StructField> Fields);

    private sealed record BlockDefinition(
        string Id,
        string PassportId,
        string ClassName,
        string Snippet,
        string Init,
        string Update,
        string Constructor,
        IReadOnlyDictionary<string, PortDefinition> Inputs,
        IReadOnlyDictionary<string, PortDefinition> Outputs,
        JsonObject Parameters,
        IReadOnlyDictionary<string, string> State,
        IReadOnlyDictionary<string, string> Commands,
        IReadOnlyList<string> Libraries,
        // Для блоков, которые движок синтезирует из IR (struct:Name.make/split):
        // исходник класса не лежит файлом, а приходит готовой строкой.
        string InlineCode = "",
        // Стендовый контракт паспорта (codegen.bench): методы подмены датчика.
        string BenchTemperatureMethod = "",
        string BenchFaultMethod = "",
        string BenchClearMethod = "");
}
