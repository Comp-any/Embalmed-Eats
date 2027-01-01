using System;
using System.Collections.Generic;
using System.Linq;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Interop;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace TestHarness;

/// <summary>
/// Tests in Lua, for what needs loops, sums and choices (docs/test-mod.md): test("name", function() ... end). What a test gets from the game it uses as in C#: press.Consumer.Network, press:Status().
/// A test sleeps in wait_until and nowhere else. MoonSharp runs them: it reaches the game's things by itself, and how fast it is doesn't matter here.
/// </summary>
public static class LuaTests
{
    /// <summary>Steps a test may take between two waits, so that a loop without an end doesn't hold the server for ever.</summary>
    const int MostInAGo = 2_000_000;
    static bool ready;

    static void Prepare()
    {
        if (ready) return;
        ready = true;
        UserData.RegistrationPolicy = InteropRegistrationPolicy.Automatic;
        // Numbers and words go over by themselves. What Lua has no kind for is handed on as the game's own thing
        Script.GlobalOptions.CustomConverters.SetScriptToClrCustomConversion(DataType.String, typeof(AssetLocation), v => new AssetLocation(v.String));
    }

    public static List<FileTest> Read(Ctx c, string file, string text)
    {
        Prepare();
        var tests = new List<FileTest>();
        Names(c, file, text, out _, out List<(string name, bool big)> found);
        if (found.Count == 0) throw new FormatException("no test(\"name\", function() ... end) in it");
        foreach (var (name, big) in found)
            tests.Add(new FileTest(name, big, (ctx, at) => new Story(ctx, name, at, s => Run(ctx, s, file, text, name)).Start()));
        return tests;
    }

    /// <summary>Loads a file afresh: each test has a world of names to itself, and none finds what another left.</summary>
    static Script Names(Ctx c, string file, string text, out Dictionary<string, Closure> bodies, out List<(string, bool)> found)
    {
        var its = new Dictionary<string, Closure>();
        var order = new List<(string, bool)>();
        var lua = new Script(CoreModules.Preset_HardSandbox | CoreModules.ErrorHandling | CoreModules.Metatables);
        void Add(string name, Closure body, bool big)
        {
            if (string.IsNullOrEmpty(name) || body == null) throw new ScriptRuntimeException("test(\"name\", function() ... end)");
            if (!its.TryAdd(name, body)) throw new ScriptRuntimeException($"two tests are called \"{name}\"");
            order.Add((name, big));
        }
        lua.Globals["test"] = (Action<string, Closure>)((n, f) => Add(n, f, false));
        lua.Globals["big_test"] = (Action<string, Closure>)((n, f) => Add(n, f, true));
        try
        {
            Coroutine top = lua.CreateCoroutine(lua.LoadString(text, null, file)).Coroutine;
            top.AutoYieldCounter = MostInAGo;
            top.Resume();
            if (top.State != CoroutineState.Dead) throw new FormatException("the file doesn't come to its end outside its tests: a loop without an end?");
        }
        catch (InterpreterException e) { throw new FormatException(e.DecoratedMessage ?? e.Message); }
        (bodies, found) = (its, order);
        return lua;
    }

