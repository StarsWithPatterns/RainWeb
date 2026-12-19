// Starts the game at its main menu, advances it with real time and hands its sprite batches and sounds to the page.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using RainWeb.Shim;
using RWCustom;
using UnityEngine;

namespace RainWeb;

// Implemented in site/game/renderer.js.
static partial class Page
{
    [JSImport("upload", "rainweb")] public static partial void Upload(int id, int w, int h, int flags, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba);
    [JSImport("layer", "rainweb")] public static partial void Layer(string shader, string keywords, int texture, [JSMarshalAs<JSType.MemoryView>] Span<byte> xyz, [JSMarshalAs<JSType.MemoryView>] Span<byte> uv, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba, [JSMarshalAs<JSType.MemoryView>] Span<byte> indices);
    [JSImport("global", "rainweb")] public static partial void Global(string name, double x, double y, double z, double w);
    [JSImport("globalArray", "rainweb")] public static partial void GlobalArray(string name, [JSMarshalAs<JSType.MemoryView>] Span<byte> values);
    [JSImport("globalTexture", "rainweb")] public static partial void GlobalTexture(string name, int texture);
    [JSImport("keyword", "rainweb")] public static partial void Keyword(string name, bool on);
    [JSImport("sound", "rainweb")] public static partial void Sound(string commands);
    [JSImport("keepPack", "rainweb")] public static partial void KeepPack(string stamp, [JSMarshalAs<JSType.MemoryView>] Span<byte> pack);
    [JSImport("save", "rainweb")] public static partial void Save(string file, string text);
    [JSImport("ask", "rainweb")] public static partial void Ask(string what);
    [JSImport("open", "rainweb")] public static partial int Open(int file);
    [JSImport("read", "rainweb")] public static partial void Read([JSMarshalAs<JSType.MemoryView>] Span<byte> into);
}

public static class Runner
{
    static RainWorld rw; static int errors; static int rainIn = -1; static bool alive, theme;
    static readonly bool browser = OperatingSystem.IsBrowser();

    public static void AddTexture(string path, int w, int h, byte[] rgba) { var t = new Texture2D(w, h); Tex.LoadRaw(t, w, h, rgba); ResourcesP.Textures[path] = t; }
    public static void AddText(string path, string text) => ResourcesP.Texts[path] = text;
    public static void SetMods(string list) => Plugins.Set(list);
    public static void News(string text) => AddMods.News = text;
    public static void AddClips(string list) => Sound.AddClips(list);
    public static void AddSave(string file, string text) { if (file.StartsWith("disk/")) disk[file[5..]] = text; else WebSave.Load(file, text); }
    static readonly Dictionary<string, string> disk = new();
    // What an earlier visit made by merging mods, so that it does not have to happen again.
    public static void AddPack(string stamp, byte[] pack) { packStamp = stamp; merged = pack; }
    static string packStamp; static byte[] merged; public static Action<string, byte[]> KeepPack = (_, _) => { };
    public static void SetFiles(string list)
    {
        Files.SetIndex(list);
        Files.Read = id => { var b = new byte[Page.Open(id)]; if (b.Length > 0) Page.Read(b); return b; };
        ModdingMenuP.Ask = what => { if (what == "restart") KeepMods(true); Page.Ask(what); };
        WebSave.Keep = Page.Save; Files.Keep = (name, text) => Page.Save("disk/" + name, text);
    }

