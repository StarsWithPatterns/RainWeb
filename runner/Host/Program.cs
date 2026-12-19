// The part of the runner that ships with the site. It holds no reference to the game: it receives the
// player's own DLLs from the page, prepares them in memory, then loads Runner, which starts the game.
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Loader;

public static partial class Host
{
    static readonly Dictionary<string, byte[]> given = new(StringComparer.OrdinalIgnoreCase), ready = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Assembly> loaded = new(StringComparer.OrdinalIgnoreCase);
    static Action<string, int, int, byte[]> addTexture; static Action<string, string> addText, addSave; static Action<string> setFiles, setMods, addClips, quality; static Action<string, byte[]> addPack;
    static Action<string, string, Action<string>> boot; static Action<string> start, news; static Func<double, bool> frame; static Func<string> status; static Action<string, double, double, int, double> input;

    public static void Main() { }

    static byte[] Own(string name)
    {
        using var s = typeof(Host).Assembly.GetManifestResourceStream(name); if (s == null) return null;
        var b = new byte[s.Length]; s.ReadExactly(b); return b;
    }
    static Assembly Find(string name)
    {
        if (loaded.TryGetValue(name, out var a)) return a;
        var b = ready.TryGetValue(name, out var r) ? r : name == "Mono.Cecil" ? given.GetValueOrDefault(name) : Own(name);
        if (b == null) return null;
        ready.Remove(name);
        return loaded[name] = AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(b));
    }

    [JSExport] public static void AddDll(string name, byte[] data) => given[name] = data;

    // Prepares the game's DLLs, or a part of them, and gives their names. Take hands one over, so that it can be kept.
    [JSExport] public static string Prepare(string part)
    {
        AssemblyLoadContext.Default.Resolving += (_, n) => Find(n.Name);
        var shim = Own("Shim"); Func<string, byte[]> get = n => n == "Shim" ? shim : given.GetValueOrDefault(n); Action<string, byte[]> done = (n, b) => ready[n] = b;
        Find("Patch").GetType("RainWeb.GamePatcher").GetMethod("Run").Invoke(null, [get, shim, done, part]);
        return string.Join('\n', ready.Keys);
    }
    // Prepares added mods that have code, after the prepared game was handed back with AddReady. Only what changed is left for Take.
    static readonly List<(string, byte[])> mods = new();
    [JSExport] public static void AddMod(string name, byte[] data) => mods.Add((name, data));
    [JSExport] public static string PrepareMods()
    {
        AssemblyLoadContext.Default.Resolving += (_, n) => n.Name is "Mono.Cecil" or "Patch" ? Find(n.Name) : null;
        var shim = Own("Shim"); var game = new Dictionary<string, byte[]>(ready, StringComparer.OrdinalIgnoreCase); ready.Clear();
        Func<string, byte[]> get = n => n switch { "Shim" => shim, "BepInEx" => Own(n), _ => game.GetValueOrDefault(n) ?? given.GetValueOrDefault(n) }; Action<string, byte[]> done = (n, b) => ready[n] = b;
        return (string)Find("Patch").GetType("RainWeb.GamePatcher").GetMethod("RunMods").Invoke(null, [get, shim, mods.ToArray(), done]);
    }
    [JSExport] public static string Ready() => string.Join('\n', ready.Keys);
    [JSExport] public static byte[] Take(string name) { ready.Remove(name, out var b); return b; }
    // Changes whenever the runner does. Code prepared by another version cannot be used.
    [JSExport] public static string Version()
    {
        using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var n in new[] { "Patch", "Shim", "BepInEx", "Runner" }) h.AppendData(Own(n)); return Convert.ToHexString(h.GetHashAndReset());
    }
    [JSExport] public static void AddReady(string name, byte[] data) => ready[name] = data;

    // Loads the prepared DLLs.
    [JSExport] public static void Load()
    {
        AssemblyLoadContext.Default.Resolving += (_, n) => Find(n.Name);
        var t = Find("Runner").GetType("RainWeb.Runner");
        T Bind<T>(string n) where T : Delegate => t.GetMethod(n).CreateDelegate<T>();
        setFiles = Bind<Action<string>>("SetFiles"); setMods = Bind<Action<string>>("SetMods"); news = Bind<Action<string>>("News"); quality = Bind<Action<string>>("Quality"); addPack = Bind<Action<string, byte[]>>("AddPack"); addClips = Bind<Action<string>>("AddClips"); addSave = Bind<Action<string, string>>("AddSave"); addTexture = Bind<Action<string, int, int, byte[]>>("AddTexture"); addText = Bind<Action<string, string>>("AddText");
        boot = Bind<Action<string, string, Action<string>>>("Boot"); start = Bind<Action<string>>("Start"); frame = Bind<Func<double, bool>>("Frame"); input = Bind<Action<string, double, double, int, double>>("Input"); status = Bind<Func<string>>("Status");
    }
    [JSExport] public static void SetFiles(string list) => setFiles(list);
    [JSExport] public static void SetMods(string list) => setMods(list);
    [JSExport] public static void News(string text) => news(text);
    [JSExport] public static void AddClips(string list) => addClips(list);
    [JSExport] public static void AddSave(string file, string text) => addSave(file, text);
    [JSExport] public static void AddPack(string stamp, byte[] pack) => addPack(stamp, pack);
    [JSExport] public static void Quality(string level) => quality(level);
    [JSExport] public static void AddTexture(string path, int w, int h, byte[] rgba) => addTexture(path, w, h, rgba);
    [JSExport] public static void AddText(string path, string text) => addText(path, text);
    [JSExport] public static void Boot() => boot("/game/streamingassets", "/save", s => Console.WriteLine(s));
    [JSExport] public static void Start(string room) => start(room);
    [JSExport] public static void Input(string codes, double x, double y, int buttons, double wheel) => input(codes, x, y, buttons, wheel);
    [JSExport] public static bool Frame(double ms) => frame(ms);
    [JSExport] public static string Status() => status();
}
