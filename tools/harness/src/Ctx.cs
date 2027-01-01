using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TestHarness;

/// <summary>Marks a <c>static void X(Ctx c)</c> method, in any class of a test mod, as a quick check, run straight away.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class QuickTestAttribute : Attribute { }

/// <summary>
/// Marks a <c>static void X(Ctx c, BlockPos at)</c> method, in any class of a test mod, as a live set-up: it builds something in the world at <c>at</c>
/// and adds checks to <c>c.Later</c>, which run once the longest set-up has had its <see cref="Seconds"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LiveTestAttribute : Attribute
{
    public string Name { get; }
    /// <summary>How long the set-up needs to run before its checks. 0: what its TestMod says.</summary>
    public int Seconds { get; set; }
    /// <summary>True for a set-up that needs more than 7×7×5 blocks: an emptied space of 32×32 blocks, 28 up and 28 down from <c>at</c>, its middle. Keep them few.</summary>
    public bool Big { get; set; }
    public LiveTestAttribute(string name) { Name = name; }
}

/// <summary>A mod of tests has one: it says whose tests these are. Its C# tests are the marked methods in its DLL, its step files and Lua tests lie in assets/(its id)/config/selftest/.</summary>
public abstract class TestMod : ModSystem
{
    /// <summary>The id of the mod that is tested.</summary>
    public abstract string Of { get; }
    /// <summary>What a live set-up gets that doesn't say for itself.</summary>
    public virtual int Seconds => 5;
    /// <summary>A context with helpers of the mod's own, for its C# tests.</summary>
    public virtual Ctx NewContext() => new Ctx();
    /// <summary>Called when all checks were judged, before the results are written.</summary>
    public virtual void After(Ctx c) { }
}

/// <summary>What a test works with. One for each tested mod and run.</summary>
public class Ctx
{
    public ICoreServerAPI Sapi { get; internal set; }
    public IWorldAccessor World => Sapi.World;
    public IBlockAccessor Ba => Sapi.World.BlockAccessor;
    /// <summary>In front of every line of the log: "[The Mod] ".</summary>
    public string Tag { get; internal set; }
    public string ModId { get; internal set; }
    public readonly List<(bool ok, string name, string detail)> Results = new();
    public readonly List<BlockPos> Placed = new();
    public readonly List<(string name, System.Func<string> test)> Later = new();

    /// <summary>
    /// What the checks of this set-up have to wait for (land being made, a column being unloaded). They are judged as soon as it is there, and after four minutes
    /// whatever this says, so a check must still notice by itself that its thing never came. Add it while setting up.
    /// </summary>
    public readonly List<System.Func<bool>> WaitFor = new();
    internal readonly List<(List<(string name, System.Func<string> test)> checks, List<System.Func<bool>> waits)> Waiting = new();

    internal void KeepApart(int laterBefore, int waitsBefore)
    {
        if (WaitFor.Count == waitsBefore) return;
        Waiting.Add((Later.GetRange(laterBefore, Later.Count - laterBefore), WaitFor.GetRange(waitsBefore, WaitFor.Count - waitsBefore)));
        Later.RemoveRange(laterBefore, Later.Count - laterBefore);
    }

    /// <summary>Runs a check now. <paramref name="test"/> returns null when all is well, otherwise what is wrong.</summary>
    public void Check(string name, System.Func<string> test)
    {
        try
        {
            string err = test();
            Results.Add((err == null, name, err ?? ""));
        }
        catch (Exception e) { Results.Add((false, name, Said.Describe(e))); }
    }

    public Block Block(string code) => World.GetBlock(new AssetLocation(code));
    public Item Item(string code) => World.GetItem(new AssetLocation(code));

    /// <summary>Places a block and remembers the position, so the test area is emptied again afterwards.</summary>
    public void Set(Block block, BlockPos pos)
    {
        Ba.SetBlock(block.Id, pos);
        Placed.Add(pos.Copy());
    }

    /// <summary>What "place" in a step file or a Lua test does. For blocks that need more than being there (an axle that joins its neighbours), a test mod's own context does it here.</summary>
    public virtual void Place(Block block, BlockPos pos) => Set(block, pos);

    /// <summary>What stands at a place, for the message of a check that fails there.</summary>
    public string Land(BlockPos at) => Said.Land(World, at);
    /// <summary>A line for the log that is not a check.</summary>
    public void Note(string text) => Sapi.Logger.Notification("{0}", Tag + "SELFTEST note: " + text);
}

public static class Said
{
    /// <summary>An error in one line: its type, message and the first places it came from.</summary>
    public static string Describe(Exception e)
    {
        while (e is TargetInvocationException or AggregateException && e.InnerException != null) e = e.InnerException;
        string at = string.Join(" < ", (e.StackTrace ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
        return $"{e.GetType().Name}: {e.Message} @ {at}";
    }

    /// <summary>What stands at a place: the heights the game keeps for the column and every block near it, with land that isn't loaded called that and not air.</summary>
    public static string Land(IWorldAccessor world, BlockPos at)
    {
        IBlockAccessor ba = world.BlockAccessor;
        var rows = new List<(string what, int from, int to)>();
        BlockPos pos = at.Copy();
        for (int y = Math.Max(at.Y - 4, 0); y <= Math.Min(at.Y + 4, ba.MapSizeY - 1); y++)
        {
            pos.Y = y;
            string what = "not loaded";
            if (ba.GetChunkAtBlockPos(pos) != null)
            {
                Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid), fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                bool wet = fluid != null && fluid.Id != 0;
                what = solid == null || solid.Id == 0 ? wet ? fluid.Code.ToShortString() : "air" : solid.Code.ToShortString() + (wet ? " in " + fluid.Code.ToShortString() : "");
            }
            if (rows.Count > 0 && rows[^1].what == what) rows[^1] = (what, rows[^1].from, y);
            else rows.Add((what, y, y));
        }
        string heights = at.dimension != 0 ? "dimension " + at.dimension : ba.GetMapChunkAtBlockPos(at) == null ? "no map of this place" : "the game's height " + ba.GetTerrainMapheightAt(at);
        return $"land at {at.X}, {at.Y}, {at.Z}: {heights}; " + string.Join(", ", rows.Select(r => (r.from == r.to ? r.from.ToString() : r.from + "-" + r.to) + " " + r.what));
    }
}
