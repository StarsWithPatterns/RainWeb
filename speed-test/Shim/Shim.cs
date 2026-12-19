// Headless stand-ins for the parts of UnityEngine that live in native code.
using System.Runtime.CompilerServices;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RainWeb.Shim;

[AttributeUsage(AttributeTargets.Class)] public sealed class PatchAttribute : Attribute { public PatchAttribute(string type) { } }

public static class Env
{
    public static string StreamingAssets = "/root", Persistent = "/save";
    public static float DeltaTime = 1f / 40f; public static int Frame; public static double Clock;
    public static bool Verbose; public static int LogCount; public static int Errors;
    public static void Tick() { Frame++; Clock += DeltaTime; }
    public static void Log(string kind, object o)
    {
        LogCount++; if (kind != "log") Errors++;
        if (Verbose || (kind != "log" && Errors < 30)) Console.WriteLine($"[{kind}] {o}");
    }
}

// Worker threads, run in turns on the main thread.
public static class ThreadShim
{
    sealed class Work { public ThreadStart A; public ParameterizedThreadStart B; public object Arg; public bool Active; }
    static readonly ConditionalWeakTable<Thread, Work> map = new();
    static readonly List<(Thread t, Work w)> active = new();
    static long deadline; static int depth; static bool yielded; static int spin;
    public static Thread Create(ThreadStart a) { var t = NewThread(); map.Add(t, new Work { A = a }); return t; }
    public static Thread Create(ParameterizedThreadStart b) { var t = NewThread(); map.Add(t, new Work { B = b }); return t; }
    static Thread NewThread() => new Thread(() => { });
    public static void Start(Thread t) { if (map.TryGetValue(t, out var w)) { w.Active = true; active.Add((t, w)); Run(w); Sweep(); } }
    public static void Start(Thread t, object arg) { if (map.TryGetValue(t, out var w)) { w.Arg = arg; w.Active = true; active.Add((t, w)); Run(w); Sweep(); } }
    public static bool get_IsAlive(Thread t) => map.TryGetValue(t, out var w) && w.Active;
    public static void Abort(Thread t) { if (map.TryGetValue(t, out var w)) w.Active = false; Sweep(); }
    public static void Join(Thread t) { while (get_IsAlive(t)) Pump(); }
    public static void Sleep(int ms) { if (depth == 0) Pump(); }
    public static bool ShouldYield()
    {
        if ((++spin & 63) != 0) return false;
        if (System.Diagnostics.Stopwatch.GetTimestamp() < deadline) return false;
        return yielded = true;
    }
    static void Run(Work w)
    {
        var od = deadline; deadline = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 100;
        depth++; yielded = false;
        try { if (w.A != null) w.A(); else w.B(w.Arg); w.Active = yielded; }
        finally { depth--; yielded = false; deadline = od; }
    }
    static void Sweep() { if (depth == 0) active.RemoveAll(x => !x.w.Active); }
    public static int ActiveCount => active.Count;
    public static void Pump() { foreach (var (t, w) in active.ToArray()) if (w.Active) Run(w); Sweep(); }
}

[Patch("UnityEngine.Debug")]
public static class DebugP
{
    public static void Log(object o) => Env.Log("log", o);
    public static void Log(object o, Object c) => Env.Log("log", o);
    public static void LogWarning(object o) => Env.Log("warning", o);
    public static void LogError(object o) => Env.Log("error", o);
    public static void LogError(object o, Object c) => Env.Log("error", o);
    public static void LogException(Exception e) => Env.Log("exception", e);
    public static void LogException(Exception e, Object c) => Env.Log("exception", e);
}

[Patch("UnityEngine.Application")]
public static class ApplicationP
{
    public static string get_dataPath() => Env.StreamingAssets;
    public static string get_streamingAssetsPath() => Env.StreamingAssets;
    public static string get_persistentDataPath() => Env.Persistent;
    public static string get_version() => "1"; public static string get_unityVersion() => "2020.3.45f1";
    public static bool get_isPlaying() => true; public static bool get_isFocused() => true;
    public static RuntimePlatform get_platform() => RuntimePlatform.WindowsPlayer;
}

