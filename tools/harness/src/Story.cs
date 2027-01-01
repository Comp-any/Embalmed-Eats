using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace TestHarness;

/// <summary>What a test out of a file waits for. Ready says whether it is so now; Now how things stand, asked only when it fails. Holds: it has to stay so for the whole time, instead of coming true within it.</summary>
public sealed record Wait(string Say, double Seconds, System.Func<bool> Ready, System.Func<string> Now, bool Holds = false);

/// <summary>A test out of a file while it runs: goes on tick by tick from one wait to the next. There is no waiting for a fixed time: it goes on as soon as what it waits for is so.</summary>
public sealed class Story
{
    /// <summary>Seconds for one wait, and for all waits of a test together. The runner gives up a little later.</summary>
    public const double LongestWait = 200, LongestTest = 220;
    readonly Ctx c;
    readonly string name;
    readonly IEnumerator<Wait> steps;
    /// <summary>Which step or line it is at, for what is said when it stops.</summary>
    public System.Func<string> Where = () => "";
    public BlockPos At { get; }
    Wait wait;
    long until, listener, began = -1;
    bool over;
    int checks;

    public Story(Ctx c, string name, BlockPos at, System.Func<Story, IEnumerable<Wait>> steps)
    {
        (this.c, this.name, At) = (c, name, at);
        this.steps = steps(this).GetEnumerator();
    }

    public void Start()
    {
        listener = c.Sapi.Event.RegisterGameTickListener(_ => Step(), 20);
        c.WaitFor.Add(() => over);
        c.Later.Add((name + ": it comes to its end", () =>  
        {
            if (over) return null;
            string still = "it is still at " + Where() + (wait != null ? ", waiting for: " + wait.Say : "");
            End();
            return still;
        }));
    }

    public void Check(string say, bool ok, string detail) { checks++; c.Results.Add((ok, name + ": " + say, ok ? "" : detail + " (" + Where() + ")")); }
    void End() { over = true; c.Sapi.Event.UnregisterGameTickListener(listener); steps.Dispose(); }

    void Step()
    {
        try
        {
            // (a block that isn't loaded reads as air: whatever looks at it waits until it is there)
            if (c.Ba.GetChunkAtBlockPos(At) == null) return;
            if (began < 0) began = Runner.Ran;
            while (!over)
            {
                if (wait != null)
                {
                    bool ok = wait.Ready();
                    bool late = Runner.Ran >= until;
                    if (wait.Holds ? ok && !late : !ok && !late) return;
                    string now = ok ? "" : wait.Now();
                    Check(wait.Say, ok, wait.Holds ? $"it didn't stay so: {now}" : $"not within {wait.Seconds:0.#} s: {now}; {c.Land(At)}");
                    wait = null;
                    if (!ok) { End(); return; }   // (what comes after it counts on it)
                }
                if (!steps.MoveNext()) { if (checks == 0) Check("it checks something", false, "it came to its end without a check, an until or a stays"); End(); return; }
                wait = steps.Current;
                if (wait == null) continue;
                if (wait.Seconds is not (> 0 and <= LongestWait)) throw new FormatException($"a wait has a limit between 0 and {LongestWait} seconds");
                until = Runner.Ran + (long)(wait.Seconds * 1000);
                if (until - began > LongestTest * 1000) throw new FormatException($"the waits of one test have {LongestTest} seconds together: make two of it");
            }
        }
        catch (Exception e)
        {
            Check("no error", false, e is FormatException or MissingMemberException or InvalidOperationException or InvalidCastException or MoonSharp.Interpreter.InterpreterException
                ? (e as MoonSharp.Interpreter.InterpreterException)?.DecoratedMessage ?? e.Message : Said.Describe(e));
            End();
        }
    }
}
