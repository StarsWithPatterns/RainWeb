// Keeps the hooks of mods and puts them around the game's methods. See ModPatcher.cs.
using System.Reflection;

namespace RainWeb.Shim;

public static class HookTable
{
    sealed class Slot { public FieldInfo Field; public MethodInfo Orig; public readonly List<(Delegate hook, Type around)> Hooks = new(); }
    static readonly Dictionary<int, Slot> slots = new();
    static Dictionary<string, MethodInfo> originals;

    static Slot Of(int id)
    {
        if (slots.TryGetValue(id, out var s)) return s;
        var game = typeof(RainWorld).Assembly; const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly;
        originals ??= game.GetTypes().SelectMany(t => t.GetMethods(all)).Where(m => m.Name.StartsWith("rainweb_orig_")).ToDictionary(m => m.Name);
        return slots[id] = new Slot { Field = game.GetType("RainWebSlots").GetField("S" + id), Orig = originals["rainweb_orig_" + id] };
    }
    public static void Add(int id, Delegate hook, RuntimeTypeHandle around) { if (hook == null) return; var s = Of(id); s.Hooks.Add((hook, Type.GetTypeFromHandle(around))); Build(s); }
    public static void Remove(int id, Delegate hook, RuntimeTypeHandle around) { var s = Of(id); int i = s.Hooks.FindLastIndex(h => h.hook.Equals(hook)); if (i < 0) return; s.Hooks.RemoveAt(i); Build(s); }
    // The hook added last runs first, and its "orig" is the one before it.
    static void Build(Slot s)
    {
        object inner = null;
        foreach (var (hook, around) in s.Hooks)
        {
            var a = Activator.CreateInstance(around); var orig = around.GetField("orig");
            around.GetField("hook").SetValue(a, hook);
            orig.SetValue(a, inner == null ? Delegate.CreateDelegate(orig.FieldType, s.Orig) : Delegate.CreateDelegate(orig.FieldType, inner, "Call")); inner = a;
        }
        s.Field.SetValue(null, inner == null ? null : Delegate.CreateDelegate(s.Field.FieldType, inner, "Call"));
    }
}
