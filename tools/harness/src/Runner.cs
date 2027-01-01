using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TestHarness;

/// <summary>
/// "/selftest" runs every test of every test mod that is installed: the C# ones, the step files and the Lua ones. "/selftest some words|other words" only those with the words in their name.
/// It empties land above the spawn, so it is refused on a server that wasn't started for testing. The log gets a "SELFTEST ok" or "SELFTEST FAILED" line for each check and a last
/// "SELFTEST PASS (n/n)" or "SELFTEST FAIL (...)".
/// </summary>
public sealed class Runner : ModSystem
{
    /// <summary>Set (to anything) for a server that was started to test. Without it nothing runs.</summary>
    public const string TestVariable = "BASE_SELFTEST";
    public static bool ForTesting => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(TestVariable));

    // (room between them: a machine at the edge of one would join, or be switched off by, what stands right beside it, and only in the order of that day)
    const int LayerHeight = 8, LayersPerColumn = 7, ColumnSpacing = 15, ColumnsPerSide = 2, MostMsPerTick = 150, MostExtraWaitMs = 240_000;
    ICoreServerAPI sapi;
    bool running;
    long clock;
    bool chosen;

    /// <summary>How long the server has really run since the tests began, in ms: a standstill counts for one short tick. What a test waits for goes by this, never by the wall clock.</summary>
    public static long Ran { get; private set; }

    sealed class Group
    {
        public TestMod Mod;
        public Ctx C;
        public readonly List<(string name, int seconds, bool big, Action<Ctx, BlockPos> setUp)> Live = new();
        public readonly List<(string name, Action<Ctx> run)> Quick = new();
    }

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
    public override double ExecuteOrder() => 1000;

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        api.ChatCommands.Create("selftest").WithDescription("Runs the self tests of the mods that brought some. It clears land: only on a server started for testing")
            .RequiresPrivilege(Privilege.controlserver).WithArgs(api.ChatCommands.Parsers.OptionalAll("only"))
            .HandleWith(a => TextCommandResult.Success(Run(a[0] as string)));
    }

    public string Run(string only)
    {
        if (!ForTesting)
            return "Refused, and nothing was changed: the tests clear a big space above the spawn, with whatever is built there. They only run on a server that was started for testing, with " + TestVariable + "=1 in its environment.";
        if (running) return "The self test is already running.";
        running = true;
        // Typed while the server still starts: there is no spawn and no land yet
        if (sapi.Server.CurrentRunPhase < EnumServerRunPhase.RunGame)
        {
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => sapi.Event.RegisterCallback(_ => { running = false; Run(only); }, 1000));
            return "The server is still starting: the self test begins when it runs.";
        }
        long last = sapi.World.ElapsedMilliseconds;
        Ran = 0;
        clock = sapi.Event.RegisterGameTickListener(_ => { long now = sapi.World.ElapsedMilliseconds; Ran += Math.Clamp(now - last, 0, MostMsPerTick); last = now; }, 1);

        string[] words = (only ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        chosen = words.Length > 0;
        bool Wanted(string name) => words.Length == 0 || words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        var groups = new List<Group>();
        foreach (TestMod mod in sapi.ModLoader.Systems.OfType<TestMod>().OrderBy(m => m.Of, StringComparer.Ordinal))
        {
            Mod of = sapi.ModLoader.GetMod(mod.Of);
            var g = new Group { Mod = mod };
            Exception wrong = null;
            try { g.C = mod.NewContext(); } catch (Exception e) { g.C = new Ctx(); wrong = e; }
            (g.C.Sapi, g.C.ModId, g.C.Tag) = (sapi, mod.Of, $"[{of?.Info.Name ?? mod.Of}] ");
            groups.Add(g);
            if (wrong != null) g.C.Results.Add((false, "NewContext", Said.Describe(wrong)));
            if (of == null) { g.C.Results.Add((false, "the mod that is tested is there", mod.Of + " isn't installed or didn't load")); continue; }
            g.C.Note("world seed " + sapi.World.Seed);   // (the game's log doesn't name one it made up itself)
            try { Collect(g, Wanted); }
            catch (Exception e) { g.C.Results.Add((false, "the tests were found", Said.Describe(e))); }
        }
        foreach (Group g in groups) WriteCodes(g.Mod.Of, groups.Count == 1 ? "selftest-codes.txt" : $"selftest-codes-{g.Mod.Of}.txt");
        if (groups.Count == 0)
        {
            Over();
            sapi.Logger.Warning("SELFTEST FAIL (no test mod is installed, or it has a TestHarness.dll of its own)");
            return "No test mod is installed.";
        }
        foreach (Group g in groups)
            foreach (var (name, run) in g.Quick)
                try { run(g.C); }
                catch (Exception e) { g.C.Results.Add((false, name, Said.Describe(e))); }

        int live = groups.Sum(g => g.Live.Count);
        if (live == 0) { Finish(groups); return "Self test done (see the log)."; }
        int seconds = groups.SelectMany(g => g.Live).Max(l => l.seconds) + 2;
        try { StartLive(groups, seconds * 1000); }
        catch (Exception e) { groups[0].C.Results.Add((false, "live checks started", Said.Describe(e))); Finish(groups); }
        return $"Self test started: quick checks done, {live} live set-ups finish in about {seconds} seconds (see the log).";
    }

    void Collect(Group g, System.Func<string, bool> wanted)
    {
        IEnumerable<(MethodInfo m, T attr)> Marked<T>() where T : Attribute => g.Mod.GetType().Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(/* one that isn't static can't be called, and says so */ BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Select(m => (m, attr: m.GetCustomAttribute<T>())).Where(x => x.attr != null).OrderBy(x => x.m.DeclaringType.FullName + "." + x.m.Name, StringComparer.Ordinal);
        foreach (var (m, _) in Marked<QuickTestAttribute>()) if (wanted(m.Name)) g.Quick.Add((m.Name, c => m.Invoke(null, new object[] { c })));
        foreach (var (m, attr) in Marked<LiveTestAttribute>())
            if (wanted(attr.Name) || wanted(m.Name)) g.Live.Add((attr.Name, attr.Seconds > 0 ? attr.Seconds : g.Mod.Seconds, attr.Big, (c, at) => m.Invoke(null, new object[] { c, at })));

        // Checks that are in the mod itself: those Base gives it (names, creative tab, settings, packs). They have attributes and a context of their own, known here by their names only.
        foreach (MethodInfo m in sapi.ModLoader.GetMod(g.Mod.Of).Systems.Select(s => s.GetType().Assembly).Distinct().Where(a => a != g.Mod.GetType().Assembly).SelectMany(Types)
            .SelectMany(t => t.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)).OrderBy(m => m.DeclaringType.FullName + "." + m.Name, StringComparer.Ordinal))
        {
            var marks = m.GetCustomAttributesData().Select(d => d.AttributeType.Name).ToList();
            if (marks.Contains("LiveTestAttribute")) g.C.Results.Add((false, m.DeclaringType.Name + "." + m.Name + " can run", "a live test in the mod itself: move it to the test mod"));
            if (marks.Contains("QuickTestAttribute") && wanted(m.Name)) g.Quick.Add((m.Name, c => Inside(c, m)));
        }

        string domain = g.Mod.Mod.Info.ModID;
        foreach (IAsset file in sapi.Assets.GetMany("config/selftest/", domain).OrderBy(a => a.Location.Path, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file.Location.Path);
            try
            {
                var tests = name.EndsWith(".lua") ? LuaTests.Read(g.C, name, file.ToText()) : name.EndsWith(".json") ? StepTests.Read(g.C, name, file.ToText()) : throw new FormatException("a test is a .json or a .lua file");
                foreach (FileTest t in tests) if (wanted(t.Name) || wanted(name)) g.Live.Add((t.Name, 0, t.Big, t.Start));
            }
            catch (Exception e) { g.C.Results.Add((false, name + " can be read", e is FormatException or Newtonsoft.Json.JsonException ? e.Message : Said.Describe(e))); }
        }
    }

    static IEnumerable<Type> Types(Assembly a) { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); } }

    static void Inside(Ctx c, MethodInfo m)
    {
        object its = Activator.CreateInstance(m.GetParameters().Single().ParameterType);
        Reach.Set(its, Reach.Pieces("Sapi"), c.Sapi, (v, _) => v);
        m.Invoke(null, new[] { its });
        var results = (List<(bool ok, string name, string detail)>)Reach.Get(its, Reach.Pieces("Results"));
        c.Results.AddRange(results);
    }

    /// <summary>Small set-ups each get a layer of their own, 8 blocks apart, 7 to a column, columns on a 2×2 grid 15 blocks apart, so 28 to a chunk column, then the next to the east. Big ones get a chunk column each, in rows south of those.</summary>
    void StartLive(List<Group> groups, int runMs)
    {
        const int PerChunk = LayersPerColumn * ColumnsPerSide * ColumnsPerSide, BigPerRow = 4;
        IBlockAccessor ba = sapi.World.BlockAccessor;
        BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
        int cs = GlobalConstants.ChunkSize, cx = spawn.X / cs, cz = spawn.Z / cs, top = ba.MapSizeY - 20;
        var all = groups.SelectMany(g => g.Live.Select(l => (g, l))).ToList();
        var small = all.Where(a => !a.l.big).ToList();
        var big = all.Where(a => a.l.big).ToList();
        int smallChunks = (small.Count + PerChunk - 1) / PerChunk, bigRows = (big.Count + BigPerRow - 1) / BigPerRow;
        int cx2 = cx + Math.Max(Math.Max(smallChunks, 1), big.Count > 0 ? BigPerRow : 1) - 1, cz2 = cz + bigRows;

        sapi.WorldManager.LoadChunkColumnPriority(cx, cz, cx2, cz2, new ChunkLoadOptions
        {
            KeepLoaded = true,
            OnLoaded = () =>
            {
                try
                {
                    int low = top - LayerHeight * (LayersPerColumn - 1) - 6;
                    for (int n = 0; n < smallChunks; n++) Empty(ba, cx + n, cz, low, top + 6);
                    for (int n = 0; n < big.Count; n++) Empty(ba, cx + n % BigPerRow, cz + 1 + n / BigPerRow, low, top + 6);
                }
                catch (Exception e) { groups[0].C.Results.Add((false, "the land for the tests was emptied", Said.Describe(e))); Finish(groups); return; }
                // One set-up a tick, so that building them is not one tick of seconds that upsets every check that measures time.
                var todo = new Queue<(Group g, string name, Action<Ctx, BlockPos> setUp, BlockPos at)>();
                for (int i = 0; i < small.Count; i++)
                {
                    int n = i % PerChunk, col = n / LayersPerColumn;
                    todo.Enqueue((small[i].g, small[i].l.name, small[i].l.setUp, new BlockPos((cx + i / PerChunk) * cs + 4 + ColumnSpacing * (col % ColumnsPerSide),
                        top - LayerHeight * (n % LayersPerColumn), cz * cs + 4 + ColumnSpacing * (col / ColumnsPerSide), 0)));
                }
                for (int i = 0; i < big.Count; i++)
                    todo.Enqueue((big[i].g, big[i].l.name, big[i].l.setUp, new BlockPos((cx + i % BigPerRow) * cs + cs / 2, top - 28, (cz + 1 + i / BigPerRow) * cs + cs / 2, 0)));

                long listener = 0, done = -1, began = sapi.World.ElapsedMilliseconds;
                listener = sapi.Event.RegisterGameTickListener(_ =>
                {
                    if (todo.Count > 0)
                    {
                        var (g, name, setUp, at) = todo.Dequeue();
                        int later = g.C.Later.Count, waits = g.C.WaitFor.Count;
                        try { setUp(g.C, at); }
                        catch (Exception e) { g.C.Results.Add((false, name + " (set-up)", Said.Describe(e))); }
                        g.C.KeepApart(later, waits);
                        return;
                    }
                    if (done < 0) { done = Ran + runMs; began = sapi.World.ElapsedMilliseconds; }
                    if (Ran < done && sapi.World.ElapsedMilliseconds - began < runMs * 3L) return;
                    sapi.Event.UnregisterGameTickListener(listener);
                    foreach (Group g in groups) foreach (var (name, test) in g.C.Later) g.C.Check(name, test);
                    JudgeWaiting(groups, Ran + MostExtraWaitMs, sapi.World.ElapsedMilliseconds + 3L * MostExtraWaitMs);
                }, 1);
            }
        });
    }

    /// <summary>Judges the set-ups that wait for something as soon as it is there, or when the extra time is over; then clears up.</summary>
    void JudgeWaiting(List<Group> groups, long until, long atMost)
    {
        bool inTime = Ran < until && sapi.World.ElapsedMilliseconds < atMost;
        foreach (Group g in groups)
            for (int i = g.C.Waiting.Count - 1; i >= 0; i--)
            {
                var (checks, waits) = g.C.Waiting[i];
                if (inTime && waits.Any(ready => !IsReady(ready))) continue;
                g.C.Waiting.RemoveAt(i);
                foreach (var (name, test) in checks) g.C.Check(name, test);
            }
        if (groups.Any(g => g.C.Waiting.Count > 0)) { sapi.Event.RegisterCallback(_ => JudgeWaiting(groups, until, atMost), 250); return; }
        foreach (Group g in groups) foreach (BlockPos p in g.C.Placed) sapi.World.BlockAccessor.SetBlock(0, p);
        Finish(groups);
    }
    static bool IsReady(System.Func<bool> ready) { try { return ready(); } catch (Exception) { return false; } }

    static void Empty(IBlockAccessor ba, int cx, int cz, int fromY, int toY)
    {
        int cs = GlobalConstants.ChunkSize;
        var pos = new BlockPos(0, 0, 0, 0);
        for (int y = fromY; y <= toY; y++) for (int x = 0; x < cs; x++) for (int z = 0; z < cs; z++)
        {
            pos.Set(cx * cs + x, y, cz * cs + z);
            if (ba.GetBlockId(pos) != 0) ba.SetBlock(0, pos);
            if (ba.GetBlock(pos, BlockLayersAccess.Fluid)?.Id is int fluid && fluid != 0) ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
        }
    }

    /// <summary>Every block, item and entity code of the mod, for tools/check_codes.py: a released one may never go.</summary>
    void WriteCodes(string domain, string file)
    {
        var lines = sapi.World.Blocks.Where(b => b?.Code?.Domain == domain && !b.IsMissing).Select(b => "block " + b.Code.Path)
            .Concat(sapi.World.Items.Where(i => i?.Code?.Domain == domain && !i.IsMissing).Select(i => "item " + i.Code.Path))
            .Concat(sapi.World.EntityTypes.Where(e => e?.Code?.Domain == domain).Select(e => "entity " + e.Code.Path));
        File.WriteAllLines(Path.Combine(GamePaths.DataPath, file), lines.OrderBy(l => l, StringComparer.Ordinal));
    }

    /// <summary>The next run begins with a clock of its own.</summary>
    void Over() { sapi.Event.UnregisterGameTickListener(clock); running = false; }

    void Finish(List<Group> groups)
    {
        Over();
        int count = 0, failed = 0;
        foreach (Group g in groups)
        {
            try { g.Mod.After(g.C); } catch (Exception e) { g.C.Results.Add((false, "after the tests", Said.Describe(e))); }
            foreach (var (ok, name, detail) in g.C.Results)
            {
                count++;
                // (what a test says may have { and } in it, which the log would take for places to fill in)
                if (ok) sapi.Logger.Notification("{0}", g.C.Tag + "SELFTEST ok: " + name);
                else { failed++; sapi.Logger.Warning("{0}", g.C.Tag + "SELFTEST FAILED: " + name + " - " + detail); }
            }
            // (with words, a mod that has none with them is nothing wrong, as long as some mod has)
            if (g.C.Results.Count == 0 && (!chosen || groups.All(o => o.C.Results.Count == 0))) { count++; failed++; sapi.Logger.Warning("{0}", g.C.Tag + "SELFTEST FAILED: there are tests - none ran"); }
        }
        sapi.Logger.Notification("{0}", groups[0].C.Tag + (failed == 0 ? $"SELFTEST PASS ({count}/{count})" : $"SELFTEST FAIL ({failed} of {count} failed)"));
    }
}

/// <summary>A test that came out of a file: its name, and what starts it when its place is ready.</summary>
public sealed record FileTest(string Name, bool Big, Action<Ctx, BlockPos> Start);
