// Starts the game without its menus, steps it at 40 ticks a second and hands its sprite batches to the page.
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
}

public static class Runner
{
    static RainWorld rw; static RainWorldGame game; static string room;
    static double owed; static int keys, errors; static bool alive;
    static readonly bool browser = OperatingSystem.IsBrowser();

    public static void AddFile(string path, byte[] data) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, data); }
    public static void AddTexture(string path, int w, int h, byte[] rgba) { var t = new Texture2D(w, h); Tex.LoadRaw(t, w, h, rgba); ResourcesP.Textures[path] = t; }
    public static void AddText(string path, string text) => ResourcesP.Texts[path] = text;

    public static void Boot(string root, string save, Action<string> log)
    {
        Env.Sink = log; Env.StreamingAssets = root; Env.Persistent = save; Directory.CreateDirectory(save);
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        UnityEngine.Random.InitState(Environment.TickCount);
        RainWorld.recentConsoleLog = new string[64]; Array.Fill(RainWorld.recentConsoleLog, "");
        rw = new RainWorld(); Custom.rainWorld = rw; RainWorld.MainThread = Thread.CurrentThread; Custom.InitializeRootFolderDirectory();
        var f = new Futile(); Futile.instance = f;
        f._cameraImage = (UnityEngine.UI.RawImage)RuntimeHelpers.GetUninitializedObject(typeof(UnityEngine.UI.RawImage));
        var fp = new FutileParams(true, true, true, true); fp.AddResolutionLevel(1366f, 1f, 1f, ""); fp.origin = new Vector2(0, 0); f.Init(fp);
        rw.persistentData = new PersistentData(rw); rw.options = new Options(rw); rw.inGameTranslator = new InGameTranslator(rw);
        RainWorld.worldVersion = int.Parse(File.ReadAllText(Path.Combine(root, "world", "worldversion.txt")).Trim());
        RainWorld.LoadIndexMapsIntoMemory(RainWorld.worldVersion);
        rw.rewiredDelegateFunc = (_, _) => { };
        rw.ProcessManagerInitializsation();
        ExtEnumInitializer.InitTypes(); StaticWorld.InitStaticWorld();
        rw.progression ??= new PlayerProgression(rw, false, false);
        rw.processManager.InitSoundLoader();
        rw.processManager.soundLoader.workingTriggers ??= new bool[ExtEnum<SoundID>.values.Count];
        RWInputP.Source = Input;
    }

    public static void Start(string name)
    {
        room = name; Env.RestartRequested = false; owed = 0; alive = false;
        if (game != null)
        {
            try { game.ShutDownProcess(); } catch (Exception e) { Env.Log("warning", e.Message); }
            Futile.stage.RemoveAllChildren();
        }
        var pm = rw.processManager; rw.setup = RainWorld.LoadSetupValues(true); rw.setup.disableRain = true; rw.setup.playMusic = false;
        pm.menuSetup.startGameCondition = ProcessManager.MenuSetup.StoryGameInitCondition.RegionSelect; pm.menuSetup.regionSelectRoom = name;
        game = new RainWorldGame(pm); pm.currentMainLoop = game; errors = 0;
        for (int i = 0; i < 4000; i++) { Tick(); if (game.world.activeRooms.Count > 0 && game.world.activeRooms.TrueForAll(r => r.fullyLoaded)) break; }
        alive = true;
    }

    // Bits: left, right, up, down, jump, throw, pick up, map
    static Player.InputPackage Input(int player)
    {
        if (player != 0) return default;
        bool K(int b) => (keys >> b & 1) != 0;
        var p = new Player.InputPackage
        {
            x = (K(1) ? 1 : 0) - (K(0) ? 1 : 0), y = (K(2) ? 1 : 0) - (K(3) ? 1 : 0), jmp = K(4), thrw = K(5), pckp = K(6), mp = K(7),
            controllerType = global::Options.ControlSetup.Preset.KeyboardSinglePlayer
        };
        if (p.y < 0) p.downDiagonal = p.x;
        return p;
    }

    static void Tick()
    {
        Env.Tick(); ThreadShim.Pump();
        // Unity logs an error inside an update and carries on with the next one. Do the same.
        try { game.Update(); } catch (Exception e) { if (errors++ < 10) Env.Log("exception", e); }
    }

    // Advances by ms, draws once and returns the ticks run. A slow computer runs slowly instead of falling ever further behind.
    public static int Frame(double ms, int pressed)
    {
        if (!alive) return 0;
        keys = pressed;
        if (Env.RestartRequested || (pressed >> 8 & 1) != 0) { Start(room); return 0; }
        owed = Math.Min(owed + ms, 75); int n = 0;
        while (owed >= 25) { owed -= 25; Tick(); n++; }
        try { game.GrafUpdate((float)(owed / 25)); Futile.instance.Update(); Futile.instance.LateUpdate(); Submit(); }
        catch (Exception e) { if (errors++ < 10) Env.Log("exception", e); }
        return n;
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
        var p = game?.FirstRealizedPlayer; var c = game?.cameras[0];
        return $"{c?.room?.abstractRoom.name}|{(p == null ? "gone" : p.dead ? "dead" : "alive")}|{c?.room?.updateList.Count ?? 0}|{(p == null ? "" : $"{p.mainBodyChunk.pos.x:F0},{p.mainBodyChunk.pos.y:F0}")}|{c?.pos.x:F0},{c?.pos.y:F0}|{errors}";
    }
}
