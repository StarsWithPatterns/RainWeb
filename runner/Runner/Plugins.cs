// Mods that the player added: the button for it in the Remix menu, and starting the code that some of them have.
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using RainWeb.Shim;
using UnityEngine;

namespace RainWeb;

public static class AddMods
{
    public static string News; // what to tell the player when the Remix menu opens
    public static void Open(Menu.ModdingMenu m)
    {
        m.pages[0].subObjects.Add(new Menu.SimpleButton(m, m.pages[0], "ADD MOD AS ZIP", ModdingMenuP.AddZip, new Vector2(20, 722), new Vector2(150, 30)));
    }
    public static void Update(Menu.ModdingMenu m)
    {
        if (News == null || m.manager.dialog != null || m.manager.upcomingProcess != null) return;
        var text = Wrap(News, 64); News = null;
        m.manager.ShowDialog(new Menu.DialogNotify(text, new Vector2(520, 90 + 18 * text.Split('\n').Length), m.manager, () => { }));
    }
    static string Wrap(string text, int width)
    {
        var o = new List<string>();
        foreach (var l in text.Split('\n')) { var now = ""; foreach (var w in l.Split(' ')) if (now.Length > 0 && now.Length + w.Length >= width) { o.Add(now); now = w; } else now += (now == "" ? "" : " ") + w; o.Add(now); }
        return string.Join('\n', o);
    }
}

public static class Plugins
{
    sealed record Added(string Folder, string[] Assemblies, string Note);
    static readonly List<Added> added = new();
    // One line for each added mod: its folder, its assemblies, and why its code was left out.
    public static void Set(string list)
    {
        foreach (var l in list.Split('\n')) if (l.Split('\t') is [var folder, var dlls, var note]) { Files.Added.Add(folder); added.Add(new(folder, dlls.Split(',', StringSplitOptions.RemoveEmptyEntries), note)); foreach (var d in added[^1].Assemblies) Files.Places[d] = $"{Env.StreamingAssets}/mods/{folder}/plugins/{d}.dll"; }
    }

    sealed class Part(MonoBehaviour it)
    {
        public readonly MonoBehaviour It = it; public bool Started; public int Errors;
        public readonly Action Start = Find(it, "Start"), Update = Find(it, "Update"), Late = Find(it, "LateUpdate"), Fixed = Find(it, "FixedUpdate");
    }
    static readonly List<Part> parts = new(); static double fixedAt;
    static Action Find(MonoBehaviour it, string name)
    {
        for (var t = it.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            if (t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, Type.EmptyTypes) is { } m && m.ReturnType == typeof(void)) return m.CreateDelegate<Action>(it);
        return null;
    }
    static void Adopt(Component c)
    {
        if (c is not MonoBehaviour b || !Files.Places.ContainsKey(c.GetType().Assembly.GetName().Name)) return;
        parts.Add(new Part(b)); if (Find(b, "OnEnable") is { } on) Try(on);
    }
    // A mod that fails must not take the game down with it.
    public static void Try(Action a) { try { a(); } catch (Exception e) { Env.Log("exception", e); } }

    public static void Start()
    {
        var on = ModManager.ActiveMods.Select(m => Path.GetFileName(m.path).ToLowerInvariant()).ToList(); var found = new List<PluginInfo>(); var types = new Dictionary<PluginInfo, Type>();
        foreach (var mod in added.Where(a => on.Contains(a.Folder)).OrderBy(a => on.IndexOf(a.Folder))) foreach (var name in mod.Assemblies)
        {
            Type[] all; try { all = Assembly.Load(name).GetTypes(); } catch (ReflectionTypeLoadException e) { all = e.Types.Where(t => t != null).ToArray(); Env.Log("warning", $"{name}: {e.LoaderExceptions.FirstOrDefault()?.Message}"); } catch (Exception e) { Env.Log("exception", e); continue; }
            foreach (var t in all.Where(t => !t.IsAbstract && typeof(BaseUnityPlugin).IsAssignableFrom(t)))
                try
                {
                    if (t.GetCustomAttribute<BepInPlugin>() is not { } about) continue;
                    var info = new PluginInfo { Metadata = about, Location = Files.Places[name], Dependencies = t.GetCustomAttributes<BepInDependency>().ToList() }; found.Add(info); types[info] = t;
                }
                catch (Exception e) { Env.Log("exception", e); }
        }
        if (found.Count == 0) return;
        GameObjectP.Added = Adopt; var home = Chainloader.ManagerObject = new GameObject("BepInEx_Manager"); var done = new HashSet<string>();
        void Begin(PluginInfo p)
        {
            if (!done.Add(p.Metadata.GUID)) return;
            foreach (var d in p.Dependencies)
            {
                if (found.FirstOrDefault(f => f.Metadata.GUID == d.DependencyGUID) is { } need) Begin(need);
                else if (d.Flags.HasFlag(BepInDependency.DependencyFlags.HardDependency)) { Env.Log("error", $"{p.Metadata.Name} needs {d.DependencyGUID}, which is not there"); return; }
            }
            BaseUnityPlugin.Starting = p; Chainloader.PluginInfos[p.Metadata.GUID] = p;
            try { home.AddComponent(types[p]); Env.Sink($"mod code started: {p}"); } catch (Exception e) { Chainloader.PluginInfos.Remove(p.Metadata.GUID); Env.Log("exception", e); }
            BaseUnityPlugin.Starting = null;
        }
        foreach (var p in found) Begin(p);
    }

    static void Run(Part p, Action a)
    {
        if (a == null || p.Errors > 20 || !p.It.enabled) return;
        try { a(); } catch (Exception e) { if (p.Errors++ < 3) Env.Log("exception", e); }
    }
    // What Unity does for every part, once a frame.
    public static void Update()
    {
        if (parts.Count == 0) return; parts.RemoveAll(p => p.It == null); var now = parts.ToArray();
        foreach (var p in now) if (!p.Started) { p.Started = true; Run(p, p.Start); }
        for (int i = 0; fixedAt < Env.Clock; fixedAt += 0.025, i++) if (i < 4) foreach (var p in now) Run(p, p.Fixed);
        foreach (var p in now) Run(p, p.Update);
        foreach (var p in now) Run(p, p.Late);
    }
}
