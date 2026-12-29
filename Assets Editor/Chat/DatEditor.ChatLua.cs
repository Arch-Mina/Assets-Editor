using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Google.Protobuf;
using MoonSharp.Interpreter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Tibia.Protobuf.Appearances;

namespace Assets_Editor;

public partial class DatEditor
{
    internal (string Review, Func<object> Apply) ChatLuaBatch(JObject args)
    {
        ValidateChatRevision(args);
        int category = ChatCategory(args);
        var group = GroupAt(category).Group;
        IEnumerable<Appearance> targets = group;
        if (args["ids"] != null)
        {
            if (args["ids"] is not JArray ids || ids.Any(id => id.Type != JTokenType.Integer))
                throw new ArgumentException("Expected an array of object IDs.");
            var selected = ids.Values<uint>().ToHashSet();
            targets = group.Where(obj => selected.Contains(obj.Id)).ToArray();
            if (targets.Count() != selected.Count) throw new ArgumentException("Unknown appearance in ids.");
        }

        var run = CompileChatLua(args);
        var changes = new Dictionary<Appearance, Appearance>(ReferenceEqualityComparer.Instance);
        var samples = new List<string>();
        var fields = new HashSet<string>();
        foreach (var original in targets)
        {
            var result = run(original);
            if (result.Type == JTokenType.Null) continue;
            if (result is not JObject patch)
                throw new ArgumentException($"#{original.Id}: return a patch table or nil.");
            foreach (var field in patch.Properties())
            {
                bool valid = field.Name switch
                {
                    "name" or "description" => field.Value.Type == JTokenType.String,
                    "flags" => field.Value is JObject,
                    "frameGroups" => field.Value is JArray,
                    _ => false
                };
                if (!valid) throw new ArgumentException($"#{original.Id}: invalid Lua edit field {field.Name}.");
            }
            var (updated, details) = BuildChatEdit(patch, category, original);
            if (original.Equals(updated)) continue;
            changes.Add(original, updated);
            foreach (var field in patch.Properties()) fields.Add(field.Name);
            if (samples.Count < 5)
            {
                string sample = $"#{original.Id} " + string.Join(" · ", details);
                samples.Add(sample.Length > 240 ? sample[..240] + "…" : sample);
            }
        }
        if (changes.Count == 0) throw new ArgumentException("Nothing changed.");
        string review = $"Lua · {ChatCategories[category]} · {changes.Count} changes\n" +
            string.Join(", ", fields) + "\n" + string.Join("\n", samples) + "\n\n" + args["code"];
        return (review, () =>
        {
            ValidateChatRevision(args);
            if (!ApplyScriptChanges(changes, "Asset Chat · Lua"))
                throw new InvalidOperationException("Could not apply Lua changes.");
            return new { applied = true, changed = changes.Count, revision = projectRevision };
        });
    }

    internal object ChatLua(JObject args)
    {
        var output = new StringBuilder();
        var result = CompileChatLua(args, output)(null);
        return new { output = output.ToString(), result };
    }