[Patch("UnityEngine.Time")]
public static class TimeP
{
    public static float get_deltaTime() => Env.DeltaTime; public static float get_unscaledDeltaTime() => Env.DeltaTime;
    public static float get_fixedDeltaTime() => Env.DeltaTime; public static float get_smoothDeltaTime() => Env.DeltaTime;
    public static float get_time() => (float)Env.Clock; public static float get_realtimeSinceStartup() => (float)Env.Clock;
    public static float get_unscaledTime() => (float)Env.Clock; public static float get_timeSinceLevelLoad() => (float)Env.Clock;
    public static float get_timeScale() => 1f; public static int get_frameCount() => Env.Frame;
}

[Patch("UnityEngine.Screen")]
public static class ScreenP { public static int get_width() => 1366; public static int get_height() => 768; }

[Patch("UnityEngine.SystemInfo")]
public static class SystemInfoP { public static int get_processorCount() => 1; public static string get_graphicsDeviceVersion() => "headless"; }

[Patch("UnityEngine.Object")]
public static class ObjectP
{
    internal sealed class Info { public bool Dead; public string Name = ""; public int Id; }
    static readonly ConditionalWeakTable<Object, Info> info = new(); static int next = 1;
    internal static Info Of(Object o) => info.GetValue(o, _ => new Info { Id = next++ });
    static bool Alive(Object o) => o is not null && !(anyDead && info.TryGetValue(o, out var i) && i.Dead);
    static bool anyDead;
    public static int GetInstanceID(Object o) => Of(o).Id;
    public static int GetHashCode(Object o) => RuntimeHelpers.GetHashCode(o);
    public static bool Equals(Object a, object b) => ReferenceEquals(a, b);
    public static bool CompareBaseObjects(Object a, Object b) { if (ReferenceEquals(a, b)) return true; bool x = Alive(a), y = Alive(b); return !x && !y; }
    public static bool IsNativeObjectAlive(Object o) => Alive(o);
    public static void EnsureRunningOnMainThread(Object o) { }
    public static string get_name(Object o) => Of(o).Name; public static void set_name(Object o, string v) => Of(o).Name = v;
    public static void Destroy(Object o, float t) { if (o is not null) { anyDead = true; Of(o).Dead = true; } }
    public static void DestroyImmediate(Object o, bool b) => Destroy(o, 0);
    public static string ToString(Object o) => Of(o).Name + " (" + o.GetType().Name + ")";
    public static Object[] FindObjectsOfType(Type t, bool inactive) => (Object[])Array.CreateInstance(t, 0);
    public static Object Instantiate(Object o) => o;
}

[Patch("UnityEngine.GameObject")]
public static class GameObjectP
{
    internal sealed class Info { public List<Component> Parts = new(); public Transform T; public bool Active = true; }
    static readonly ConditionalWeakTable<GameObject, Info> gos = new();
    static readonly ConditionalWeakTable<Component, GameObject> owner = new();
    internal static Info Of(GameObject g) => gos.GetValue(g, _ => new Info());
    internal static GameObject Owner(Component c) { if (!owner.TryGetValue(c, out var g)) { g = new GameObject(); Attach(g, c); } return g; }
    static void Attach(GameObject g, Component c) { Of(g).Parts.Add(c); owner.Add(c, g); }
    static Component Make(Type t) => (Component)(t.GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, Type.EmptyTypes) is { } c ? c.Invoke(null) : RuntimeHelpers.GetUninitializedObject(t));
    public static void Internal_CreateGameObject(GameObject self, string name) => ObjectP.Of(self).Name = name ?? "";
    public static Transform get_transform(GameObject g)
    {
        var i = Of(g); if (i.T is null) { i.T = (Transform)Make(typeof(Transform)); Attach(g, i.T); }
        return i.T;
    }
    public static Component AddComponent(GameObject g, Type t)
    {
        var c = Make(t); Attach(g, c);
        var aw = t.GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, Type.EmptyTypes);
        if (aw != null && c is MonoBehaviour) aw.Invoke(c, null);
        return c;
    }
    public static T AddComponent<T>(GameObject g) => (T)(object)AddComponent(g, typeof(T));
    static Component Find(GameObject g, Type t) { if (t == typeof(Transform)) return get_transform(g); foreach (var c in Of(g).Parts) if (t.IsInstanceOfType(c)) return c; return null; }
    public static Component GetComponent(GameObject g, Type t) => Find(g, t);
    public static T GetComponent<T>(GameObject g) => (T)(object)Find(g, typeof(T));
    public static void SetActive(GameObject g, bool v) => Of(g).Active = v;
    public static bool get_activeSelf(GameObject g) => Of(g).Active; public static bool get_activeInHierarchy(GameObject g) => Of(g).Active;
}

