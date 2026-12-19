// Prepares the player's own Unity and game DLLs, in memory, so they can run without the Unity engine.
//  1. Every native (internal call or P/Invoke) method gets a body that returns a default value.
//  2. Methods that have a stand-in in Shim.dll forward to it.
//  3. Worker threads and file access are redirected to versions in Shim.dll.
// Nothing here contains game code, and the result never leaves the player's computer.
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace RainWeb;

public static class GamePatcher
{
    // What the game refers to directly. Other DLLs in the folder are not needed.
    public static readonly string[] Names = ("Assembly-CSharp;Assembly-CSharp-firstpass;GoKit;Rewired_Core;Rewired.Runtime;com.rlabrecque.steamworks.net;GalaxyCSharp;" +
        "com.Epic.OnlineServices;com.playeveryware.eos.core;MonoMod.RuntimeDetour;MonoMod.Utils;Unity.Mathematics;Unity.Burst;Unity.Burst.Unsafe;Unity.Addressables;Unity.ResourceManager;" +
        "UnityEngine;UnityEngine.CoreModule;UnityEngine.SharedInternalsModule;UnityEngine.InputLegacyModule;UnityEngine.AudioModule;UnityEngine.ParticleSystemModule;UnityEngine.UI;" +
        "UnityEngine.UIModule;UnityEngine.PhysicsModule;UnityEngine.Physics2DModule;UnityEngine.AnimationModule;UnityEngine.UnityWebRequestModule;UnityEngine.UnityWebRequestWWWModule;" +
        "UnityEngine.UnityWebRequestAudioModule;UnityEngine.UnityWebRequestAssetBundleModule;UnityEngine.UnityWebRequestTextureModule;UnityEngine.ImageConversionModule;" +
        "UnityEngine.GameCenterModule;UnityEngine.ScreenCaptureModule;UnityEngine.AssetBundleModule;UnityEngine.IMGUIModule;UnityEngine.TextRenderingModule").Split(';');
    public static string[] Unused = [];
    // Types whose private methods the runner calls.
    static readonly string[] Open = ["Futile", "Options", "PlayerProgression", "ProcessManager", "RainWorld", "InGameTranslator", "Menu.InputOptionsMenu", "Menu.InputOptionsMenu/InputSelectButton"];

    sealed class Resolver(Func<string, byte[]> get) : BaseAssemblyResolver
    {
        readonly Dictionary<string, AssemblyDefinition> seen = new();
        public override AssemblyDefinition Resolve(AssemblyNameReference n) => Resolve(n, null);
        public override AssemblyDefinition Resolve(AssemblyNameReference n, ReaderParameters p)
        {
            if (seen.TryGetValue(n.Name, out var a)) return a;
            var b = get(n.Name) ?? throw new AssemblyResolutionException(n);
            return seen[n.Name] = AssemblyDefinition.ReadAssembly(new MemoryStream(b), new ReaderParameters { AssemblyResolver = this, InMemory = true });
        }
    }

