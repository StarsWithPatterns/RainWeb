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
    [JSImport("layer", "rainweb")] public static partial void Layer(string shader, int texture, [JSMarshalAs<JSType.MemoryView>] Span<byte> xyz, [JSMarshalAs<JSType.MemoryView>] Span<byte> uv, [JSMarshalAs<JSType.MemoryView>] Span<byte> rgba, [JSMarshalAs<JSType.MemoryView>] Span<byte> indices);
    [JSImport("palette", "rainweb")] public static partial void Palette(int texture);
    [JSImport("sound", "rainweb")] public static partial void Sound(string commands);
    [JSImport("save", "rainweb")] public static partial void Save(string file, string text);
    [JSImport("open", "rainweb")] public static partial int Open(int file);
    [JSImport("read", "rainweb")] public static partial void Read([JSMarshalAs<JSType.MemoryView>] Span<byte> into);
}

public static class Runner
{
    static RainWorld rw; static int errors; static bool alive, theme;
    static readonly bool browser = OperatingSystem.IsBrowser();

    public static void AddTexture(string path, int w, int h, byte[] rgba) { var t = new Texture2D(w, h); Tex.LoadRaw(t, w, h, rgba); ResourcesP.Textures[path] = t; }
    public static void AddText(string path, string text) => ResourcesP.Texts[path] = text;
    public static void AddClips(string list) => Sound.AddClips(list);
    public static void AddSave(string file, string text) => WebSave.Load(file, text);
    public static void SetFiles(string list)
    {
        Files.SetIndex(list);
        Files.Read = id => { var b = new byte[Page.Open(id)]; if (b.Length > 0) Page.Read(b); return b; };
        WebSave.Keep = Page.Save;
    }

    public static void Boot(string root, string save, Action<string> log)
    {
        Env.Sink = log; Env.StreamingAssets = root; Env.Persistent = save; Directory.CreateDirectory(save);
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        UnityEngine.Random.InitState(Environment.TickCount);
        rw = new RainWorld(); Custom.rainWorld = rw;
        try { rw.Awake(); } catch (NullReferenceException) { } // its last step sets up controllers, which do not exist here
        RainWorld.MainThread = Thread.CurrentThread; Custom.InitializeRootFolderDirectory();
        rw.assetBundlesInitialized = true; rw.flatIllustrations = true; // flat menu pictures, because the layered ones need the game's own shaders
        var f = new Futile(); Futile.instance = f;
        f._cameraImage = (UnityEngine.UI.RawImage)RuntimeHelpers.GetUninitializedObject(typeof(UnityEngine.UI.RawImage));
        var fp = new FutileParams(true, true, true, true); fp.AddResolutionLevel(1366f, 1f, 1f, ""); fp.origin = new Vector2(0, 0); f.Init(fp);
        rw.persistentData = new PersistentData(rw); rw.options = new Options(rw); rw.inGameTranslator = new InGameTranslator(rw);
        rw.options.LoadOptions(); rw.options.dlcTutorialShown = rw.options.remixTutorialShown = true; // a notice about mods, which do not load here
        rw.inGameTranslator.LoadShortStrings();
        RainWorld.worldVersion = int.Parse(Files.File_ReadAllText(Path.Combine(root, "world", "worldversion.txt")).Trim());
        RainWorld.LoadIndexMapsIntoMemory(RainWorld.worldVersion);
        rw.rewiredDelegateFunc = (_, _) => { };
        ExtEnumInitializer.InitTypes(); StaticWorld.InitStaticWorld();
        rw.ProcessManagerInitializsation(); rw.started = true;
        rw.progression ??= new PlayerProgression(rw, true, false); KeepSave();
        new GameObject("sounds").AddComponent(typeof(AudioSourcePool)); rw.processManager.InitSoundLoader(); rw.processManager.soundLoader.Update();
    }
    // Gives the game a save file to work with whenever it starts a new progression.
    static void KeepSave()
    {
        var p = rw.progression; if (p == null || p.saveFileDataInMemory != null) return;
        var file = new WebSave(rw.options.GetSaveFileName_SavOrExp()); if (!file.Contains("save")) file.Set("save", "", 0);
        p.saveFileDataInMemory = file; p.requestLoad = false; p.LoadProgression();
    }

    // An empty name opens the main menu. Otherwise slugcat starts in that room.
    public static void Start(string room)
    {
        var pm = rw.processManager; rw.setup = RainWorld.LoadSetupValues(true); errors = 0; alive = true; Env.QuitRequested = false;
        var target = room == "" ? ProcessManager.ProcessID.MainMenu : ProcessManager.ProcessID.Game;
        if (room != "") { pm.menuSetup.startGameCondition = ProcessManager.MenuSetup.StoryGameInitCondition.RegionSelect; pm.menuSetup.regionSelectRoom = room; }
        else theme = pm.musicPlayer?.song == null; // the title music belongs to the opening credits, which are skipped
        if (pm.currentMainLoop != null) { pm.RequestMainProcessSwitch(target, 0f); return; }
        pm.PreSwitchMainProcess(target); pm.PostSwitchMainProcess(target); // nothing to fade out of yet
    }

    public static void Input(string codes, double x, double y, int buttons, double wheel)
    {
        var was = Keys.Mouse; Keys.Set(codes, (float)x, (float)y, buttons, (float)wheel);
        // The game waits for a first click before it follows the mouse. Moving it is enough here, so that click is not lost.
        if (x >= 0 && was != Keys.Mouse && codes == "" && rw?.processManager is { } pm) pm.menuesMouseMode = true;
    }

    // Advances the game and draws once. A slow computer runs slowly instead of falling ever further behind. Returns false once the player quits.
    public static bool Frame(double ms)
    {
        if (!alive) return true;
        Env.Advance((float)Math.Clamp(ms / 1000, 0.001, 0.075));
        // Unity logs an error inside an update and carries on with the next one. Do the same.
        try { ThreadShim.Pump(); KeepSave(); rw.processManager.Update(Env.DeltaTime); if (theme && rw.processManager.musicPlayer is { } music) { theme = false; music.RequestIntroRollMusic(); } } catch (Exception e) { if (errors++ < 10) Env.Log("exception", e); }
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

    public static Action<string, int, int> Trace;
    static void Submit()
    {
        if (ShaderP.Textures.TryGetValue(ShaderP.PropertyToID("_PalTex"), out var pal)) { int p = Ready(pal); if (browser) Page.Palette(p); }
        for (int i = 0; i < Futile.GetStageCount(); i++)
            foreach (var r in Futile.GetStageAt(i)._renderer._allRenderables)
                if (r is FFacetRenderLayer l && l._vertices.Length > 0)
                {
                    int t = Ready(l._atlas._texture); Trace?.Invoke(l._shader.name, t, l._vertices.Length);
                    if (browser) Page.Layer(l._shader.name, t, MemoryMarshal.AsBytes(l._vertices.AsSpan()), MemoryMarshal.AsBytes(l._uvs.AsSpan()), MemoryMarshal.AsBytes(l._colors.AsSpan()), MemoryMarshal.AsBytes(l._triangles.AsSpan()));
                }
    }

    public static string Status()
    {
        var m = rw?.processManager?.currentMainLoop; var g = m as RainWorldGame; var p = g?.FirstRealizedPlayer;
        return $"{m?.ID?.value ?? "loading"}|{g?.cameras[0]?.room?.abstractRoom.name}|{(p == null ? "" : p.dead ? "dead" : "alive")}|{errors}";
    }
}
