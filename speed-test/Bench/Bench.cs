// Starts a story session without rendering, then times the 40 Hz game tick.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using RainWeb.Shim;
using RWCustom;
using UnityEngine;

namespace RainWeb.SpeedTest;

public sealed class Options2 { public string Room = "SU_C04", Creatures = ""; public int Warmup = 400, Frames = 400; public bool Draw = true; public int Seed = 1; }

public static class Bench
{
    public static Action<string> Out = Console.WriteLine;
    public static RainWorldGame Game;
    static RainWorld rw;
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static void Step(string name, Action a)
    {
        var t = Stopwatch.GetTimestamp();
        try { a(); } catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; Out($"FAILED {name}: {e}"); throw new Exception("setup step failed: " + name); }
        Out($"{name}: {Stopwatch.GetElapsedTime(t).TotalMilliseconds:F0} ms");
    }
    static void Set(object o, string f, object v) { for (var t = o.GetType(); t != null; t = t.BaseType) if (t.GetField(f, All | BindingFlags.DeclaredOnly) is { } x) { x.SetValue(o, v); return; } throw new MissingFieldException(f); }

    public static void Boot()
    {
        Step("engine objects", () =>
        {
            Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            UnityEngine.Random.InitState(1);
            RainWorld.recentConsoleLog = new string[64]; Array.Fill(RainWorld.recentConsoleLog, "");
            var go = new GameObject("RainWorld"); rw = new RainWorld(); Custom.rainWorld = rw; RainWorld.MainThread = Thread.CurrentThread;
            Custom.InitializeRootFolderDirectory();
            var fut = new GameObject("Futile"); var f = new Futile(); Futile.instance = f;
            Set(f, "_cameraImage", RuntimeHelpers.GetUninitializedObject(typeof(UnityEngine.UI.RawImage)));
            var fp = new FutileParams(true, true, true, true); fp.AddResolutionLevel(1366f, 1f, 1f, ""); fp.origin = new Vector2(0, 0);
            f.Init(fp);
        });
        Step("options and index maps", () =>
        {
            rw.persistentData = new PersistentData(rw); rw.options = new Options(rw); rw.inGameTranslator = new InGameTranslator(rw);
            RainWorld.worldVersion = int.Parse(File.ReadAllText(Path.Combine(Env.StreamingAssets, "world", "worldversion.txt")).Trim());
            RainWorld.LoadIndexMapsIntoMemory(RainWorld.worldVersion);
            rw.setup = RainWorld.LoadSetupValues(false);
        });
        Step("process manager", () => { Set(rw, "rewiredDelegateFunc", (RainWorld.RewiredDoUpdateDelegate)((_, _) => { })); rw.ProcessManagerInitializsation(); });
        Step("static creature data", () => { ExtEnumInitializer.InitTypes(); StaticWorld.InitStaticWorld(); });
        Step("progression", () => { rw.progression ??= new PlayerProgression(rw, false, false); });
        Step("sound table", () => { rw.processManager.InitSoundLoader(); var s = rw.processManager.soundLoader; if (typeof(SoundLoader).GetField("workingTriggers", All) is { } w && w.GetValue(s) == null) w.SetValue(s, new bool[ExtEnum<SoundID>.values.Count]); });
    }

    public static void Start(Options2 o)
    {
        Step($"load room {o.Room}", () =>
        {
            UnityEngine.Random.InitState(o.Seed);
            var pm = rw.processManager;
            rw.setup.startMap = o.Room; rw.setup.worldCreaturesSpawn = true; rw.setup.playMusic = false; rw.setup.disableRain = true; rw.setup.invincibility = true; rw.setup.cycleTimeMin = rw.setup.cycleTimeMax = 800;
            object b = rw.setup;
            foreach (var c in o.Creatures.Split(',', StringSplitOptions.RemoveEmptyEntries)) { var kv = c.Split('='); typeof(RainWorldGame.SetupValues).GetField(kv[0]).SetValue(b, int.Parse(kv[1])); }
            rw.setup = (RainWorldGame.SetupValues)b;
            pm.menuSetup.startGameCondition = ProcessManager.MenuSetup.StoryGameInitCondition.RegionSelect; pm.menuSetup.regionSelectRoom = o.Room;
            Game = new RainWorldGame(pm); pm.currentMainLoop = Game;
        });
        Step("prepare room", () =>
        {
            for (int i = 0; i < 4000; i++) { ThreadShim.Pump(); Tick(true); if (Game.world.activeRooms.Count > 0 && Game.world.activeRooms.TrueForAll(r => r.fullyLoaded)) break; }
        });
        Describe();
    }
    // Scripted input: run one way, turn round, and jump now and then.
    static Player.InputPackage Input(int player)
    {
        if (player != 0) return default; int f = Env.Frame;
        return new Player.InputPackage { x = f / 90 % 2 == 0 ? 1 : -1, jmp = f % 45 < 12, pckp = f % 400 < 5 };
    }
    static void Tick(bool swallow)
    {
        Env.Tick(); RWInputP.Source = Input;
        Game.Update(); ThreadShim.Pump();
    }
    public static void Describe()
    {
        foreach (var r in Game.world.activeRooms)
        {
            var crit = r.abstractRoom.creatures.Where(c => c.realizedCreature?.room == r).GroupBy(c => c.creatureTemplate.type.value).Select(g => $"{g.Count()} {g.Key}");
            Out($"  room {r.abstractRoom.name}: {r.TileWidth}x{r.TileHeight} tiles, ready={r.fullyLoaded}, {r.updateList.Count} objects; creatures: {string.Join(", ", crit)}");
        }
    }
    public static double[] Run(Options2 o)
    {
        var cold = new double[o.Warmup];
        for (int i = 0; i < o.Warmup; i++) { var t = Stopwatch.GetTimestamp(); Tick(false); if (o.Draw) Game.GrafUpdate(1f); cold[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        Out(Stats("warm-up, both parts", cold)); var loading = new List<double>(); var steady = new List<double>(); var total = new double[o.Frames];
        var up = new double[o.Frames]; var dr = new double[o.Frames]; long g0 = GC.GetTotalAllocatedBytes(); int c0 = GC.CollectionCount(0);
        for (int i = 0; i < o.Frames; i++)
        {
            int rooms = Game.world.activeRooms.Count; bool busy = ThreadShim.ActiveCount > 0;
            var t = Stopwatch.GetTimestamp(); Tick(false); up[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if (o.Draw) { t = Stopwatch.GetTimestamp(); Game.GrafUpdate(1f); dr[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
            total[i] = up[i] + dr[i]; (busy || ThreadShim.ActiveCount > 0 || rooms != Game.world.activeRooms.Count ? loading : steady).Add(total[i]);
        }
        Describe();
        Out(Stats("update", up)); if (o.Draw) Out(Stats("draw-prep", dr)); Out(Stats("total", total));
        if (steady.Count > 0) Out(Stats("total, no room loading", steady.ToArray())); if (loading.Count > 0) Out(Stats($"total, while a nearby room loads ({loading.Count} ticks)", loading.ToArray()));
        Out($"  allocated {(GC.GetTotalAllocatedBytes() - g0) / 1024.0 / o.Frames:F0} KB/tick, {GC.CollectionCount(0) - c0} GCs, engine errors logged {Env.Errors}, state hash {Hash():x8}");
        return up;
    }
    static uint Hash()
    {
        uint h = 17; foreach (var r in Game.world.activeRooms) foreach (var l in r.physicalObjects) foreach (var p in l) foreach (var b in p.bodyChunks) { h = h * 31 + (uint)BitConverter.SingleToInt32Bits(b.pos.x); h = h * 31 + (uint)BitConverter.SingleToInt32Bits(b.pos.y); }
        return h;
    }
    public static string Stats(string n, double[] a)
    {
        var s = a.OrderBy(x => x).ToArray(); double avg = s.Average();
        return $"  {n}: mean {avg:F2} ms, median {s[s.Length / 2]:F2}, p95 {s[(int)(s.Length * .95)]:F2}, p99 {s[(int)(s.Length * .99)]:F2}, max {s[^1]:F2}; {1000 / avg:F0} ticks/s; over 25 ms: {s.Count(x => x > 25) * 100.0 / s.Length:F1}%";
    }
}