[Patch("UnityEngine.Component")]
public static class ComponentP
{
    public static GameObject get_gameObject(Component c) => GameObjectP.Owner(c);
    public static Transform get_transform(Component c) => c as Transform ?? GameObjectP.get_transform(GameObjectP.Owner(c));
    public static T GetComponent<T>(Component c) => GameObjectP.GetComponent<T>(GameObjectP.Owner(c));
    public static Component GetComponent(Component c, Type t) => GameObjectP.GetComponent(GameObjectP.Owner(c), t);
}

[Patch("UnityEngine.Transform")]
public static class TransformP
{
    sealed class S { public Vector3 P; public Vector3 L = Vector3.one; public Quaternion R = new Quaternion(0, 0, 0, 1); public Transform Parent; }
    static readonly ConditionalWeakTable<Transform, S> st = new(); static S Of(Transform t) => st.GetValue(t, _ => new S());
    public static Vector3 get_position(Transform t) => Of(t).P; public static void set_position(Transform t, Vector3 v) => Of(t).P = v;
    public static Vector3 get_localPosition(Transform t) => Of(t).P; public static void set_localPosition(Transform t, Vector3 v) => Of(t).P = v;
    public static Vector3 get_localScale(Transform t) => Of(t).L; public static void set_localScale(Transform t, Vector3 v) => Of(t).L = v;
    public static Quaternion get_rotation(Transform t) => Of(t).R; public static void set_rotation(Transform t, Quaternion v) => Of(t).R = v;
    public static Quaternion get_localRotation(Transform t) => Of(t).R; public static void set_localRotation(Transform t, Quaternion v) => Of(t).R = v;
    public static Transform GetParent(Transform t) => Of(t).Parent; public static void SetParent(Transform t, Transform p, bool w) => Of(t).Parent = p;
}

// Unity's generator is xorshift128 seeded by a small LCG.
[Patch("UnityEngine.Random")]
public static class RandomP
{
    static uint x = 1, y = 1812433254, z = 3713160357, w = 3109174145;
    public static void InitState(int seed) { x = (uint)seed; y = x * 1812433253u + 1; z = y * 1812433253u + 1; w = z * 1812433253u + 1; }
    static uint Next() { uint t = x ^ (x << 11); x = y; y = z; z = w; return w = w ^ (w >> 19) ^ t ^ (t >> 8); }
    public static float get_value() => (Next() & 0x7FFFFF) * 1.192093e-07f;
    public static float Range(float a, float b) { float v = get_value(); return v * a + (1f - v) * b; }
    public static int RandomRangeInt(int a, int b) { if (a == b) return a; uint r = Next(); return a < b ? (int)(a + r % (uint)(b - a)) : (int)(a - r % (uint)(a - b)); }
    public static void get_state_Injected(out UnityEngine.Random.State s) { s = default; ref uint p = ref Unsafe.As<UnityEngine.Random.State, uint>(ref s); p = x; Unsafe.Add(ref p, 1) = y; Unsafe.Add(ref p, 2) = z; Unsafe.Add(ref p, 3) = w; }
    public static void set_state_Injected(ref UnityEngine.Random.State s) { ref uint p = ref Unsafe.As<UnityEngine.Random.State, uint>(ref s); x = p; y = Unsafe.Add(ref p, 1); z = Unsafe.Add(ref p, 2); w = Unsafe.Add(ref p, 3); }
    public static void GetRandomUnitCircle(out Vector2 v) { float a = get_value() * 6.2831855f, r = MathF.Sqrt(get_value()); v = new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r); }
    public static Vector3 get_onUnitSphere() { float c = Range(-1f, 1f), a = get_value() * 6.2831855f, s = MathF.Sqrt(1 - c * c); return new Vector3(s * MathF.Cos(a), s * MathF.Sin(a), c); }
    public static Vector3 get_insideUnitSphere() => get_onUnitSphere() * MathF.Cbrt(get_value());
}

