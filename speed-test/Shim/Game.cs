// Stand-ins for game methods that only make sense with graphics, fonts or input devices present.
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace RainWeb.Shim;

[Patch("Futile")] public static class FutileP { public static void UpdateCameraPosition(Futile f) { } }

[Patch("FAtlasManager")]
public static class FAtlasManagerP
{
    static readonly Dictionary<string, FAtlasElement> els = new();
    static FAtlas atlas; static FFont font;
    static void Set(object o, string f, object v) => o.GetType().GetField(f, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(o, v);
    static FAtlas Atlas()
    {
        if (atlas != null) return atlas;
        atlas = (FAtlas)RuntimeHelpers.GetUninitializedObject(typeof(FAtlas));
        Set(atlas, "_name", "headless"); Set(atlas, "_elements", new List<FAtlasElement>()); Set(atlas, "_elementsByName", new Dictionary<string, FAtlasElement>());
        Set(atlas, "_texture", new Texture2D(64, 64)); Set(atlas, "_textureSize", new Vector2(64, 64)); Set(atlas, "_isSingleImage", true);
        return atlas;
    }
    public static FAtlasElement GetElementWithName(FAtlasManager m, string n)
    {
        n ??= ""; if (els.TryGetValue(n, out var e)) return e;
        var r = new Rect(0, 0, 20, 20);
        return els[n] = new FAtlasElement { name = n, atlas = Atlas(), uvRect = new Rect(0, 0, 1, 1), uvTopLeft = new Vector2(0, 1), uvTopRight = new Vector2(1, 1), uvBottomRight = new Vector2(1, 0), uvBottomLeft = new Vector2(0, 0), sourceRect = r, sourceSize = new Vector2(20, 20), sourcePixelSize = new Vector2(20, 20) };
    }
    public static bool DoesContainElementWithName(FAtlasManager m, string n) => true;
    public static bool DoesContainAtlas(FAtlasManager m, string n) => true;
    public static FAtlas GetAtlasWithName(FAtlasManager m, string n) => Atlas();
    public static FAtlas LoadAtlas(FAtlasManager m, string n) => Atlas();
    public static FAtlas LoadImage(FAtlasManager m, string n) => Atlas();
    public static FAtlas LoadAtlasFromTexture(FAtlasManager m, string n, Texture t, bool a) => Atlas();
    public static FAtlas LoadAtlasFromTexture(FAtlasManager m, string n, string d, Texture t, bool a) => Atlas();
    public static bool DoesContainFontWithName(FAtlasManager m, string n) => true;
    public static FFont GetFontWithName(FAtlasManager m, string n)
    {
        if (font == null) { font = (FFont)RuntimeHelpers.GetUninitializedObject(typeof(FFont)); Set(font, "_element", GetElementWithName(m, "font")); Set(font, "_lineHeight", 15f); Set(font, "_textParams", new FTextParams()); }
        return font;
    }
}
[Patch("FFont")] public static class FFontP { public static FLetterQuadLine[] GetQuadInfoForText(FFont f, string s, FTextParams p) => Array.Empty<FLetterQuadLine>(); }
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
[Patch("RainWorld")]
public static class RainWorldP
{
    public static void LoadResources(RainWorld r)
    {
        foreach (var f in typeof(RainWorld).GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            if (f.FieldType == typeof(Texture2D)) f.SetValue(f.IsStatic ? null : r, new Texture2D(64, 64));
    }
}
[Patch("ProcessManager")] public static class ProcessManagerP { public static void PostSwitchMainProcess(ProcessManager m, ProcessManager.ProcessID id) { } }
[Patch("RainWorldSteamManager")] public static class SteamP { public static void ctor_(object s, ProcessManager m) => s.GetType().GetField("shutdown").SetValue(s, true); }
[Patch("AssetManager")]
public static class AssetManagerP
{
    public static Texture2D SafeWWWLoadTexture(ref Texture2D t, string path, bool clamp, bool crisp) => t ??= new Texture2D(64, 64);
    public static void HardCleanFutileAssets() { }
    public static byte[] PreLoadTexture(string path) => Array.Empty<byte>();
}
[Patch("Kittehface.Framework20.UserInput")] public static class UserInputP { public static void SetUserCount(int a, int b) { } public static void SetUserCount(int a) { } }
[Patch("Watcher.LevelTexCombiner")] public static class LevelTexCombinerP { public static void RemoveAllBuffers(object c) { } public static void UnSetGlobals(object c) { } }
[Patch("Kittehface.Framework20.Platform")] public static class PlatformP { public static bool get_systemMenuShowingExplicit() => false; public static bool get_systemMenuShowing() => false; public static bool get_initialized() => false; }
[Patch("AmbientSoundPlayer")] public static class AmbientP { public static void TryInitiation(object p) { } }