    static IEnumerable<Wait> Run(Ctx c, Story story, string file, string text, string name)
    {
        Script lua = Names(c, file, text, out var bodies, out _);
        lua.Globals["test"] = lua.Globals["big_test"] = DynValue.NewCallback((_, _) => throw new ScriptRuntimeException("a test can't be made inside a test: it would never run"));
        BlockPos at = story.At;
        object Plain(DynValue v) => v.Type == DataType.Table && v.Table.Length == 3 ? v.Table.Values.Select(x => (object)x.Number).ToList() : v.ToObject();
        object Fit(object v, Type t) => Reach.Fit(c, at, v, t);
        DynValue Give(object o) => o is Type t ? UserData.CreateStatic(t) : DynValue.FromObject(lua, o);

        lua.Globals["c"] = c;
        lua.Globals["world"] = c.World;
        lua.Globals["at"] = at;
        lua.Globals["pos"] = (System.Func<int, int, int, BlockPos>)((x, y, z) => at.AddCopy(x, y, z));
        lua.Globals["place"] = (System.Func<string, int, int, int, DynValue>)((code, x, y, z) =>
        {
            BlockPos p = at.AddCopy(x, y, z);
            c.Place(Reach.BlockOf(c, code), p);
            return Give((object)c.Ba.GetBlockEntity(p) ?? c.Ba.GetBlock(p));
        });
        lua.Globals["block"] = (System.Func<BlockPos, DynValue>)(p => Give(c.Ba.GetBlock(p)));
        lua.Globals["entity"] = (System.Func<BlockPos, DynValue>)(p => Give(c.Ba.GetBlockEntity(p)));
        lua.Globals["stack"] = (System.Func<string, int?, ItemStack>)((code, n) => Reach.StackOf(c, code, n ?? 1));
        lua.Globals["class"] = (System.Func<string, DynValue>)(n => Give(Reach.TypeNamed(n)));
        // what isn't public, and what Lua can't hand over by itself
        lua.Globals["get"] = (System.Func<object, string, DynValue>)((o, path) => Give(Reach.Get(o, Reach.Pieces(path))));
        lua.Globals["set"] = (Action<object, string, DynValue>)((o, path, v) => Reach.Set(o, Reach.Pieces(path), Plain(v), Fit));
        lua.Globals["call"] = DynValue.NewCallback((_, a) =>
            Give(Reach.Call(a[0].ToObject(), Reach.Pieces(a.AsType(1, "call", DataType.String).String), Enumerable.Range(2, Math.Max(0, a.Count - 2)).Select(i => Plain(a[i])).ToArray(), Fit)));
        lua.Globals["show"] = (System.Func<object, string>)Reach.Show;
        lua.Globals["code"] = (System.Func<object, string>)(o => o is ItemStack s ? s.Collectible?.Code?.ToString() : o is ItemSlot { } slot ? slot.Itemstack?.Collectible?.Code?.ToString() : (o as RegistryObject)?.Code?.ToString());
        lua.Globals["note"] = (Action<object>)(o => c.Note(o?.ToString() ?? "nil"));
        lua.Globals["land"] = (System.Func<BlockPos, string>)c.Land;
        lua.Globals["check"] = (Action<string, DynValue, DynValue>)((say, ok, now) => story.Check(say, ok.CastToBool(), now.IsNil() ? "it is " + Reach.Show(ok.ToObject()) : now.CastToString() ?? Reach.Show(now.ToObject())));
        // (what a wait asks runs apart from the test, and needs the same guard against a loop without an end)
        // One coroutine for all the asking of a test: each costs 2 MB, and with a new one for every look a few hundred tests side by side choke the server.
        Coroutine asker = null;
        bool asking = false;
        DynValue Ask(Closure f)
        {
            asking = true;
            try
            {
                DynValue given;
                if (asker == null)
                {
                    asker = lua.CreateCoroutine(lua.DoString("return function(back, f) while true do f = back(f()) end end")).Coroutine;
                    asker.AutoYieldCounter = MostInAGo;
                    given = asker.Resume(DynValue.NewCallback((_, a) => DynValue.NewYieldReq(a.GetArray())), DynValue.NewClosure(f));
                }
                else given = asker.Resume(DynValue.NewClosure(f));
                return asker.State != CoroutineState.ForceSuspended ? given : throw new FormatException("what a wait asks goes on and on: a loop without an end?");
            }
            finally
            {
                asking = false;
                if (asker?.State != CoroutineState.Suspended) asker = null;
            }
        }
        Wait next = null;
        DynValue Sleep(CallbackArguments a, bool holds)
        {
            string what = holds ? "stays" : "wait_until";
            if (asking) throw new ScriptRuntimeException("no wait inside what a wait asks");
            string say = a.AsType(0, what, DataType.String).String;
            double seconds = a.AsType(1, what, DataType.Number).Number;
            Closure ask = a.AsType(2, what, DataType.Function).Function;
            DynValue now = a.Count > 3 ? a[3] : DynValue.Nil;
            DynValue last = DynValue.Nil;
            next = new Wait(say, seconds, () => (last = Ask(ask).ToScalar()).CastToBool(), () => now.Type == DataType.Function ? Ask(now.Function).ToPrintString() : Reach.Show(last.ToObject()), holds);
            return DynValue.NewYieldReq(Array.Empty<DynValue>());
        }
        lua.Globals["wait_until"] = DynValue.NewCallback((_, a) => Sleep(a, false));
        lua.Globals["stays"] = DynValue.NewCallback((_, a) => Sleep(a, true));

        Coroutine body = lua.CreateCoroutine(bodies[name]).Coroutine;
        body.AutoYieldCounter = MostInAGo;
        story.Where = () =>
        {
            var line = body.State == CoroutineState.Dead ? null : body.GetStackTrace(0)?.Select(f => f.Location).FirstOrDefault(l => l != null && !l.IsClrLocation);
            return line == null ? file : file + ", line " + line.FromLine;
        };
        while (body.State != CoroutineState.Dead)
        {
            next = null;
            body.Resume();
            if (body.State == CoroutineState.ForceSuspended) throw new FormatException("the test goes on and on without a wait_until: a loop without an end?");
            if (next != null) yield return next;
            else if (body.State != CoroutineState.Dead) throw new FormatException("a test stops in wait_until and stays, and nowhere else");
        }
    }
}