[Patch("UnityEngine.Mathf")]
public static class MathfP
{
    static readonly byte[] P = Build();
    static byte[] Build() { var p = new byte[512]; var r = new System.Random(1); var a = Enumerable.Range(0, 256).OrderBy(_ => r.Next()).ToArray(); for (int i = 0; i < 512; i++) p[i] = (byte)a[i & 255]; return p; }
    static float G(int h, float x, float y) { h &= 15; float u = h < 8 ? x : y, v = h < 4 ? y : h == 12 || h == 14 ? x : 0; return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v); }
    public static float PerlinNoise(float x, float y)
    {
        x = MathF.Abs(x); y = MathF.Abs(y); int X = (int)x & 255, Y = (int)y & 255; x -= (int)x; y -= (int)y;
        float u = x * x * x * (x * (x * 6 - 15) + 10), v = y * y * y * (y * (y * 6 - 15) + 10); int A = P[X] + Y, B = P[X + 1] + Y;
        float a = G(P[P[A]], x, y), b = G(P[P[B]], x - 1, y), c = G(P[P[A + 1]], x, y - 1), d = G(P[P[B + 1]], x - 1, y - 1);
        float n = (a + (b - a) * u) + ((c + (d - c) * u) - (a + (b - a) * u)) * v; return (n + 0.69f) / 1.483f;
    }
    public static int ClosestPowerOfTwo(int v) { int n = NextPowerOfTwo(v); return n - v > v - n / 2 ? n / 2 : n; }
    public static bool IsPowerOfTwo(int v) => (v & (v - 1)) == 0;
    public static int NextPowerOfTwo(int v) => (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)v);
}

[Patch("UnityEngine.Vector3")]
public static class Vector3P
{
    public static Vector3 Slerp(Vector3 a, Vector3 b, float t) => SlerpUnclamped(a, b, t < 0 ? 0 : t > 1 ? 1 : t);
    public static Vector3 SlerpUnclamped(Vector3 a, Vector3 b, float t)
    {
        float la = a.magnitude, lb = b.magnitude; if (la < 1e-5f || lb < 1e-5f) return a + (b - a) * t;
        float len = la + (lb - la) * t, d = (a.x * b.x + a.y * b.y + a.z * b.z) / (la * lb);
        if (d > 0.99999f) return a + (b - a) * t;
        if (d < -0.99999f) { var n = MathF.Abs(a.z) < la * 0.7f ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0); var ax = Vector3.Cross(a, n).normalized; var per = Vector3.Cross(ax, a / la); float g = t * MathF.PI; return (a / la * MathF.Cos(g) + per * MathF.Sin(g)) * len; }
        float o = MathF.Acos(d), s = MathF.Sin(o); return (a / la * (MathF.Sin((1 - t) * o) / s) + b / lb * (MathF.Sin(t * o) / s)) * len;
    }
}