    // get returns a DLL's bytes by simple name, or null. done receives each prepared DLL.
    // part is one DLL's name, or "!name" for all the others, or empty for everything. The result is the same either way.
    public static void Run(Func<string, byte[]> get, byte[] shimBytes, Action<string, byte[]> done, string part = "")
    {
        var resolver = new Resolver(get);
        var shim = ModuleDefinition.ReadModule(new MemoryStream(shimBytes), new ReaderParameters { AssemblyResolver = resolver, InMemory = true });
        var patches = shim.Types.Where(t => t.CustomAttributes.Any(a => a.AttributeType.Name == "PatchAttribute"))
            .ToDictionary(t => (string)t.CustomAttributes.First(a => a.AttributeType.Name == "PatchAttribute").ConstructorArguments[0].Value);
        var threads = shim.Types.First(t => t.Name == "ThreadShim"); var files = shim.Types.First(t => t.Name == "Files");
        var used = new HashSet<string>();
        var mods = Names.Where(n => part == "" || (part[0] == '!' ? n != part[1..] : n == part)).Where(n => get(n) != null).Select(n => (n, resolver.Resolve(new AssemblyNameReference(n, null)).MainModule)).ToList();
        foreach (var (name, m) in mods)
        {
            bool game = name.StartsWith("Assembly");
            foreach (var t in m.GetTypes().ToList())
            {
                patches.TryGetValue(t.FullName, out var ps);
                if (game)
                {   // lets the runner read the sprite batches directly
                    Open1(t);
                }
                foreach (var me in t.Methods.ToList())
                {
                    foreach (var a in me.CustomAttributes.Where(a => a.AttributeType.Name == "MonoPInvokeCallbackAttribute").ToList()) me.CustomAttributes.Remove(a);
                    var p = ps?.Methods.FirstOrDefault(s => Matches(s, me));
                    if (p != null) { Forward(m, me, p); used.Add(p.FullName); continue; }
                    if (me.IsAbstract || me.IsRuntime) continue;
                    if (me.IsInternalCall || me.IsPInvokeImpl || !me.HasBody) { Stub(m, me); continue; }
                    if (game) { Redirect(m, me, threads); RedirectFiles(m, me, files); }
                    if (ps?.Methods.FirstOrDefault(s => s.Name == "Before_" + me.Name && s.Parameters.Count == me.Parameters.Count + (me.IsStatic ? 0 : 1)) is { } before) { Guard(m, me, before); used.Add(before.FullName); }
                }
            }
            if (name == "Assembly-CSharp") Cooperative(m, threads);
        }
        foreach (var (name, m) in mods) { var o = new MemoryStream(); m.Write(o); done(name, o.ToArray()); }
        Unused = patches.Values.SelectMany(p => p.Methods).Where(x => x.IsPublic && !x.IsConstructor && !used.Contains(x.FullName)).Select(x => x.FullName).ToArray();
    }

    // Prepares the code of added mods, and changes the already prepared game so that they can hook into it.
    // get also knows the prepared game. mods: "folder/file.dll" and its bytes. Gives one line per mod: folder, its assemblies, why its code is left out.
    public static string RunMods(Func<string, byte[]> get, byte[] shimBytes, (string name, byte[] dll)[] mods, Action<string, byte[]> done)
    {
        var resolver = new Resolver(get); ModuleDefinition Read(byte[] b) => ModuleDefinition.ReadModule(new MemoryStream(b), new ReaderParameters { AssemblyResolver = resolver, InMemory = true });
        var shim = Read(shimBytes); var game = resolver.Resolve(new AssemblyNameReference("Assembly-CSharp", null)).MainModule; var p = new ModPatcher(mods, resolver, game);
        var threads = shim.Types.First(t => t.Name == "ThreadShim"); var files = shim.Types.First(t => t.Name == "Files");
        var made = p.Mods((m, me) => { Redirect(m, me, threads); RedirectFiles(m, me, files); });
        if (made.Count > 0)
        {
            done("HOOKS-Assembly-CSharp", p.MakeHooks(shim, resolver)); p.PatchGame(game); var o = new MemoryStream(); game.Write(o); done("Assembly-CSharp", o.ToArray());
            foreach (var g in made.GroupBy(m => m.assembly)) done(g.Key, g.First().dll); // the same library may come with several mods
        }
        return string.Join('\n', mods.Select(m => m.name.Split('/')[0]).Distinct().Select(f => $"{f}\t{string.Join(',', made.Where(m => m.folder == f).Select(m => m.assembly))}\t{string.Join(", ", p.Notes.GetValueOrDefault(f) ?? [])}"));
    }

    static void Open1(TypeDefinition t)
    {
        if (t.IsNested) t.IsNestedPublic = true; else t.IsPublic = true;
        foreach (var f in t.Fields) if (!t.Events.Any(e => e.Name == f.Name)) f.IsPublic = true;
        if (Open.Contains(t.FullName)) foreach (var me in t.Methods) if (!me.IsVirtual) me.IsPublic = true;
    }
    public static byte[] OpenUp(byte[] dll, Func<string, byte[]> get)
    {
        var m = ModuleDefinition.ReadModule(new MemoryStream(dll), new ReaderParameters { AssemblyResolver = new Resolver(get), InMemory = true }); foreach (var t in m.GetTypes()) Open1(t);
        var o = new MemoryStream(); m.Write(o); return o.ToArray();
    }

