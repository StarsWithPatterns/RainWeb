// Stand-ins for game methods that depend on fonts, input devices, Steam or sound files.
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace RainWeb.Shim;

[Patch("Futile")] public static class FutileP { public static void UpdateCameraPosition(Futile f) { } }

[Patch("FAtlasManager")]
public static class FAtlasManagerP
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Dictionary<string, FAtlasElement> blanks = new(); static FAtlas blank;
    static readonly FieldInfo loaded = typeof(FAtlasManager).GetField("_allElementsByName", Any);
    static void Set(object o, string f, object v) => o.GetType().GetField(f, Any).SetValue(o, v);
    static FAtlas Blank()
    {
        if (blank != null) return blank;
        blank = (FAtlas)RuntimeHelpers.GetUninitializedObject(typeof(FAtlas));
        Set(blank, "_name", "blank"); Set(blank, "_index", 9999); Set(blank, "_elements", new List<FAtlasElement>()); Set(blank, "_elementsByName", new Dictionary<string, FAtlasElement>());
        Set(blank, "_texture", new Texture2D(4, 4)); Set(blank, "_textureSize", new Vector2(4, 4)); Set(blank, "_isSingleImage", true);
        return blank;
    }
    // Real sprites when they are loaded. Anything missing becomes an invisible one instead of an error.
    public static FAtlasElement GetElementWithName(FAtlasManager m, string n)
    {
        n ??= "";
        if (((Dictionary<string, FAtlasElement>)loaded.GetValue(m)).TryGetValue(n, out var e) || blanks.TryGetValue(n, out e)) return e;
        Env.Log("log", "sprite not found: " + n);
        return blanks[n] = new FAtlasElement { name = n, atlas = Blank(), uvRect = new Rect(0, 0, 1, 1), uvTopLeft = new Vector2(0, 1), uvTopRight = new Vector2(1, 1), uvBottomRight = new Vector2(1, 0), uvBottomLeft = new Vector2(0, 0), sourceRect = new Rect(0, 0, 20, 20), sourceSize = new Vector2(20, 20), sourcePixelSize = new Vector2(20, 20) };
    }
    public static FAtlas LoadAtlasFromAddress(FAtlasManager m, string n, string a) => Blank();
    // The game normally takes larger fonts from a separate bundle. The small ones in its main resources do the job.
    static readonly Dictionary<string, FFont> fonts = new();
    public static bool DoesContainFontWithName(FAtlasManager m, string n) => true;
    public static FFont GetFontWithName(FAtlasManager m, string n)
    {
        string kind = n.Contains("Display") ? "DisplayFont" : "font";
        if (fonts.TryGetValue(kind, out var f)) return f;
        m.LoadAtlas("Atlases/fontAtlas");
        return fonts[kind] = new FFont(kind, GetElementWithName(m, kind), "Atlases/" + kind, 0f, 0f, new FTextParams(), 1f);
    }
}
[Patch("InGameTranslator")] public static class InGameTranslatorP { public static void LoadFonts(InGameTranslator.LanguageID l, Menu.Menu m) { } }

[Patch("RWInput")]
public static class RWInputP
{
    public static Func<int, Player.InputPackage> Source = _ => default;
    public static Player.InputPackage PlayerInput(int n) => Source(n);
    public static Player.InputPackage PlayerUIInput(int n) => default;
    public static bool CheckPauseButton(int n) => false;
    public static bool CheckPauseButton(int n, bool menu) => false;
    public static bool CheckSpecificButton(int n, int a) => false;
    public static float CheckSpecificAxis(int n, int a) => 0f;
    public static void RefreshSystemControllers() { }
    public static Rewired.Controller PlayerRecentController(int n) => null;
}

[Patch("Rewired.ReInput")]
public static class ReInputP
{
    public static Rewired.ReInput.PlayerHelper get_players() => (Rewired.ReInput.PlayerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.PlayerHelper));
    public static Rewired.ReInput.ControllerHelper get_controllers() => (Rewired.ReInput.ControllerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.ControllerHelper));
    public static bool get_isReady() => false;
}
[Patch("Rewired.ReInput/PlayerHelper")]
public static class PlayerHelperP
{
    public static IList<Rewired.Player> GetPlayers(Rewired.ReInput.PlayerHelper h, bool sys) => new List<Rewired.Player>();
    public static Rewired.Player GetPlayer(Rewired.ReInput.PlayerHelper h, int i) => null;
}
[Patch("Options")] public static class OptionsP { public static void LoadControllerOptions(Options o) { } public static void ReassignAllJoysticks(Options o) { } }
[Patch("Options/ControlSetup")] public static class ControlSetupP { public static void ctor_(Options.ControlSetup c, int i, bool b) { } }
[Patch("ProcessManager")] public static class ProcessManagerP { 
    // The runner starts sessions itself. A request to leave the game means "start again".
    public static void PostSwitchMainProcess(ProcessManager m, ProcessManager.ProcessID id) { }
    public static void RequestMainProcessSwitch(ProcessManager m, ProcessManager.ProcessID id, float fade) { Env.Log("log", "screen change requested: " + id); Env.RestartRequested = true; }
}
[Patch("RainWorldSteamManager")] public static class SteamP { public static void ctor_(object s, ProcessManager m) => s.GetType().GetField("shutdown").SetValue(s, true); }
[Patch("AssetManager")]
public static class AssetManagerP
{
    static string Strip(string p) => p == null ? "" : p.StartsWith("file:///") ? p[8..] : p;
    public static Texture2D SafeWWWLoadTexture(ref Texture2D t, string path, bool clamp, bool crisp)
    {
        t ??= new Texture2D(1, 1); path = Strip(path);
        if (File.Exists(path)) Tex.LoadPng(t, File.ReadAllBytes(path)); else Env.Log("warning", "image not found: " + path);
        if (clamp) t.wrapMode = TextureWrapMode.Clamp;
        if (crisp) t.filterMode = FilterMode.Point;
        return t;
    }
    public static byte[] PreLoadTexture(string path)
    {
        path = Strip(path); if (File.Exists(path)) return File.ReadAllBytes(path);
        Env.Log("warning", "image not found: " + path); return null;
    }
    public static void HardCleanFutileAssets() { }
}
[Patch("Kittehface.Framework20.UserInput")] public static class UserInputP { public static void SetUserCount(int a, int b) { } public static void SetUserCount(int a) { } }
[Patch("Watcher.LevelTexCombiner")] public static class LevelTexCombinerP { public static void RemoveAllBuffers(object c) { } public static void UnSetGlobals(object c) { } }
[Patch("Kittehface.Framework20.Platform")] public static class PlatformP { public static bool get_systemMenuShowingExplicit() => false; public static bool get_systemMenuShowing() => false; public static bool get_initialized() => false; }
[Patch("AmbientSoundPlayer")] public static class AmbientP { public static void TryInitiation(object p) { } }
