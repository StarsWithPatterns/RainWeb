// The part of the runner that ships with the site. It holds no reference to the game: it receives the
// player's own DLLs from the page, prepares them in memory, then loads Runner, which starts the game.
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Loader;

public static partial class Host
{
    static readonly Dictionary<string, byte[]> given = new(StringComparer.OrdinalIgnoreCase), ready = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Assembly> loaded = new(StringComparer.OrdinalIgnoreCase);
    static Action<string, byte[]> addFile; static Action<string, int, int, byte[]> addTexture; static Action<string, string> addText;
    static Action<string, string, Action<string>> boot; static Action<string> start; static Func<double, int, int> frame; static Func<string> status;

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

    [JSExport] public static void Prepare()
    {
        AssemblyLoadContext.Default.Resolving += (_, n) => Find(n.Name);
        var shim = Own("Shim"); Func<string, byte[]> get = n => n == "Shim" ? shim : given.GetValueOrDefault(n); Action<string, byte[]> done = (n, b) => ready[n] = b;
        Find("Patch").GetType("RainWeb.GamePatcher").GetMethod("Run").Invoke(null, [get, shim, done]);
        given.Clear();
        var t = Find("Runner").GetType("RainWeb.Runner");
        T Bind<T>(string n) where T : Delegate => t.GetMethod(n).CreateDelegate<T>();
        addFile = Bind<Action<string, byte[]>>("AddFile"); addTexture = Bind<Action<string, int, int, byte[]>>("AddTexture"); addText = Bind<Action<string, string>>("AddText");
        boot = Bind<Action<string, string, Action<string>>>("Boot"); start = Bind<Action<string>>("Start"); frame = Bind<Func<double, int, int>>("Frame"); status = Bind<Func<string>>("Status");
    }
    [JSExport] public static void AddFile(string path, byte[] data) => addFile("/root/" + path, data);
    [JSExport] public static void AddTexture(string path, int w, int h, byte[] rgba) => addTexture(path, w, h, rgba);
    [JSExport] public static void AddText(string path, string text) => addText(path, text);
    [JSExport] public static void Boot() => boot("/root", "/save", s => Console.WriteLine(s));
    [JSExport] public static void Start(string room) => start(room);
    [JSExport] public static int Frame(double ms, int keys) => frame(ms, keys);
    [JSExport] public static string Status() => status();
}
