using System;
using System.Collections.Generic;
using System.Linq;
using EmbalmedEats.Core;
using EmbalmedEats.Decoration;
using EmbalmedEats.Doctor;
using Newtonsoft.Json.Linq;
using TestHarness;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace EmbalmedEats.Tests;

/// <summary>
/// The creative lists as a player's game has them. The server hands out creative items by their place in its own lists, so the two must show the same.
/// In C# because ClientFacts.CreativeLists takes a function. Nothing the game uses is changed here: the lists are copies.
/// </summary>
public static class CreativeListTests
{
    const string PutBack = "creative lists, changed on a player's game only: ";
    const string Trip = "creative lists, after the trip to a player's game: ";

    [QuickTest]
    public static void CreativeListsArePutBack(Ctx c)
    {
        CollectibleObject? meat = c.Item("game:redmeat-raw");
        bool listed = meat?.CreativeInventoryStacks?.Any(l => l?.Tabs?.Any(CreativeTabs.IsOurTab) == true) == true;
        c.Check(PutBack + "raw meat has lists to try it on", () => listed ? null : "no raw meat, or none of our tabs on it");
        if (!listed) return;

        // A stand-in for the meat as a player's game receives it: the same lists, as their own objects
        var food = new Item { Code = meat!.Code.Clone() };
        food.CreativeInventoryStacks = meat.CreativeInventoryStacks.Select(l => new CreativeTabAndStackList { Tabs = l.Tabs?.ToArray()!, Stacks = l.Stacks }).ToArray();
        string Shown() => ClientFacts.CreativeLists(c.World, x => x == meat ? food.CreativeInventoryStacks : x.CreativeInventoryStacks).Fingerprint;
        string asSent = Shown();
        int lists = food.CreativeInventoryStacks.Length;

        CreativeTabGuard.Saved saved = CreativeTabGuard.Copy(new CollectibleObject[] { food, new Item { Code = new AssetLocation("game", "nofood") } });
        c.Check(PutBack + "every list of the food is copied", () => saved.Count == lists ? null : $"copied {saved.Count} of {lists}");
        c.Check(PutBack + "only the food is copied", () => saved.Foods == 1 ? null : $"copied {saved.Foods} foods");

        // What Vintage Creation before 0.44.1 did on players' games: its tab on every list of its things
        foreach (var list in food.CreativeInventoryStacks)
        {
            if (!list.Tabs.Contains("othermod")) list.Tabs = list.Tabs.Append("othermod").ToArray();
        }
        var first = food.CreativeInventoryStacks[0];
        string firstTab = first.Tabs[0];
        first.Tabs = first.Tabs.Skip(1).ToArray(); // and one taken away
        // A list a mod adds on the player's game isn't the server's: left alone
        var added = new CreativeTabAndStackList { Tabs = new[] { "othermod" }, Stacks = Array.Empty<JsonItemStack>() };
        food.CreativeInventoryStacks = food.CreativeInventoryStacks.Append(added).ToArray();
        string changed = Shown();
        c.Check(PutBack + "the change shows in the tabs", () => changed != asSent ? null : "it doesn't, so the checks after it prove nothing");

        CreativeTabGuard.Restored r = CreativeTabGuard.Restore(saved);
        c.Check(PutBack + "every list is put back", () => r.Lists == saved.Count ? null : $"{r.Lists} of {saved.Count}");
        c.Check(PutBack + "the added tab is reported", () => r.Added.SetEquals(new[] { "othermod" }) ? null : "reported: " + string.Join(",", r.Added));
        c.Check(PutBack + "the tab taken away is reported", () => r.Removed.SetEquals(new[] { firstTab }) ? null : $"reported: {string.Join(",", r.Removed)}, it was {firstTab}");
        c.Check(PutBack + "a list the player's game added is left alone", () => added.Tabs.Length == 1 && added.Tabs[0] == "othermod" ? null : "its tabs: " + string.Join(",", added.Tabs));
        food.CreativeInventoryStacks = food.CreativeInventoryStacks.Take(food.CreativeInventoryStacks.Length - 1).ToArray();
        string after = Shown();
        c.Check(PutBack + "the tabs show the server's again", () => after == asSent ? null : $"{after}, the server's: {asSent}");
        int again = CreativeTabGuard.Restore(saved).Lists;
        c.Check(PutBack + "a second pass puts nothing back", () => again == 0 ? null : $"{again} lists");
    }

