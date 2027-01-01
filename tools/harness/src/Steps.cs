using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace TestHarness;

/// <summary>
/// Tests written as steps in a .json file (docs/test-mod.md has them all). Before anything is built every name in them is looked up, so a block, class or function that isn't there fails at once.
/// </summary>
public static class StepTests
{
    static readonly string[] Kinds = { "place", "call", "set", "let", "check", "until", "stays", "note" };
    static readonly string[] Compares = { "equals", "not", "above", "below", "atLeast", "atMost", "contains", "is" };
    static readonly Dictionary<string, string[]> May = new()
    {
        ["place"] = new[] { "at", "as" }, ["call"] = new[] { "with", "as" }, ["set"] = new[] { "to" }, ["let"] = new[] { "as" }, ["note"] = Array.Empty<string>(),
        ["check"] = Compares.Concat(new[] { "say", "with" }).ToArray(), ["until"] = Compares.Concat(new[] { "say", "with", "within" }).ToArray(), ["stays"] = Compares.Concat(new[] { "say", "with", "for" }).ToArray()
    };

    public static List<FileTest> Read(Ctx c, string file, string text)
    {
        JToken all = JToken.Parse(text, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        var tests = new List<FileTest>();
        foreach (JToken one in all is JArray a ? a : new JArray(all))
        {
            if (one is not JObject o || (string)o["name"] is not { Length: > 0 } name || o["steps"] is not JArray { Count: > 0 } steps) throw new FormatException("a test is { \"name\": ..., \"steps\": [ ... ] }");
            if (o.Properties().FirstOrDefault(p => p.Name is not ("name" or "steps" or "big" or "why")) is { } odd) throw new FormatException($"{name}: a test has no \"{odd.Name}\"");
            new Names(c).Look(name, steps);
            tests.Add(new FileTest(name, (bool?)o["big"] ?? false, (ctx, at) =>
            {
                new Story(ctx, name, at, s => new Names(ctx, at).Run(s, steps)).Start();
            }));
        }
        if (tests.Count == 0) throw new FormatException("no test in it");
        return tests;
    }

    /// <summary>What the names in a test stand for: what it placed or kept, and "c", "world", "at".</summary>
    internal sealed class Names
    {
        readonly Ctx c;
        readonly BlockPos at;
        readonly Dictionary<string, (Type type, System.Func<object> get)> known = new();

        public Names(Ctx c, BlockPos at = null)
        {
            (this.c, this.at) = (c, at);
            known["c"] = (c.GetType(), () => c);
            known["world"] = (typeof(IWorldAccessor), () => c.World);
            known["at"] = (typeof(BlockPos), () => at);
        }

        (Type type, System.Func<object> get, List<object> rest) Root(string path)
        {
            List<object> pieces = Reach.Pieces(path);
            if (pieces[0] is string first && known.TryGetValue(first, out var its)) return (its.type, its.get, pieces.Skip(1).ToList());
            // a class, with or without its namespace in front
            string name = "";
            for (int i = 0; i < pieces.Count && pieces[i] is string word; i++)
            {
                name += (i > 0 ? "." : "") + word;
                try { Type t = Reach.TypeNamed(name); return (t, () => t, pieces.Skip(i + 1).ToList()); }
                catch (FormatException e) when (!e.Message.StartsWith("more")) { }
            }
            throw new FormatException($"\"{path}\": {pieces[0]} is neither something this test placed or kept ({string.Join(", ", known.Keys)}) nor a class");
        }

        object Value(JToken t)
        {
            switch (t)
            {
                case JValue v when v.Type == JTokenType.String && ((string)v).StartsWith('$'): var (_, get, rest) = Root(((string)v)[1..]); return Reach.Get(get(), rest);
                case JValue v: return v.Type == JTokenType.Integer ? (object)(long)v : v.Value;
                case JArray a: return a.Select(Value).ToList();
                case JObject o when o["stack"] != null: return Reach.StackOf(c, (string)o["stack"], (int?)o["size"] ?? 1);
                default: throw new FormatException($"{t.ToString(Newtonsoft.Json.Formatting.None)} is no value: a word, a number, [x, y, z], {{ \"stack\": code, \"size\": n }} or \"$name.path\"");
            }
        }
        object Fit(object v, Type t) => Reach.Fit(c, at, v, t);

        // ------------------------------------------------------------------------ before it runs

        public void Look(string test, JArray steps)
        {
            int n = 0;
            foreach (JToken step in steps)
            {
                n++;
                try { LookAt(step as JObject ?? throw new FormatException("a step is { ... }")); }
                catch (Exception e) when (e is FormatException or InvalidCastException or ArgumentException) { throw new FormatException($"{test}, step {n}: {e.Message}"); }
            }
        }

        static string KindOf(JObject s)
        {
            var kinds = s.Properties().Select(p => p.Name).Where(Kinds.Contains).ToList();
            if (kinds.Count != 1) throw new FormatException($"a step has one of: {string.Join(", ", Kinds)}");
            return kinds[0];
        }

        void LookAt(JObject s)
        {
            string kind = KindOf(s), what = (string)s[kind];
            if (s.Properties().FirstOrDefault(p => p.Name != kind && !May[kind].Contains(p.Name)) is { } odd) throw new FormatException($"\"{kind}\" has no \"{odd.Name}\"; it may have {string.Join(", ", May[kind])}");
            if (s["with"] is not (null or JArray)) throw new FormatException("\"with\" is a list of values: [ ... ]");
            foreach (JProperty p in s.Properties().Where(p => p.Name is not ("say" or "note"))) foreach (JToken v in p.Value is JContainer box ? box.DescendantsAndSelf() : new[] { p.Value })
            {
                if (v is JValue { Type: JTokenType.String } word && ((string)word).StartsWith('$')) Right(((string)word)[1..], -1, out _);
                if (v is JObject { } o && o["stack"] != null) Reach.StackOf(c, (string)o["stack"], 1);
            }
            Type ends = null;
            switch (kind)
            {
                case "note": return;
                case "place":
                    Block block = Reach.BlockOf(c, what);
                    if (s["at"] is not JArray { Count: 3 } spot || spot.Any(x => x.Type != JTokenType.Integer)) throw new FormatException("\"place\" has \"at\": [x, y, z], counted from the test's own place");
                    if (spot.Any(x => (int)x is < -32 or > 32)) throw new FormatException("\"at\" is too far from the test's own place");
                    ends = block.EntityClass != null ? c.Sapi.ClassRegistry.GetBlockEntity(block.EntityClass) : block.GetType();
                    break;
                case "call": Right(what, (s["with"] as JArray)?.Count ?? 0, out ends); break;
                case "set": if (s["to"] == null) throw new FormatException("\"set\" has \"to\""); Right(what, -1, out _); break;
                case "let": if (s["as"] == null) throw new FormatException("\"let\" has \"as\""); Right(what, -1, out ends); break;
                default:
                    // "press.Status()" is asked each time it is looked at, with the values in "with"
                    if (what?.EndsWith("()") == true) Right(what[..^2], (s["with"] as JArray)?.Count ?? 0, out _);
                    else if (s["with"] != null) throw new FormatException($"\"with\" goes with a function: \"{what}()\"");
                    else Right(what, -1, out _);
                    if (s.Properties().Count(p => Compares.Contains(p.Name)) > 1) throw new FormatException("one comparison in a step");
                    string limit = kind == "until" ? "within" : kind == "stays" ? "for" : null;
                    if (limit != null && ((double?)s[limit] is not { } sec || sec <= 0 || sec > Story.LongestWait)) throw new FormatException($"\"{kind}\" has \"{limit}\": seconds, {Story.LongestWait} at most");
                    break;
            }
            if ((string)s["as"] is { } name)
            {
                if (name.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_') || name is "c" or "world" or "at") throw new FormatException($"\"{name}\" can't be a name");
                known[name] = (ends, () => null);
            }
        }
        void Right(string path, int calls, out Type ends)
        {
            var (type, _, rest) = Root(path ?? throw new FormatException("a name is missing"));
            ends = type;
            if (calls >= 0 && rest.Count == 0) throw new FormatException($"\"{path}\" says what, and not what to call");
            if (type != null && Reach.Wrong(type, rest, calls, out ends) is { } wrong) throw new FormatException($"\"{path}\": {wrong}");
        }

        // ------------------------------------------------------------------------ while it runs

        public IEnumerable<Wait> Run(Story story, JArray steps)
        {
            int n = 0;
            string where = "";
            story.Where = () => where;
            foreach (JObject s in steps.Cast<JObject>())
            {
                string kind = KindOf(s), what = (string)s[kind], name = (string)s["as"];
                where = $"step {++n}, {kind} {what}";
                switch (kind)
                {
                    case "note": c.Note(what); break;
                    case "place":
                        BlockPos pos = Reach.Spot(at, s["at"].Select(x => (object)(int)x).ToList());
                        c.Place(Reach.BlockOf(c, what), pos);
                        // (looked up each time: a block that changes gets another block entity)
                        if (name != null) known[name] = (null, () => (object)c.Ba.GetBlockEntity(pos) ?? c.Ba.GetBlock(pos));
                        break;
                    case "call":
                    {
                        var (_, get, rest) = Root(what);
                        object given = Reach.Call(get(), rest, (s["with"] as JArray)?.Select(Value).ToArray() ?? Array.Empty<object>(), Fit);
                        if (name != null) known[name] = (null, () => given);
                        break;
                    }
                    case "set": { var (_, get, rest) = Root(what); Reach.Set(get(), rest, Value(s["to"]), Fit); break; }
                    case "let": { var (_, get, rest) = Root(what); object kept = Reach.Get(get(), rest); known[name] = (null, () => kept); break; }
                    default:
                    {
                        string say = (string)s["say"] ?? Wording(what, s);
                        if (kind == "check") { var (ok, now) = Judge(what, s); story.Check(say, ok, now); }
                        else yield return new Wait(say, (double)s[kind == "until" ? "within" : "for"], () => Judge(what, s).Item1, () => Judge(what, s).Item2, kind == "stays");
                        break;
                    }
                }
            }
        }

        static string Wording(string what, JObject s) => s.Properties().FirstOrDefault(p => Compares.Contains(p.Name)) is { } p
            ? $"{what} {(p.Name switch { "equals" => "is", "not" => "isn't", "atLeast" => "is at least", "atMost" => "is at most", "is" => "is a", "above" => "is above", "below" => "is below", var w => w })} {Word(p.Value)}" : what;
        static string Word(JToken t) => t is JValue { Value: null } ? "nothing" : t.Type == JTokenType.String ? (string)t : t.ToString(Newtonsoft.Json.Formatting.None);

        (bool, string) Judge(string what, JObject s)
        {
            bool call = what.EndsWith("()");
            var (_, get, rest) = Root(call ? what[..^2] : what);
            object its = call ? Reach.Call(get(), rest, (s["with"] as JArray)?.Select(Value).ToArray() ?? Array.Empty<object>(), Fit) : Reach.Get(get(), rest);
            string now = what + " is " + Reach.Show(its);
            JProperty by = s.Properties().FirstOrDefault(p => Compares.Contains(p.Name));
            if (by == null) return (its is true, now);
            object want = Value(by.Value), has = Reach.Plain(its), wants = Reach.Plain(want);
            bool ok = by.Name switch
            {
                "equals" => Same(its, has, wants),
                // (nothing on the way there isn't "not 0": only the end of the path may be nothing)
                "not" => (wants == null || rest.Count == 0 || Reach.Get(get(), rest.Take(rest.Count - 1)) != null) && !Same(its, has, wants),
                "contains" => has is string text ? text.Contains(wants?.ToString() ?? "") : has is System.Collections.IEnumerable list && list.Cast<object>().Any(x => Same(x, Reach.Plain(x), wants)),
                "is" => its != null && Bases(its.GetType()).Any(t => t.Name == (string)want || t.FullName == (string)want),
                var w => has is double a && wants is double b ? w switch { "above" => a > b, "below" => a < b, "atLeast" => a >= b, _ => a <= b } : false
            };
            return (ok, now);
        }
        static IEnumerable<Type> Bases(Type t) { foreach (Type i in t.GetInterfaces()) yield return i; for (; t != null; t = t.BaseType) yield return t; }
        /// <summary>A stack is the same as "4x code", and as "code" however many there are.</summary>
        static bool Same(object its, object has, object wants) => has is double a && wants is double b ? Math.Abs(a - b) <= 1e-4 * Math.Max(1, Math.Abs(b))
            : Equals(has, wants) || (its is ItemStack s && wants is string code && s.Collectible?.Code?.ToString() == code) || (its is ItemSlot { Itemstack: { } inSlot } && wants is string its2 && inSlot.Collectible?.Code?.ToString() == its2);
    }
}