[Patch("UnityEngine.Quaternion")]
public static class QuaternionP
{
    static System.Numerics.Quaternion N(Quaternion q) => new(q.x, q.y, q.z, q.w);
    static Quaternion U(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    public static Quaternion AngleAxis(float a, Vector3 v) { v = v.normalized; return U(System.Numerics.Quaternion.CreateFromAxisAngle(new(v.x, v.y, v.z), a * MathF.PI / 180f)); }
    public static Quaternion Inverse(Quaternion q) => U(System.Numerics.Quaternion.Inverse(N(q)));
    public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => U(System.Numerics.Quaternion.Slerp(N(a), N(b), Math.Clamp(t, 0, 1)));
    public static Quaternion Lerp(Quaternion a, Quaternion b, float t) => U(System.Numerics.Quaternion.Lerp(N(a), N(b), Math.Clamp(t, 0, 1)));
    public static Quaternion Internal_FromEulerRad(Vector3 e) => U(System.Numerics.Quaternion.CreateFromYawPitchRoll(e.y, e.x, e.z));
    public static Vector3 Internal_ToEulerRad(Quaternion q)
    {
        float sx = 2 * (q.w * q.x - q.y * q.z); sx = Math.Clamp(sx, -1, 1);
        return new Vector3(MathF.Asin(sx), MathF.Atan2(2 * (q.w * q.y + q.z * q.x), 1 - 2 * (q.x * q.x + q.y * q.y)), MathF.Atan2(2 * (q.w * q.z + q.x * q.y), 1 - 2 * (q.x * q.x + q.z * q.z)));
    }
    public static Quaternion FromToRotation(Vector3 a, Vector3 b) { a = a.normalized; b = b.normalized; var c = Vector3.Cross(a, b); return U(System.Numerics.Quaternion.Normalize(new(c.x, c.y, c.z, 1 + a.x * b.x + a.y * b.y + a.z * b.z))); }
}

[Patch("UnityEngine.Shader")]
public static class ShaderP
{
    static readonly Dictionary<string, int> ids = new();
    public static Shader Find(string n) => (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader));
    public static int PropertyToID(string n) { if (!ids.TryGetValue(n, out var i)) ids[n] = i = ids.Count + 1; return i; }
}

[Patch("UnityEngine.Texture")]
public static class TextureP
{
    internal sealed class S { public int W = 64, H = 64; }
    static readonly ConditionalWeakTable<Texture, S> st = new(); internal static S Of(Texture t) => st.GetValue(t, _ => new S());
    public static bool get_isReadable(Texture t) => true;
    public static int get_width(Texture t) => Of(t).W; public static int get_height(Texture t) => Of(t).H;
}
[Patch("UnityEngine.Texture2D")]
public static class Texture2DP
{
    static void S(Texture2D t, int w, int h) { var s = TextureP.Of(t); s.W = w; s.H = h; }
    public static void ctor_(Texture2D t, int w, int h) => S(t, w, h);
    public static void ctor_(Texture2D t, int w, int h, TextureFormat f, bool m) => S(t, w, h);
    public static void ctor_(Texture2D t, int w, int h, TextureFormat f, bool m, bool l) => S(t, w, h);
    public static Color GetPixel(Texture2D t, int x, int y) => default;
    public static bool get_isReadable(Texture2D t) => true;
    public static Color[] GetPixels(Texture2D t, int x, int y, int w, int h, int m) => new Color[w * h];
    public static Color[] GetPixels(Texture2D t, int x, int y, int w, int h) => new Color[w * h];
    public static Color[] GetPixels(Texture2D t) => new Color[TextureP.Of(t).W * TextureP.Of(t).H];
    public static Texture2D get_whiteTexture() => new Texture2D(4, 4); public static Texture2D get_blackTexture() => new Texture2D(4, 4);
    public static void SetPixel(Texture2D t, int x, int y, Color c) { }
    public static void SetPixels(Texture2D t, Color[] c) { }
    public static void Apply(Texture2D t) { } public static void Apply(Texture2D t, bool a) { } public static void Apply(Texture2D t, bool a, bool b) { }
}
[Patch("UnityEngine.RenderTexture")]
public static class RenderTextureP
{
    public static void ctor_(RenderTexture t, int w, int h, int d) { var s = TextureP.Of(t); s.W = w; s.H = h; }
    public static void ctor_(RenderTexture t, int w, int h, int d, RenderTextureFormat f) { var s = TextureP.Of(t); s.W = w; s.H = h; }
}
[Patch("UnityEngine.Camera")]
public static class CameraP
{
    static Camera main;
    public static Camera get_main() => main ??= new GameObject("Camera").AddComponent<Camera>();
    public static UnityEngine.Rendering.CommandBuffer[] GetCommandBuffers(Camera c, UnityEngine.Rendering.CameraEvent e) => Array.Empty<UnityEngine.Rendering.CommandBuffer>();
}