    /// <summary>Copies before every other mod and puts back after them, checked against the mods loaded here.</summary>
    [QuickTest]
    public static void CreativeListsGuardRunsFirstAndLast(Ctx c)
    {
        var others = c.Sapi.ModLoader.Mods.SelectMany(m => m.Systems ?? Enumerable.Empty<ModSystem>())
            .Where(s => s is not CreativeTabCopySystem and not CreativeTabRestoreSystem).ToList();
        string? Named(IEnumerable<ModSystem> wrong) => string.Join(", ", wrong.Select(s => $"{s.GetType().FullName} ({s.ExecuteOrder()})")) is { Length: > 0 } all ? all : null;
        c.Check(PutBack + "no mod runs before the copy", () => Named(others.Where(s => s.ExecuteOrder() <= CreativeTabGuard.CopyOrder)));
        c.Check(PutBack + "no mod runs after the putting back", () => Named(others.Where(s => s.ExecuteOrder() >= CreativeTabGuard.RestoreOrder)));
        c.Check(PutBack + "the copy doesn't run on the server", () => new CreativeTabCopySystem().ShouldLoad(EnumAppSide.Server) ? "it does" : null);
        c.Check(PutBack + "the copy runs on players' games", () => new CreativeTabCopySystem().ShouldLoad(EnumAppSide.Client) ? null : "it doesn't");
        c.Check(PutBack + "the putting back doesn't run on the server", () => new CreativeTabRestoreSystem().ShouldLoad(EnumAppSide.Server) ? "it does" : null);
    }

    [QuickTest]
    public static void CreativeListsCompareAfterTheTrip(Ctx c)
    {
        // What a player's game gets: each list's tabs, and each stack as its bytes (item number, attributes) and
        // JSON, not yet looked up. In 1.2.0 that alone made every list look different.
        int unlooked = 0;
        CreativeTabAndStackList[]? Received(CollectibleObject coll) => coll.CreativeInventoryStacks?.Select(list => list == null ? null! : new CreativeTabAndStackList
        {
            Tabs = list.Tabs?.ToArray()!,
            Stacks = list.Stacks?.Select(j =>
            {
                if (j == null) return null!;
                var copy = new JsonItemStack
                {
                    Type = j.Type,
                    Code = new AssetLocation(j.Code.ToShortString()),
                    StackSize = j.StackSize,
                    Attributes = j.Attributes == null ? null : new JsonObject(JToken.Parse(j.Attributes.ToString())),
                    ResolvedItemstack = j.ResolvedItemstack == null ? null : new ItemStack(j.ResolvedItemstack.ToBytes())
                };
                if (copy.ResolvedItemstack != null && copy.ResolvedItemstack.Collectible == null) unlooked++;
                return copy;
            }).ToArray()!
        }).ToArray();

        var here = ClientFacts.CreativeLists(c.World);
        var there = ClientFacts.CreativeLists(c.World, Received);
        c.Check(Trip + "there are foods with our tabs", () => here.Foods.Count > 0 ? null : "none");
        c.Check(Trip + "the copy has stacks that aren't looked up yet", () => unlooked > 0 ? null : "none, so it isn't what a player's game gets");
        c.Check(Trip + "every stack can be identified", () => there.Unresolved == 0 ? null : there.Unresolved + " couldn't");
        c.Check(Trip + "they compare the same", () => here.Fingerprint == there.Fingerprint ? null
            : "the first tab that differs: " + (here.Tabs.Keys.FirstOrDefault(t => !there.Tabs.TryGetValue(t, out var v) || v != here.Tabs[t]) ?? "?"));
    }

    [QuickTest]
    public static void CreativeListsDifferenceIsNamed(Ctx c)
    {
        string tab = CreativeTabs.TabFor(PreservationMethods.Wax);
        JObject server = ClientFacts.Build(c.World, "1.0", true), player = ClientFacts.Build(c.World, "1.0", true);
        player["tabs"]![tab] = "1:x";
        player["creative"] = "1:x";
        var lines = ClientFacts.CreativeDifferences("en", server, player);
        c.Check("creative lists: a tab that differs on a player's game is named", () => lines.Any(l => l.Contains(tab)) ? null : "it says: " + string.Join(" / ", lines));
    }
}