    public static void Boot(string root, string save, Action<string> log)
    {
        Env.Sink = log; Env.StreamingAssets = root; Env.Persistent = save; Directory.CreateDirectory(save); Directory.CreateDirectory(root);
        foreach (var (name, text) in disk) Files.Restore(name, text);
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        UnityEngine.Random.InitState(Environment.TickCount);
        rw = new RainWorld(); Custom.rainWorld = rw;
        try { rw.Awake(); } catch (NullReferenceException) { } // its last step sets up controllers, which do not exist here
        RainWorld.MainThread = Thread.CurrentThread; Custom.InitializeRootFolderDirectory();
        rw.assetBundlesInitialized = true;
        var f = new Futile(); Futile.instance = f;
        f._cameraImage = (UnityEngine.UI.RawImage)RuntimeHelpers.GetUninitializedObject(typeof(UnityEngine.UI.RawImage));
        var fp = new FutileParams(true, true, true, true); fp.AddResolutionLevel(1366f, 1f, 1f, ""); fp.origin = new Vector2(0, 0); f.Init(fp);
        rw.persistentData = new PersistentData(rw); rw.options = new Options(rw); rw.inGameTranslator = new InGameTranslator(rw);
        rw.options.optionsFile = new WebSave("options"); rw.options.optionsFileCanSave = true; rw.options.LoadOptions(); rw.options.Load();
        rw.options.dlcTutorialShown = rw.options.remixTutorialShown = true;
        // Steam only puts the expansion in the folder of someone who owns it.
        if (Files.Directory_Exists(Path.Combine(root, "mods", "moreslugcats", "world")) && !rw.dlcsInstalled.Contains("downpour")) rw.dlcsInstalled.Add("downpour");
        rw.inGameTranslator.LoadShortStrings();
        RainWorld.worldVersion = int.Parse(Files.File_ReadAllText(Path.Combine(root, "world", "worldversion.txt")).Trim());
        RainWorld.LoadIndexMapsIntoMemory(RainWorld.worldVersion);
        rw.rewiredDelegateFunc = (_, _) => { };
        Files.InUse = folder => rw.options.enabledMods.Any(id => Files.FolderOf(id) == folder);
        if (merged != null && packStamp == Files.Stamp()) Files.Rewrite(merged); else merged = null;
        rw.options.lastGameVersion ??= RainWorld.GAME_VERSION_STRING; // without it, the game takes this for an update and switches RainWeb off
        PlayerP.Throw = Aim.Thrown; RainWebMod.Install(); ModManager.RefreshModsLists(rw); ExtEnumInitializer.InitTypes(); Plugins.Start();
        rw.ProcessManagerInitializsation(); rw.started = true; ProcessManager.fontHasBeenLoaded = true; // pop-ups wait for this
        if (ModManager.ActiveMods.Count > 0)
        {
            if (merged == null) { rw.progression ??= new PlayerProgression(rw, true, false); Merge(); rw.progression = null; }
            foreach (var step in new Action[] { rw.LoadModResources, rw.PreModsInit, rw.OnModsInit, rw.PostModsInit }) Plugins.Try(step); rw.options.Load(); // names that belong to mods can be read now
        }
        else { rw.PreModsInit(); rw.PostModsInit(); }
        merged = null; StaticWorld.InitStaticWorld();
        rw.progression ??= new PlayerProgression(rw, true, false); KeepSave(); rw.ReadTokenCache();
        new GameObject("sounds").AddComponent(typeof(AudioSourcePool)); rw.processManager.InitSoundLoader(); rw.processManager.soundLoader.Update();
    }
    // The game combines the files of its enabled mods when they are switched on. Do it again when that result is missing.
    static void Merge()
    {
        var a = new ModManager.ModApplyer(rw.processManager, ModManager.InstalledMods.Select(m => m.enabled).ToList(), ModManager.InstalledMods.Select(m => m.loadOrder).ToList());
        a.Start(true); for (int i = 0; i < 100000 && !a.IsFinished(); i++) { ThreadShim.Pump(); a.Update(); }
        if (!a.WasSuccessful()) Env.Log("error", "mods could not be combined: " + a.applyError);
        rw.processManager.enableModsOnProcessSwitch = rw.processManager.disableModsOnProcessSwitch = null;
        // The list of where the collectible tokens are, one file for each region.
        var todo = AssetManager.ResolveFilePath(Path.Combine("World", "IndexMaps", "recomputetokencache.txt")); if (!Files.File_Exists(todo)) return;
        rw.ClearTokenCacheInMemory(); foreach (var region in Files.File_ReadAllLines(AssetManager.ResolveFilePath(Path.Combine("World", "regions.txt")))) rw.BuildTokenCache(true, region);
        Files.File_Delete(todo);
    }
    static void KeepMods(bool now = false)
    {
        var pm = rw.processManager; if (!ModApplyerP.Changed || !now && (pm.currentMainLoop is Menu.ModdingMenu || pm.enableModsOnProcessSwitch != null || pm.upcomingProcess != null)) return;
        ModApplyerP.Changed = false; var pack = Files.Written(); if (browser) Page.KeepPack(Files.Stamp(), pack); else KeepPack(Files.Stamp(), pack);
    }
    // Gives the game a save file to work with whenever it starts a new progression.
    static void KeepSave()
    {
        var p = rw.progression; if (p == null || p.saveFileDataInMemory != null) return;
        var file = new WebSave(rw.options.GetSaveFileName_SavOrExp()); if (!file.Contains("save")) file.Set("save", "", 0);
        p.saveFileDataInMemory = file; p.requestLoad = false; p.LoadProgression();
        // The game only saves when the mods are the same as when the save was loaded, and says nothing when it refuses.
        p.SyncLoadModState();
        if (!p.progressionLoaded) { p.progressionLoadedResult = PlayerProgression.ProgressionLoadResult.SUCCESS_LOAD_EXISTING_FILE; p.progressionLoaded = true; }
    }

    // LOW, MEDIUM or HIGH, or empty to leave the game's own setting alone.
    public static void Quality(string level) { if (level != "") rw.options.quality = new Options.Quality(level); rw.InitGlobalShaderKeywords(); }

    // "remix" opens the Remix menu. An empty name opens the main menu. Otherwise slugcat starts in that room. For testing, "SU_A22@30" makes the rain come in 30 seconds.
    public static void Start(string room)
    {
        var pm = rw.processManager; rw.setup = RainWorld.LoadSetupValues(true); errors = 0; alive = true; Env.QuitRequested = false;
        rainIn = room.Split('@') is [_, var wait] && int.TryParse(wait, out var n) ? n : -1; room = room.Split('@')[0];
        var target = room == "" ? ProcessManager.ProcessID.MainMenu : room == "remix" ? ProcessManager.ProcessID.ModdingMenu : ProcessManager.ProcessID.Game;
        if (target == ProcessManager.ProcessID.Game) { pm.menuSetup.startGameCondition = ProcessManager.MenuSetup.StoryGameInitCondition.RegionSelect; pm.menuSetup.regionSelectRoom = room; }
        else theme = pm.musicPlayer?.song == null; // the title music belongs to the opening credits, which are skipped
        if (pm.dialog != null) pm.StopSideProcess(pm.dialog); // an open pop-up would hold everything up
        if (pm.currentMainLoop != null) { pm.RequestMainProcessSwitch(target, 0f); return; }
        pm.PreSwitchMainProcess(target); pm.PostSwitchMainProcess(target); // nothing to fade out of yet
    }

