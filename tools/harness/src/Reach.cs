using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace TestHarness;

/// <summary>
/// Reads, sets and calls things by their name, as a test file writes them: "Inventory[0].Itemstack.Collectible.Code". Also what isn't public. A name that isn't there is said with the nearest ones.
/// </summary>
public static class Reach
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
    static readonly Dictionary<string, Type> types = new();

    /// <summary>"a.b[0].c" in its pieces: names, and indexes as numbers or words.</summary>
    public static List<object> Pieces(string path)
    {
        var all = new List<object>();
        int i = 0;
        while (i < path.Length)
        {
            if (path[i] == '[')
            {
                int end = path.IndexOf(']', i);
                if (end < 0) throw new FormatException($"\"{path}\": a [ without its ]");
                string inside = path[(i + 1)..end].Trim();
                all.Add(int.TryParse(inside, out int n) ? n : inside.Trim('\'', '"').ToCharArray());   // (a word in an index is kept apart from a name by its type)
                i = end + 1;
                if (i < path.Length && path[i] == '.') i++;
                continue;
            }
            int stop = path.IndexOfAny(new[] { '.', '[' }, i);
            if (stop < 0) stop = path.Length;
            string name = path[i..stop].Trim();
            if (name.Length == 0) throw new FormatException($"\"{path}\": a name is missing");
            all.Add(name);
            i = stop < path.Length && path[stop] == '.' ? stop + 1 : stop;
        }
        if (all.Count == 0) throw new FormatException("a name is missing");
        return all;
    }

    /// <summary>A class by its full name, or by its own name where only one has it.</summary>
    public static Type TypeNamed(string name)
    {
        if (types.TryGetValue(name, out Type had)) return had;
        var found = AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic).SelectMany(TypesOf).Where(t => t.FullName == name || t.Name == name).Distinct().ToList();
        if (found.Count(t => t.FullName == name) == 1) found = found.Where(t => t.FullName == name).ToList();
        if (found.Count(t => t.IsPublic) == 1) found = found.Where(t => t.IsPublic).ToList();   // (the game's Item, not a private one in some library)
        if (found.Count > 1) throw new FormatException($"more than one class is called {name}: {string.Join(", ", found.Take(4).Select(t => t.FullName))}. Write the whole name");
        return types[name] = found.Count == 1 ? found[0] : throw new FormatException($"there is no class {name}");
    }
    static IEnumerable<Type> TypesOf(Assembly a) { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); } }

    static MemberInfo Member(Type type, string name)
    {
        for (Type t = type; t != null; t = t.BaseType)
        {
            const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            MemberInfo m = t.GetProperties(Own).FirstOrDefault(p => p.Name == name && p.GetIndexParameters().Length == 0);
            m ??= t.GetField(name, Own);
            if (m != null) return m;
        }
        // (also what a class has only as a member of one of its interfaces)
        return type.GetInterfaces().Select(i => i.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)).FirstOrDefault(p => p != null && p.GetIndexParameters().Length == 0);
    }
    static IEnumerable<MethodInfo> Methods(Type type, string name)
    {
        var own = type.GetMethods(All).Concat(Bases(type).SelectMany(t => t.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
            .Where(m => m.Name == name).GroupBy(m => m.MethodHandle).Select(g => g.First()).ToList();
        return own.Count > 0 ? own : type.GetInterfaces().SelectMany(i => i.GetMethods()).Where(m => m.Name == name).ToList();
    }
    static IEnumerable<Type> Bases(Type t) { for (t = t.BaseType; t != null; t = t.BaseType) yield return t; }

    static Type TypeOf(MemberInfo m) => m is PropertyInfo p ? p.PropertyType : ((FieldInfo)m).FieldType;
    static string NotThere(Type type, string name)
    {
        var near = type.GetMembers(All).Where(m => m is PropertyInfo or FieldInfo or MethodInfo { IsSpecialName: false }).Select(m => m.Name).Where(n => !n.Contains('<')).Distinct()
            .OrderBy(n => Far(n.ToLowerInvariant(), name.ToLowerInvariant())).Take(3);
        return $"{type.Name} has no {name}. Near to it: {string.Join(", ", near)}";
    }
    static int Far(string a, string b)
    {
        if (a.Contains(b) || b.Contains(a)) return 0;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int corner = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++) { int was = row[j]; row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), corner + (a[i - 1] == b[j - 1] ? 0 : 1)); corner = was; }
        }
        return row[b.Length];
    }

    /// <summary>What lies at the end of the path. from: the object it starts at, or a class for what is static. null on the way gives null.</summary>
    public static object Get(object from, IEnumerable<object> pieces)
    {
        object now = from;
        foreach (object piece in pieces)
        {
            if (now == null) return null;
            now = piece switch { int n => At(now, n), char[] key => At(now, new string(key)), _ => GetOne(now, (string)piece) };
        }
        return now is Type t && !ReferenceEquals(t, from) ? t.FullName : now;
    }
    static object GetOne(object from, string name)
    {
        Type type = from as Type ?? from.GetType();
        object on = from is Type ? null : from;
        if (Member(type, name) is { } m) return m is PropertyInfo p ? p.GetValue(on) : ((FieldInfo)m).GetValue(on);
        // (how many there are, whatever kind of list it is)
        if (name == "Count" && from is IEnumerable list) return list.Cast<object>().Count();
        throw new MissingMemberException(NotThere(type, name));
    }
    static object At(object list, object key)
    {
        if (list is IList l && key is int n) return n >= 0 && n < l.Count ? l[n] : null;
        PropertyInfo byKey = list.GetType().GetProperties(All).FirstOrDefault(p => p.GetIndexParameters() is { Length: 1 } i && i[0].ParameterType.IsInstanceOfType(key));
        if (byKey != null) return byKey.GetValue(list, new[] { key });
        if (key is int at && list is IEnumerable e) return e.Cast<object>().Skip(at).FirstOrDefault();
        throw new MissingMemberException($"{list.GetType().Name} can't be asked for [{key}]");
    }

    public static void Set(object from, List<object> pieces, object value, System.Func<object, Type, object> fit)
    {
        object on = Get(from, pieces.Take(pieces.Count - 1)) ?? throw new InvalidOperationException("there is nothing to set it on");
        Type type = on as Type ?? on.GetType();
        object self = on is Type ? null : on;
        if (on is ValueType) throw new InvalidOperationException("it is part of a struct, and only a copy would change: set the whole of it");
        if (pieces[^1] is not string name) throw new FormatException("only a name can be set, not [..]");
        switch (Member(type, name))
        {
            case PropertyInfo p when p.CanWrite: p.SetValue(self, fit(value, p.PropertyType)); break;
            case FieldInfo f when !f.IsInitOnly && !f.IsLiteral: f.SetValue(self, fit(value, f.FieldType)); break;
            case null: throw new MissingMemberException(NotThere(type, name));
            default: throw new InvalidOperationException($"{type.Name}.{name} can't be set");
        }
    }

    /// <summary>Calls the last name of the path. Of several with the name, the first that the values fit; what has a default may be left out.</summary>
    public static object Call(object from, List<object> pieces, object[] with, System.Func<object, Type, object> fit)
    {
        object on = Get(from, pieces.Take(pieces.Count - 1)) ?? throw new InvalidOperationException("there is nothing to call it on");
        if (pieces[^1] is not string name) throw new FormatException("a call ends in a name");
        Type type = on as Type ?? on.GetType();
        string why = null;
        foreach (MethodInfo m in Fitting(type, name, with.Length))
        {
            ParameterInfo[] asks = m.GetParameters();
            var values = new object[asks.Length];
            try { for (int i = 0; i < asks.Length; i++) values[i] = i < with.Length ? fit(with[i], asks[i].ParameterType) : asks[i].DefaultValue; }
            catch (Exception e) when (e is FormatException or InvalidCastException or ArgumentException or OverflowException) { why = e.Message; continue; }
            return m.Invoke(m.IsStatic ? null : on, values);
        }
        throw new MissingMethodException(why ?? NoCall(type, name, with.Length));
    }
    static List<MethodInfo> Fitting(Type type, string name, int count) => Methods(type, name).Where(m => !m.ContainsGenericParameters && m.GetParameters() is var p && p.Length >= count && p.Skip(count).All(x => x.HasDefaultValue))
        .OrderBy(m => m.GetParameters().Length).ToList();
    static string NoCall(Type type, string name, int count) => Methods(type, name).Any() ? $"{type.Name}.{name} doesn't take {count} value(s)" : NotThere(type, name);

    /// <summary>
    /// Looks at the names of a path before anything runs: what is wrong, or null. ends: the type at its end, null when it can't be told. calls: how many values the last name is called with, -1: it is read.
    /// Where a name only belongs to some kinds of what is declared, it is let through and nothing after it can be told.
    /// </summary>
    public static string Wrong(Type from, IEnumerable<object> pieces, int calls, out Type ends)
    {
        Type now = ends = from;
        var all = pieces.ToList();
        for (int i = 0; i < all.Count && now != null; i++)
        {
            if (all[i] is not string name) { now = now.IsArray ? now.GetElementType() : now.GetProperties(All).FirstOrDefault(p => p.GetIndexParameters().Length == 1)?.PropertyType ?? ElementOf(now); if (now == typeof(object)) now = null; continue; }
            if (i == all.Count - 1 && calls >= 0)
            {
                var fit = Fitting(now, name, calls);
                if (fit.Count == 0 && !Kinds(now).Any(k => Fitting(k, name, calls).Count > 0)) return NoCall(now, name, calls);
                ends = fit.Count == 1 ? fit[0].ReturnType : null;
                return null;
            }
            MemberInfo m = Member(now, name);
            if (m == null && name == "Count" && typeof(IEnumerable).IsAssignableFrom(now)) { now = typeof(int); continue; }
            if (m == null && !Kinds(now).Any(k => Member(k, name) != null)) return NotThere(now, name);
            now = m == null || TypeOf(m) == typeof(object) ? null : TypeOf(m);
        }
        ends = now;
        return null;
    }
    static Type ElementOf(Type t) => t.GetInterfaces().Append(t).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];
    static readonly Dictionary<Type, List<Type>> kinds = new();
    static List<Type> Kinds(Type of) => kinds.TryGetValue(of, out var had) ? had
        : kinds[of] = of.IsSealed ? new List<Type>() : AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic).SelectMany(TypesOf).Where(t => t != of && of.IsAssignableFrom(t)).ToList();

    // ------------------------------------------------------------------------------------ values

    /// <summary>Makes a plain value (a word, a number, three numbers) into what is asked for.</summary>
    public static object Fit(Ctx c, BlockPos at, object value, Type asked)
    {
        Type real = Nullable.GetUnderlyingType(asked) ?? asked;
        if (value == null) return asked.IsValueType && Nullable.GetUnderlyingType(asked) == null ? throw new InvalidCastException($"nothing isn't a {asked.Name}") : null;
        if (real.IsInstanceOfType(value)) return value;
        if (value is double or float && Convert.ToDouble(value) % 1 != 0 && real.IsPrimitive && real != typeof(double) && real != typeof(float)) throw new InvalidCastException($"{value} isn't a whole number, and a {real.Name} is one");
        if (value is double or long or int or float && (real.IsPrimitive || real == typeof(decimal)) && real != typeof(bool) && real != typeof(char)) return Convert.ChangeType(value, real, CultureInfo.InvariantCulture);
        if (value is string s)
        {
            if (real.IsEnum) return Enum.TryParse(real, s, true, out object one) ? one : throw new FormatException($"{s} is no {real.Name}: {string.Join(", ", Enum.GetNames(real).Take(8))}");
            if (real == typeof(AssetLocation)) return new AssetLocation(s);
            if (real == typeof(BlockFacing)) return BlockFacing.FromCode(s) ?? throw new FormatException($"{s} is no direction");
            if (real == typeof(Block)) return BlockOf(c, s);
            if (real == typeof(Item)) return c.Item(s) ?? throw new FormatException($"there is no item {s}");
            if (real == typeof(ItemStack)) return StackOf(c, s, 1);
        }
        if (real == typeof(BlockPos) && value is IList { Count: 3 } xyz) return Spot(at, xyz);
        if (real.IsAssignableFrom(typeof(DummySlot)) && typeof(ItemSlot).IsAssignableFrom(real)) return new DummySlot((ItemStack)Fit(c, at, value, typeof(ItemStack)));
        throw new InvalidCastException($"{value} ({value.GetType().Name}) isn't a {real.Name}");
    }
    public static BlockPos Spot(BlockPos at, IList xyz) => at.AddCopy(Convert.ToInt32(xyz[0]), Convert.ToInt32(xyz[1]), Convert.ToInt32(xyz[2]));
    public static Block BlockOf(Ctx c, string code) => c.Block(code) is { IsMissing: false } b && (b.Id != 0 || code is "game:air" or "air") ? b : throw new FormatException($"there is no block {code}");
    public static ItemStack StackOf(Ctx c, string code, int size) => c.Item(code) is { IsMissing: false } i ? new ItemStack(i, size) : c.Block(code) is { IsMissing: false, Id: not 0 } b ? new ItemStack(b, size) : throw new FormatException($"there is no item or block {code}");

    /// <summary>A value as a test writes it: things of the game by their code, a stack as "4x code".</summary>
    public static object Plain(object v) => v switch
    {
        null => null,
        ItemStack s => $"{s.StackSize}x {s.Collectible?.Code}",
        ItemSlot slot => Plain(slot.Itemstack),
        RegistryObject o => o.Code?.ToString(),
        AssetLocation a => a.ToString(),
        BlockFacing f => f.Code,
        Enum e => e.ToString(),
        bool or string => v,
        IConvertible and not char => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => v
    };
    public static string Show(object v) => Plain(v) switch { null => "nothing", string s => "\"" + s + "\"", double d => d.ToString("0.#####", CultureInfo.InvariantCulture), bool b => b ? "true" : "false", var o => o is IEnumerable l ? $"{o.GetType().Name} of {l.Cast<object>().Count()}" : o.ToString() };
}
