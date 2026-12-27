using Assets_Editor;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Tibia.Protobuf.Appearances;

namespace Assets_editor;

public class LuaThings : IEnumerable<KeyValuePair<string, object>> {
    // interface implementation - pairs loop, class indexing
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public IEnumerator<KeyValuePair<string, object>> GetEnumerator() {
        yield return new KeyValuePair<string, object>("outfits", GetOutfits());
        yield return new KeyValuePair<string, object>("objects", GetObjects());
        yield return new KeyValuePair<string, object>("effects", GetEffects());
        yield return new KeyValuePair<string, object>("missiles", GetMissiles());
    }
    // end interface implementation

    private Appearance[][] originals = [];
    private readonly Dictionary<Appearance, Appearance> drafts = new(ReferenceEqualityComparer.Instance);

    internal void Begin(Appearances assets) {
        drafts.Clear();
        originals = [assets.Outfit.ToArray(), assets.Object.ToArray(), assets.Effect.ToArray(), assets.Missile.ToArray()];
    }

    internal Dictionary<Appearance, Appearance> Finish() {
        var changed = drafts.Where(pair => !pair.Key.Equals(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), (IEqualityComparer<Appearance>)ReferenceEqualityComparer.Instance);
        originals = [];
        drafts.Clear();
        return changed;
    }

    private Appearance DraftFor(Appearance item) {
        if (!drafts.TryGetValue(item, out var draft))
            drafts[item] = draft = item.Clone();
        return draft;
    }

    private List<Appearance> GetOutfits() => originals[0].Select(DraftFor).ToList();
    private List<Appearance> GetObjects() => originals[1].Select(DraftFor).ToList();
    private List<Appearance> GetEffects() => originals[2].Select(DraftFor).ToList();
    private List<Appearance> GetMissiles() => originals[3].Select(DraftFor).ToList();

    private DynValue Lua_getDynCollection(ScriptExecutionContext context, string type) {
        List<Appearance>? results = type switch {
            "outfits" => GetOutfits(),
            "objects" => GetObjects(),
            "effects" => GetEffects(),
            "missiles" => GetMissiles(),
            _ => [],
        };

        // Create a Lua table
        Table luaTable = new(context.GetScript());

        // Fill the table
        for (int i = 0; i < results.Count; i++) {
            luaTable[i + 1] = UserData.Create(results[i]); // Lua arrays are 1-based
        }

        return DynValue.NewTable(luaTable);
    }

    public DynValue Lua_getOutfits(ScriptExecutionContext context, CallbackArguments _) {
        return Lua_getDynCollection(context, "outfits");
    }

    public DynValue Lua_getItems(ScriptExecutionContext context, CallbackArguments _) {
        return Lua_getDynCollection(context, "objects");
    }

    public DynValue Lua_getEffects(ScriptExecutionContext context, CallbackArguments _) {
        return Lua_getDynCollection(context, "effects");
    }

    public DynValue Lua_getMissiles(ScriptExecutionContext context, CallbackArguments _) {
        return Lua_getDynCollection(context, "missiles");
    }

    public Appearance? FindById(string type, uint id) {
        if (string.IsNullOrEmpty(type)) return null;
        return type.ToLowerInvariant() switch {
            "outfit" => GetOutfits().FirstOrDefault(x => x.Id == id),
            "object" => GetObjects().FirstOrDefault(x => x.Id == id),
            "effect" => GetEffects().FirstOrDefault(x => x.Id == id),
            "missile" => GetMissiles().FirstOrDefault(x => x.Id == id),
            _ => null,
        };
    }

    public DynValue Lua_getOutfitById(ScriptExecutionContext _, CallbackArguments args) {
        if (args.Count < 1 || args[0].Type != DataType.Number)
            return DynValue.Nil;

        uint id = (uint)args[0].Number;
        var outfit = FindById("outfit", id);

        return outfit != null ? UserData.Create(outfit) : DynValue.Nil;
    }

    public DynValue Lua_getItemById(ScriptExecutionContext _, CallbackArguments args) {
        if (args.Count < 1 || args[0].Type != DataType.Number)
            return DynValue.Nil;

        uint id = (uint)args[0].Number;
        var item = FindById("object", id);

        return item != null ? UserData.Create(item) : DynValue.Nil;
    }

    public DynValue Lua_getEffectById(ScriptExecutionContext _, CallbackArguments args) {
        if (args.Count < 1 || args[0].Type != DataType.Number)
            return DynValue.Nil;

        uint id = (uint)args[0].Number;
        var effect = FindById("effect", id);

        return effect != null ? UserData.Create(effect) : DynValue.Nil;
    }

    public DynValue Lua_getMissileById(ScriptExecutionContext _, CallbackArguments args) {
        if (args.Count < 1 || args[0].Type != DataType.Number)
            return DynValue.Nil;

        uint id = (uint)args[0].Number;
        var missile = FindById("missile", id);

        return missile != null ? UserData.Create(missile) : DynValue.Nil;
    }
}

// 
class CancelDebugger : IDebugger {
    public CancellationToken CancellationToken { get; set; }

    public DebuggerCaps GetDebuggerCaps() => DebuggerCaps.CanDebugSourceCode;

    public void SetDebugService(DebugService debugService) { }
    public void SetSourceCode(SourceCode sourceCode) { }
    public void SetByteCode(string[] byteCode) { }
    public void SignalExecutionEnded() { }
    public List<DynamicExpression> GetWatchItems() => [];
    public void RefreshBreakpoints(IEnumerable<SourceRef> refs) { }
    public void Update(WatchType watchType, IEnumerable<WatchItem> items) { }

    public bool IsPauseRequested() => CancellationToken.IsCancellationRequested;

    public bool SignalRuntimeException(ScriptRuntimeException ex) => false;

    public DebuggerAction GetAction(int ip, SourceRef sourceref) {
        return new DebuggerAction {
            Action = DebuggerAction.ActionType.Run // just continue running
        };
    }
}