    public static void Input(string codes, double x, double y, int buttons, double wheel)
    {
        var was = Keys.Mouse; Keys.Set(Aim.Clicks(codes, (float)x, (float)y, buttons), (float)x, (float)y, buttons, (float)wheel);
        // The game waits for a first click before it follows the mouse. Moving it is enough here, so that click is not lost.
        if (x >= 0 && was != Keys.Mouse && codes == "" && rw?.processManager is { } pm) pm.menuesMouseMode = true;
    }

    // Advances the game and draws once. A slow computer runs slowly instead of falling ever further behind. Returns false once the player quits.
    public static bool Frame(double ms)
    {
        if (!alive) return true;
        Env.Advance((float)Math.Clamp(ms / 1000, 0.001, 0.075));
        if (rainIn >= 0 && rw.processManager.currentMainLoop is RainWorldGame { world.rainCycle: { } cycle }) { cycle.timer = Math.Max(0, cycle.cycleLength - rainIn * 40); rainIn = -1; }
        // Unity logs an error inside an update and carries on with the next one. Do the same.
        try { ThreadShim.Pump(); KeepSave(); KeepMods(); ModManager.NonPrepackagedModsInstalled = false; rw.Update(); Plugins.Update(); RainWebMod.Update(rw); if (theme && rw.processManager.musicPlayer is { } music) { theme = false; music.RequestIntroRollMusic(); } } catch (Exception e) { if (errors++ < 10) Env.Log("exception", e); }
        try { Futile.instance.Update(); Futile.instance.LateUpdate(); Submit(); } catch (Exception e) { if (errors++ < 10) Env.Log("exception", e); }
        if (browser && Sound.Flush() is { } commands) Page.Sound(commands);
        return !Env.QuitRequested;
    }

    static int Ready(Texture t)
    {
        if (t is null) return 0;
        var s = Tex.Of(t);
        if (s.Dirty && t is Texture2D)
        {
            s.Dirty = false;
            if (browser) Page.Upload(s.Id, s.W, s.H, (s.Filter == FilterMode.Point ? 1 : 0) | (s.Wrap == TextureWrapMode.Repeat ? 2 : 0), MemoryMarshal.AsBytes(s.Pixels.AsSpan()));
        }
        return s.Id;
    }

    static readonly Dictionary<int, int> sent = new();
    static void Submit()
    {
        if (browser)
        {
            foreach (var id in ShaderP.Changed) { var v = ShaderP.Values[id]; Page.Global(ShaderP.Name(id), v.x, v.y, v.z, v.w); }
            foreach (var id in ShaderP.ChangedArrays) Page.GlobalArray(ShaderP.Name(id), MemoryMarshal.AsBytes(ShaderP.Arrays[id].AsSpan()));
            foreach (var (k, on) in ShaderP.Switched) Page.Keyword(k, on);
        }
        ShaderP.Changed.Clear(); ShaderP.ChangedArrays.Clear(); ShaderP.Switched.Clear();
        foreach (var (id, texture) in ShaderP.Textures)
        {
            int t = Ready(texture); if (sent.TryGetValue(id, out var was) && was == t) continue;
            sent[id] = t; if (browser) Page.GlobalTexture(ShaderP.Name(id), t);
        }
        for (int i = 0; i < Futile.GetStageCount(); i++)
            foreach (var r in Futile.GetStageAt(i)._renderer._allRenderables)
                if (r is FFacetRenderLayer l && l._vertices.Length > 0)
                {
                    int t = Ready(l._atlas._texture); if (!browser) continue;
                    Page.Layer(ShaderP.NameOf(l._shader.shader), l._shader.keywords is { Length: > 0 } k ? string.Join(' ', k) : "", t, MemoryMarshal.AsBytes(l._vertices.AsSpan()), MemoryMarshal.AsBytes(l._uvs.AsSpan()), MemoryMarshal.AsBytes(l._colors.AsSpan()), MemoryMarshal.AsBytes(l._triangles.AsSpan()));
                }
    }

    public static string Status()
    {
        var m = rw?.processManager?.currentMainLoop; var g = m as RainWorldGame; var p = g?.FirstRealizedPlayer;
        return $"{m?.ID?.value ?? "loading"}|{g?.cameras[0]?.room?.abstractRoom.name}|{(p == null ? "" : p.dead ? "dead" : "alive")}|{errors}|{(g?.pauseMenu != null || rw?.processManager?.dialog != null ? 1 : 0)}";
    }
}