    static string Norm(TypeReference t) => t.FullName.Replace("!!0", "T");
    static bool Matches(MethodDefinition s, MethodDefinition me)
    {
        if (!s.IsPublic || s.Name != (me.Name == ".ctor" ? "ctor_" : me.Name == ".cctor" ? "cctor_" : me.Name)) return false;
        if (s.GenericParameters.Count != me.GenericParameters.Count) return false;
        int off = me.IsStatic ? 0 : 1;
        if (s.Parameters.Count == 1 && s.Parameters[0].Name == "any") return true; // reserved
        if (s.Parameters.Count != me.Parameters.Count + off) return false;
        for (int i = 0; i < me.Parameters.Count; i++)
            if (Norm(s.Parameters[i + off].ParameterType) != Norm(me.Parameters[i].ParameterType) && s.Parameters[i + off].ParameterType.FullName != "System.Object") return false;
        return true;
    }
    static void Reset(MethodDefinition me)
    {
        me.ImplAttributes = MethodImplAttributes.IL | MethodImplAttributes.Managed;
        me.IsPInvokeImpl = false; me.PInvokeInfo = null; me.Attributes &= ~MethodAttributes.PInvokeImpl;
        me.Body = new MethodBody(me) { InitLocals = true };
    }
    static void Stub(ModuleDefinition m, MethodDefinition me)
    {
        Reset(me); var il = me.Body.GetILProcessor();
        if (me.ReturnType.MetadataType != MetadataType.Void)
        {
            if (me.ReturnType.IsByReference || me.ReturnType.IsPointer) { il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Conv_U); }
            else { var v = new VariableDefinition(me.ReturnType); me.Body.Variables.Add(v); il.Emit(OpCodes.Ldloc, v); }
        }
        il.Emit(OpCodes.Ret);
    }
    static void Forward(ModuleDefinition m, MethodDefinition me, MethodDefinition p)
    {
        Reset(me); var il = me.Body.GetILProcessor();
        if (me.Name == ".ctor" && !me.DeclaringType.IsValueType)
        {
            var bt = me.DeclaringType.BaseType; var bc = bt.Resolve().Methods.FirstOrDefault(x => x.IsConstructor && !x.IsStatic && x.Parameters.Count == 0);
            if (bc != null) { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, m.ImportReference(bc)); }
        }
        foreach (var a in (me.IsStatic ? [] : new[] { me.Body.ThisParameter }).Concat(me.Parameters)) il.Emit(OpCodes.Ldarg, a);
        var r = m.ImportReference(p);
        if (me.HasGenericParameters) { var g = new GenericInstanceMethod(r); foreach (var x in me.GenericParameters) g.GenericArguments.Add(x); r = g; }
        il.Emit(OpCodes.Call, r); il.Emit(OpCodes.Ret);
    }
    static int Redirect(ModuleDefinition m, MethodDefinition me, TypeDefinition threads)
    {
        int n = 0;
        foreach (var i in me.Body.Instructions)
            if (i.Operand is MethodReference r && r.DeclaringType.FullName == "System.Threading.Thread")
            {
                var isCtor = r.Name == ".ctor";
                var s = threads.Methods.FirstOrDefault(x => x.Name == (isCtor ? "Create" : r.Name) && x.Parameters.Count == r.Parameters.Count + (r.HasThis && !isCtor ? 1 : 0)
                    && (!isCtor || x.Parameters[0].ParameterType.FullName == r.Parameters[0].ParameterType.FullName));
                if (s == null) continue;
                i.OpCode = OpCodes.Call; i.Operand = m.ImportReference(s); n++;
            }
        return n;
    }
    static void RedirectFiles(ModuleDefinition m, MethodDefinition me, TypeDefinition files)
    {
        foreach (var i in me.Body.Instructions)
            if (i.OpCode == OpCodes.Newobj && i.Operand is MethodReference { DeclaringType.FullName: "System.IO.DirectoryInfo" }) { i.OpCode = OpCodes.Call; i.Operand = m.ImportReference(files.Methods.First(x => x.Name == "DirectoryInfo_New")); }
            else if (i.Operand is MethodReference { Name: "get_Location", DeclaringType.FullName: "System.Reflection.Assembly" }) { i.OpCode = OpCodes.Call; i.Operand = m.ImportReference(files.Methods.First(x => x.Name == "Assembly_Location")); }
            else if (i.Operand is MethodReference q && (q.DeclaringType.FullName is "System.IO.File" or "System.IO.Directory" or "System.Security.Cryptography.MD5"))
            {
                var s = files.Methods.FirstOrDefault(x => x.Name == q.DeclaringType.Name + "_" + q.Name && x.Parameters.Count == q.Parameters.Count && x.Parameters.Zip(q.Parameters).All(z => z.First.ParameterType.FullName == z.Second.ParameterType.FullName));
                if (s != null) i.Operand = m.ImportReference(s);
            }
    }
    // Runs a stand-in first. When it returns false, the game's own method is skipped. Only for methods that return nothing.
    static void Guard(ModuleDefinition m, MethodDefinition me, MethodDefinition before)
    {
        var il = me.Body.GetILProcessor(); var first = me.Body.Instructions[0];
        foreach (var a in (me.IsStatic ? [] : new[] { me.Body.ThisParameter }).Concat(me.Parameters)) il.InsertBefore(first, il.Create(OpCodes.Ldarg, a));
        il.InsertBefore(first, il.Create(OpCodes.Call, m.ImportReference(before))); il.InsertBefore(first, il.Create(OpCodes.Brtrue, first)); il.InsertBefore(first, il.Create(OpCodes.Ret));
        foreach (var i in me.Body.Instructions)
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget) i.OpCode = (OpCode)typeof(OpCodes).GetField(i.OpCode.Code.ToString()[..^2]).GetValue(null);
    }
    // The world and room loaders loop on a worker thread until the main thread answers.
    // Without threads, let each loop return now and then so the main thread can get a turn.
    static void Cooperative(ModuleDefinition m, TypeDefinition threads)
    {
        foreach (var tn in new[] { "WorldLoader", "RoomPreparer" })
        {
            var me = m.GetType(tn).Methods.First(x => x.Name == "UpdateThread");
            var b = me.Body; var il = b.GetILProcessor();
            // loop head: the earliest target of a backward jump
            var head = b.Instructions.Where(i => i.Operand is Instruction t && t.Offset < i.Offset).Select(i => (Instruction)i.Operand).OrderBy(i => i.Offset).First();
            var first = il.Create(OpCodes.Call, m.ImportReference(threads.Methods.First(x => x.Name == "ShouldYield")));
            var cont = head;
            il.InsertBefore(head, first);
            il.InsertBefore(head, il.Create(OpCodes.Brfalse, cont));
            il.InsertBefore(head, il.Create(OpCodes.Ret));
            foreach (var i in b.Instructions) if (i.Operand == head && i.Offset > head.Offset) i.Operand = first;
            foreach (var i in b.Instructions) if (i.Operand is Instruction[] sw) for (int k = 0; k < sw.Length; k++) if (sw[k] == head) sw[k] = first;
        }
        foreach (var t in m.GetTypes()) foreach (var me in t.Methods) if (me.HasBody) Widen(me);
    }
    static void Widen(MethodDefinition me)
    {   // short branches may no longer reach after edits; only touched methods matter, so keep it cheap
        if (me.Name != "UpdateThread") return;
        foreach (var i in me.Body.Instructions)
            if (i.OpCode.OperandType == OperandType.ShortInlineBrTarget)
                i.OpCode = (OpCode)typeof(OpCodes).GetField(i.OpCode.Code.ToString()[..^2]).GetValue(null);
    }
}
