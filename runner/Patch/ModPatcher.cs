// Mods change the game by wrapping its methods ("hooks"). The usual mod loader does that by rewriting code while it
// runs, which a browser cannot do. Here the game's methods that mods want to wrap get a place for it beforehand:
//   M(args) { if (slot != null) return slot(args); return original(args); }
// The "On." classes that mods call are made here too, only for what the added mods use.
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RainWeb;

public sealed class ModPatcher
{
    public sealed class Hook { public int Id; public string Class, Name; public MethodDefinition Target; }
    public readonly List<Hook> Hooks = new();
    public readonly SortedDictionary<string, List<string>> Notes = new(); // why a mod's code is left out, by mod folder
    readonly Dictionary<string, Hook> known = new();
    readonly List<(string folder, ModuleDefinition module)> mods = new();
    public const string Slots = "RainWebSlots";

    // names are "folder/file.dll"
    public ModPatcher(IEnumerable<(string name, byte[] dll)> dlls, IAssemblyResolver resolver, ModuleDefinition game)
    {
        foreach (var (name, dll) in dlls.OrderBy(d => d.name, StringComparer.Ordinal))
        {
            var folder = name.Split('/')[0]; ModuleDefinition m;
            try { m = ModuleDefinition.ReadModule(new MemoryStream(dll), new ReaderParameters { AssemblyResolver = resolver, InMemory = true }); }
            catch (BadImageFormatException) { Note(folder, $"{name.Split('/')[^1]} is not a .NET file"); continue; }
            mods.Add((folder, m)); foreach (var r in Calls(m)) Look(folder, r, game);
        }
        mods.RemoveAll(m => Notes.ContainsKey(m.folder));
        foreach (var (_, m) in mods) foreach (var r in Calls(m)) if (Wanted(r) is { } key && known[key] is var h && !Hooks.Contains(h)) { h.Id = Hooks.Count; Hooks.Add(h); }
    }
    static IEnumerable<MethodReference> Calls(ModuleDefinition m) => m.GetTypes().SelectMany(t => t.Methods).Where(x => x.HasBody).SelectMany(x => x.Body.Instructions).Select(i => i.Operand).OfType<MethodReference>();
    static string Wanted(MethodReference r) => r.DeclaringType.FullName.StartsWith("On.") && (r.Name.StartsWith("add_") || r.Name.StartsWith("remove_")) ? r.DeclaringType.FullName[3..] + "::" + r.Name[(r.Name.IndexOf('_') + 1)..] : null;
    void Note(string mod, string text) { if (!Notes.TryGetValue(mod, out var l)) Notes[mod] = l = new(); if (!l.Contains(text)) l.Add(text); }
    void Look(string mod, MethodReference r, ModuleDefinition game)
    {
        var c = r.DeclaringType.FullName;
        if (Wanted(r) is { } key)
        {
            int at = key.IndexOf("::"); string cls = key[..at], name = key[(at + 2)..];
            if (!known.TryGetValue(key, out var h)) known[key] = h = new Hook { Class = cls, Name = name, Target = Find(game, cls, name) };
            if (h.Target == null) Note(mod, $"it changes {cls}.{name}, which this version of the game does not have");
        }
        else if (c.StartsWith("IL.") && r.Name.StartsWith("add_")) Note(mod, "it uses IL hooks");
        else if (c.StartsWith("HarmonyLib.") && r.Name.Contains("Patch")) Note(mod, "it uses Harmony");
        else if (c.StartsWith("MonoMod.RuntimeDetour.") && r.Name is ".ctor" or "Add" && c != "MonoMod.RuntimeDetour.HookConfig") Note(mod, "it makes its own hooks");
    }
    static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());
    static string Short(TypeReference t) => t.FullName switch
    {
        "System.Int32" => "int", "System.Single" => "float", "System.Boolean" => "bool", "System.String" => "string", "System.Object" => "object", "System.Double" => "double",
        "System.Byte" => "byte", "System.Int64" => "long", "System.UInt32" => "uint", "System.Char" => "char",
        _ => t is TypeSpecification s and not GenericInstanceType ? Short(s.ElementType) : t.Name.Split('`')[0],
    };
    // Names with several versions of a method end in the types of its parameters, like "ctor_string_int".
    static MethodDefinition Find(ModuleDefinition game, string cls, string name)
    {
        var t = game.GetType(cls);
        if (t == null || t.HasGenericParameters) return null;
        string Own(MethodDefinition m) => m.Name.TrimStart('.');
        var usable = t.Methods.Where(m => !m.HasGenericParameters && m.HasBody).ToList();
        var same = usable.FirstOrDefault(m => Own(m) == name);
        if (same != null) return same;
        var longer = usable.Where(m => name.StartsWith(Own(m) + "_")).ToList();
        return longer.FirstOrDefault(m => Plain(name[Own(m).Length..]) == Plain(string.Concat(m.Parameters.Select(p => Short(p.ParameterType))))) ?? (longer.Count == 1 ? longer[0] : null);
    }

    static TypeDefinition Delegate(ModuleDefinition m, string name, TypeReference ret, IEnumerable<(string, TypeReference)> args)
    {
        var d = new TypeDefinition("", name, TypeAttributes.NestedPublic | TypeAttributes.Sealed | TypeAttributes.AnsiClass, new TypeReference("System", "MulticastDelegate", m, m.TypeSystem.CoreLibrary));
        var c = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, m.TypeSystem.Void) { ImplAttributes = MethodImplAttributes.Runtime };
        c.Parameters.Add(new ParameterDefinition("o", 0, m.TypeSystem.Object)); c.Parameters.Add(new ParameterDefinition("m", 0, m.TypeSystem.IntPtr)); d.Methods.Add(c);
        var i = new MethodDefinition("Invoke", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | MethodAttributes.NewSlot, ret) { ImplAttributes = MethodImplAttributes.Runtime };
        foreach (var (n, t) in args) i.Parameters.Add(new ParameterDefinition(n, 0, t));
        d.Methods.Add(i); return d;
    }
    static List<(string, TypeReference)> Args(MethodDefinition m, Func<TypeReference, TypeReference> import)
    {
        var a = new List<(string, TypeReference)>(); int n = 0;
        if (!m.IsStatic) a.Add(("self", m.DeclaringType.IsValueType ? new ByReferenceType(import(m.DeclaringType)) : import(m.DeclaringType)));
        foreach (var p in m.Parameters) { a.Add((string.IsNullOrEmpty(p.Name) ? "a" + n : p.Name, import(p.ParameterType))); n++; }
        return a;
    }
    static MethodDefinition Invoke(TypeDefinition d) => d.Methods.First(x => x.Name == "Invoke");

    // Gives every wanted method its slot, and opens everything up, because mods use private parts of the game.
    public void PatchGame(ModuleDefinition game)
    {
        foreach (var t in game.GetTypes()) Widen(t);
        var slots = new TypeDefinition("", Slots, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class, game.TypeSystem.Object);
        game.Types.Add(slots);
        foreach (var h in Hooks.GroupBy(h => h.Target))
        {
            var m = h.Key; int id = h.First().Id;
            foreach (var f in m.DeclaringType.Fields) if (!f.IsLiteral) f.IsInitOnly = false; // a moved constructor may still set them
            var d = Delegate(game, "D" + id, m.ReturnType, Args(m, t => t)); slots.NestedTypes.Add(d);
            var slot = new FieldDefinition("S" + id, FieldAttributes.Public | FieldAttributes.Static, d); slots.Fields.Add(slot);
            var orig = new MethodDefinition("rainweb_orig_" + id, MethodAttributes.Public | MethodAttributes.HideBySig | (m.IsStatic ? MethodAttributes.Static : 0), m.ReturnType);
            foreach (var p in m.Parameters) orig.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes & (ParameterAttributes.In | ParameterAttributes.Out), p.ParameterType));
            m.DeclaringType.Methods.Add(orig); Move(m, orig);
            m.Body = new MethodBody(m); var il = m.Body.GetILProcessor();
            var args = (m.IsStatic ? [] : new[] { m.Body.ThisParameter }).Concat(m.Parameters).ToList(); var plain = il.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldsfld, slot); il.Emit(OpCodes.Brfalse, plain); il.Emit(OpCodes.Ldsfld, slot);
            foreach (var a in args) il.Emit(OpCodes.Ldarg, a);
            il.Emit(OpCodes.Callvirt, Invoke(d)); il.Emit(OpCodes.Ret);
            il.Append(plain); foreach (var a in args) il.Emit(OpCodes.Ldarg, a);
            il.Emit(OpCodes.Call, orig); il.Emit(OpCodes.Ret);
        }
    }
    static void Widen(TypeDefinition t) { foreach (var m in t.Methods) if (!m.IsPublic && !m.HasOverrides && !(m.IsConstructor && m.IsStatic)) m.IsPublic = true; }
    static void Move(MethodDefinition from, MethodDefinition to)
    {
        var a = from.Body; var b = to.Body = new MethodBody(to) { InitLocals = a.InitLocals, MaxStackSize = a.MaxStackSize };
        var vars = a.Variables.ToList(); a.Variables.Clear(); foreach (var v in vars) b.Variables.Add(v);
        var all = a.Instructions.ToList(); a.Instructions.Clear();
        foreach (var i in all) { if (i.Operand is ParameterDefinition p) i.Operand = p.Index < 0 ? b.ThisParameter : to.Parameters[p.Index]; b.Instructions.Add(i); }
        foreach (var e in a.ExceptionHandlers) b.ExceptionHandlers.Add(e);
    }

    // The assembly with the "On." classes. Its events hand the hook over to HookTable in Shim.dll.
    public byte[] MakeHooks(ModuleDefinition shim, IAssemblyResolver resolver)
    {
        var a = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("HOOKS-Assembly-CSharp", new Version(1, 0, 0, 0)), "HOOKS-Assembly-CSharp", new ModuleParameters { Kind = ModuleKind.Dll, AssemblyResolver = resolver, Runtime = TargetRuntime.Net_4_0 });
        var m = a.MainModule; var table = shim.Types.First(t => t.Name == "HookTable");
        MethodReference add = m.ImportReference(table.Methods.First(x => x.Name == "Add")), remove = m.ImportReference(table.Methods.First(x => x.Name == "Remove"));
        var ids = Hooks.GroupBy(h => h.Target).ToDictionary(g => g.Key, g => g.First().Id); var classes = new Dictionary<string, TypeDefinition>();
        TypeDefinition Class(string path)
        {
            if (classes.TryGetValue(path, out var t)) return t;
            const TypeAttributes flags = TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class; int n = path.LastIndexOf('/');
            if (n >= 0) { t = new TypeDefinition("", path[(n + 1)..], flags | TypeAttributes.NestedPublic, m.TypeSystem.Object); Class(path[..n]).NestedTypes.Add(t); }
            else { int dot = path.LastIndexOf('.'); t = new TypeDefinition(dot < 0 ? "On" : "On." + path[..dot], path[(dot + 1)..], flags | TypeAttributes.Public, m.TypeSystem.Object); m.Types.Add(t); }
            return classes[path] = t;
        }
        foreach (var h in Hooks)
        {
            TypeReference In(TypeReference t) => m.ImportReference(t);
            var t = Class(h.Class); var args = Args(h.Target, In); var ret = In(h.Target.ReturnType);
            var orig = Delegate(m, "orig_" + h.Name, ret, args); t.NestedTypes.Add(orig);
            var hook = Delegate(m, "hook_" + h.Name, ret, args.Prepend(("orig", orig))); t.NestedTypes.Add(hook);
            // Holds one hook and what it calls as "orig", so that several hooks can be put around each other.
            var c = new TypeDefinition("", "around_" + h.Name, TypeAttributes.NestedPublic | TypeAttributes.Sealed | TypeAttributes.Class, m.TypeSystem.Object); t.NestedTypes.Add(c);
            FieldDefinition fh = new("hook", FieldAttributes.Public, hook), fo = new("orig", FieldAttributes.Public, orig); c.Fields.Add(fh); c.Fields.Add(fo);
            var make = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, m.TypeSystem.Void); c.Methods.Add(make);
            var il = make.Body.GetILProcessor(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, new MethodReference(".ctor", m.TypeSystem.Void, m.TypeSystem.Object) { HasThis = true }); il.Emit(OpCodes.Ret);
            var call = new MethodDefinition("Call", MethodAttributes.Public | MethodAttributes.HideBySig, ret); c.Methods.Add(call);
            foreach (var (n, p) in args) call.Parameters.Add(new ParameterDefinition(n, 0, p));
            il = call.Body.GetILProcessor(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, fh); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, fo);
            foreach (var p in call.Parameters) il.Emit(OpCodes.Ldarg, p);
            il.Emit(OpCodes.Callvirt, Invoke(hook)); il.Emit(OpCodes.Ret);
            foreach (var (verb, to) in new[] { ("add_", add), ("remove_", remove) })
            {
                var e = new MethodDefinition(verb + h.Name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName, m.TypeSystem.Void);
                e.Parameters.Add(new ParameterDefinition("value", 0, hook)); t.Methods.Add(e);
                il = e.Body.GetILProcessor(); il.Emit(OpCodes.Ldc_I4, ids[h.Target]); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldtoken, c); il.Emit(OpCodes.Call, to); il.Emit(OpCodes.Ret);
            }
        }
        var o = new MemoryStream(); a.Write(o); return o.ToArray();
    }
    // Mods read and write files and start threads like the game does, so they get the same treatment.
    public List<(string folder, string assembly, byte[] dll)> Mods(Action<ModuleDefinition, MethodDefinition> redirect)
    {
        var made = new List<(string folder, string, byte[])>();
        foreach (var (folder, m) in mods)
            try
            {
                // An override may not be less visible than the method of the game it replaces, and those are all public now.
                foreach (var t in m.GetTypes()) foreach (var me in t.Methods) { if (me.IsVirtual && me.IsReuseSlot && !me.HasOverrides) me.IsPublic = true; if (me.HasBody) redirect(m, me); }
                var o = new MemoryStream(); m.Write(o); made.Add((folder, m.Assembly.Name.Name, o.ToArray()));
            }
            catch (Exception e) when (e is AssemblyResolutionException or ArgumentException or NotSupportedException or InvalidOperationException) { Note(folder, "its code could not be prepared: " + e.Message); }
        made.RemoveAll(x => Notes.ContainsKey(x.folder)); return made;
    }
}