    private Func<Appearance?, JToken> CompileChatLua(JObject args, StringBuilder? output = null)
    {
        if (args["code"]?.Type != JTokenType.String || (string)args["code"] is not { Length: > 0 and <= 16000 } code)
            throw new ArgumentException("Supply up to 16000 characters of Lua.");

        var script = new Script(CoreModules.Preset_HardSandbox | CoreModules.String | CoreModules.Table |
            CoreModules.Math | CoreModules.Coroutine);
        var yield = script.Globals.Get("coroutine").Table.Get("yield");
        script.Globals["coroutine"] = DynValue.Nil;
        script.Options.DebugPrint = line =>
        {
            if (output == null) return;
            if (output.Length + line.Length >= 16000) throw new ScriptRuntimeException("Lua output too long.");
            output.Append(line).Append('\n');
        };
        script.Globals["editor"] = ToLuaValue(script, JObject.FromObject(ChatContext()));
        var things = new Table(script);
        script.Globals["g_things"] = things;
        int remaining = 1000000;
        DynValue Snapshot(Appearance obj, bool lookup)
        {
            string json = JsonFormatter.Default.Format(obj);
            if (lookup && (remaining -= json.Length) < 0)
                throw new ScriptRuntimeException("Lua appearance data limit exceeded.");
            // MoonSharp's JSON reader rejects negative offsets. Keep date-like names as strings.
            using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
            return ToLuaValue(script, JObject.Load(reader));
        }
        for (int i = 0; i < ChatCategories.Length; i++)
        {
            var group = GroupAt(i).Group;
            string name = "get" + char.ToUpperInvariant(ChatCategories[i][0]) + ChatCategories[i][1..];
            things[name + "s"] = DynValue.NewCallback((_, _) =>
            {
                remaining -= group.Count;
                if (remaining < 0) throw new ScriptRuntimeException("Lua appearance data limit exceeded.");
                var ids = new Table(script);
                foreach (var obj in group) ids.Append(DynValue.NewNumber(obj.Id));
                return DynValue.NewTable(ids);
            });
            things[name + "ById"] = DynValue.NewCallback((_, parameters) =>
            {
                double id = parameters.AsType(0, name + "ById", DataType.Number).Number;
                var obj = group.FirstOrDefault(x => x.Id == id);
                return obj == null ? DynValue.Nil : Snapshot(obj, lookup: true);
            });
        }
        try
        {
            // Keep the coroutine stack for the entire batch. Only the wrapper can yield.
            var chunk = script.LoadString(code);
            var wrapper = script.LoadString("local pause, apply = ...\n" +
                "target = pause()\nwhile true do target = pause(apply()) end");
            var execution = script.CreateCoroutine(wrapper).Coroutine;
            execution.AutoYieldCounter = 100000;
            execution.Resume(yield, chunk);
            return target =>
            {
                try
                {
                    var input = target == null ? DynValue.Nil : Snapshot(target, lookup: false);
                    var value = execution.Resume(input);
                    if (execution.State != CoroutineState.Suspended)
                        throw new ArgumentException("Lua instruction limit exceeded.");
                    int budget = 32000;
                    return LuaResult(value, 0, ref budget);
                }
                catch (InterpreterException ex)
                {
                    throw new ArgumentException(ex.DecoratedMessage ?? ex.Message);
                }
            };
        }
        catch (InterpreterException ex)
        {
            throw new ArgumentException(ex.DecoratedMessage ?? ex.Message);
        }
    }

    private static DynValue ToLuaValue(Script script, JToken token)
    {
        switch (token)
        {
            case JObject obj:
                var fields = new Table(script);
                foreach (var field in obj.Properties())
                    fields.Set(field.Name, ToLuaValue(script, field.Value));
                return DynValue.NewTable(fields);
            case JArray array:
                var items = new Table(script);
                foreach (var item in array)
                    items.Append(ToLuaValue(script, item));
                return DynValue.NewTable(items);
            default:
                return DynValue.FromObject(script, ((JValue)token).Value);
        }
    }

    private static JToken LuaResult(DynValue value, int depth, ref int budget)
    {
        if (depth > 24 || (budget -= 8) < 0) throw new ArgumentException("Lua result too large or recursive.");
        switch (value.Type)
        {
            case DataType.Void:
            case DataType.Nil: return JValue.CreateNull();
            case DataType.Boolean: return new JValue(value.Boolean);
            case DataType.Number when double.IsFinite(value.Number): return new JValue(value.Number);
            case DataType.String:
                if ((budget -= value.String.Length) < 0) throw new ArgumentException("Lua result too long.");
                return new JValue(value.String);
            case DataType.Table:
                var table = value.Table;
                if (table.Length > 0 && table.Pairs.All(p => p.Key.Type == DataType.Number &&
                    p.Key.Number >= 1 && p.Key.Number <= table.Length && p.Key.Number % 1 == 0))
                {
                    var array = new JArray();
                    for (int i = 1; i <= table.Length; i++)
                        array.Add(LuaResult(table.Get(i), depth + 1, ref budget));
                    return array;
                }
                var obj = new JObject();
                foreach (var pair in table.Pairs)
                {
                    if (pair.Key.Type != DataType.String || (budget -= pair.Key.String.Length) < 0)
                        throw new ArgumentException("Use string keys or a dense Lua array.");
                    obj.Add(pair.Key.String, LuaResult(pair.Value, depth + 1, ref budget));
                }
                return obj;
            default: throw new ArgumentException("Return a single JSON-compatible Lua value.");
        }
    }
}
