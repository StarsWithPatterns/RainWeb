// Rewrites the player's own Unity and game DLLs so they can run without the Unity engine.
//  1. Every native (internal call / P-Invoke) method gets a body that returns a default value.
//  2. Methods that have a replacement in Shim.dll forward to it.
//  3. Threading call sites are redirected to a cooperative version in Shim.dll.
// Usage: Patcher <managed folder> <Shim.dll> <output folder>
using Mono.Cecil;
using Mono.Cecil.Cil;

string src = args[0], shimPath = args[1], dst = args[2];
Directory.CreateDirectory(dst);
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(src);
resolver.AddSearchDirectory(Path.GetDirectoryName(shimPath));
var rp = new ReaderParameters { AssemblyResolver = resolver, InMemory = true };
var shim = ModuleDefinition.ReadModule(shimPath, rp);

// type full name -> shim class
var patches = shim.Types.Where(t => t.CustomAttributes.Any(a => a.AttributeType.Name == "PatchAttribute"))
    .ToDictionary(t => (string)t.CustomAttributes.First(a => a.AttributeType.Name == "PatchAttribute").ConstructorArguments[0].Value);
var threads = shim.Types.First(t => t.Name == "ThreadShim");
var used = new HashSet<string>();

string[] exact = { "Assembly-CSharp", "Assembly-CSharp-firstpass", "GoKit", "Rewired_Core", "Rewired.Runtime", "Rewired_Windows",
    "com.rlabrecque.steamworks.net", "GalaxyCSharp", "com.Epic.OnlineServices", "com.playeveryware.eos", "com.playeveryware.eos.core", "StovePCSDK.NET", "XblPCSandbox",
    "SonyPS4CommonDialog", "SonyPS4SaveData", "SonyPS4SavedGames", "MonoMod.RuntimeDetour", "MonoMod.Utils", "Mono.Cecil" };
foreach (var file in Directory.GetFiles(src, "*.dll"))
{
    var name = Path.GetFileNameWithoutExtension(file);
    if (!(exact.Contains(name) || name.StartsWith("Unity"))) continue;
    var m = ModuleDefinition.ReadModule(file, rp);
    int stubs = 0, fwd = 0, thr = 0;
    foreach (var t in m.GetTypes().ToList())
    {
        patches.TryGetValue(t.FullName, out var ps);
        foreach (var me in t.Methods.ToList())
        {
            foreach (var a in me.CustomAttributes.Where(a => a.AttributeType.Name == "MonoPInvokeCallbackAttribute").ToList()) me.CustomAttributes.Remove(a); // nothing native calls back
            var p = ps?.Methods.FirstOrDefault(s => Matches(s, me));
            if (p != null) { Forward(m, me, p); fwd++; used.Add(p.FullName); continue; }
            if (me.IsAbstract || me.IsRuntime) continue;
            if (me.IsInternalCall || me.IsPInvokeImpl || !me.HasBody) { Stub(m, me); stubs++; continue; }
            if (name.StartsWith("Assembly")) thr += Redirect(m, me);
        }
    }
    if (name == "Assembly-CSharp") Cooperative(m);
    m.Write(Path.Combine(dst, name + ".dll"));
    Console.WriteLine($"{name}: {stubs} native stubs, {fwd} forwarded, {thr} thread calls");
}
foreach (var p in patches.Values) foreach (var s in p.Methods.Where(x => x.IsPublic && !x.IsConstructor && !used.Contains(x.FullName))) Console.WriteLine("UNUSED shim " + s.FullName);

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
int Redirect(ModuleDefinition m, MethodDefinition me)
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
// The world and room loaders loop on a worker thread until the main thread answers.
// Without threads, let each loop return now and then so the main thread can get a turn.
void Cooperative(ModuleDefinition m)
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
        Console.WriteLine($"cooperative loop in {tn} at IL_{head.Offset:x4}");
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
