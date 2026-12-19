// Stand-ins for game methods that depend on fonts, input devices, Steam or sound files.
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace RainWeb.Shim;

[Patch("Futile")]
public static class FutileP
{
    public static void UpdateCameraPosition(Futile f) { }
    public static Vector3 get_mousePosition() => Keys.Mouse;
}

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
    public static Player.InputPackage PlayerInput(int n) => n == 0 ? Keys.Game() : default;
    public static Player.InputPackage PlayerUIInput(int n) => n <= 0 ? Keys.Menu() : default;
    public static bool CheckPauseButton(int n) => n == 0 && Keys.Held(KeyCode.Escape);
    public static bool CheckPauseButton(int n, bool menu) => CheckPauseButton(n);
    public static bool CheckSpecificButton(int n, int a) => false;
    public static float CheckSpecificAxis(int n, int a) => 0f;
    public static void RefreshSystemControllers() { }
    public static Rewired.Controller PlayerRecentController(int n) => null;
}

// Keyboard and mouse, as last reported by the page.
public static class Keys
{
    static HashSet<KeyCode> now = new(), before = new(); static int buttons, lastButtons; static Vector2 mouse; static float wheel;
    public static Vector3 Mouse => new(mouse.x, mouse.y, 0);
    public static bool Held(KeyCode k) => now.Contains(k);
    public static bool Pressed(KeyCode k) => now.Contains(k) && !before.Contains(k);
    public static bool Button(int b) => (buttons >> b & 1) != 0;
    public static bool ButtonDown(int b) => Button(b) && (lastButtons >> b & 1) == 0;
    public static bool ButtonUp(int b) => !Button(b) && (lastButtons >> b & 1) != 0;
    public static bool Any => now.Count > 0 || buttons != 0;
    public static float Wheel => wheel;
    // codes: browser key names, separated by spaces
    public static void Set(string codes, float x, float y, int mask, float scroll)
    {
        before = now; lastButtons = buttons; now = new(); buttons = mask; mouse = new Vector2(x, y); wheel = scroll;
        foreach (var c in codes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (Code(c) is { } k) now.Add(k);
    }
    static KeyCode? Code(string c) => c switch
    {
        "ArrowLeft" => KeyCode.LeftArrow, "ArrowRight" => KeyCode.RightArrow, "ArrowUp" => KeyCode.UpArrow, "ArrowDown" => KeyCode.DownArrow,
        "ShiftLeft" => KeyCode.LeftShift, "ShiftRight" => KeyCode.RightShift, "ControlLeft" => KeyCode.LeftControl, "ControlRight" => KeyCode.RightControl, "Enter" or "NumpadEnter" => KeyCode.Return,
        _ when c.Length == 4 && c.StartsWith("Key") => (KeyCode)(c[3] - 'A' + (int)KeyCode.A),
        _ when c.Length == 6 && c.StartsWith("Digit") => (KeyCode)(c[5] - '0' + (int)KeyCode.Alpha0),
        _ => Enum.TryParse<KeyCode>(c, out var k) ? k : null
    };
    public static KeyCode Named(string n) => n switch
    {
        "left shift" => KeyCode.LeftShift, "right shift" => KeyCode.RightShift, "left ctrl" => KeyCode.LeftControl, "left" => KeyCode.LeftArrow, "right" => KeyCode.RightArrow, "up" => KeyCode.UpArrow, "down" => KeyCode.DownArrow,
        "enter" or "return" => KeyCode.Return, _ when n.Length == 1 && char.IsDigit(n[0]) => (KeyCode)(n[0] - '0' + (int)KeyCode.Alpha0),
        _ => Enum.TryParse<KeyCode>(n, true, out var k) ? k : KeyCode.None
    };
    static bool Either(KeyCode a, KeyCode b) => Held(a) || Held(b);
    public static Player.InputPackage Game()
    {
        var p = new Player.InputPackage
        {
            x = (Either(KeyCode.RightArrow, KeyCode.D) ? 1 : 0) - (Either(KeyCode.LeftArrow, KeyCode.A) ? 1 : 0), y = (Either(KeyCode.UpArrow, KeyCode.W) ? 1 : 0) - (Either(KeyCode.DownArrow, KeyCode.S) ? 1 : 0),
            jmp = Either(KeyCode.Z, KeyCode.Space), thrw = Held(KeyCode.X), pckp = Either(KeyCode.LeftShift, KeyCode.RightShift) || Held(KeyCode.C), mp = Held(KeyCode.M) || Held(KeyCode.Tab),
            controllerType = global::Options.ControlSetup.Preset.KeyboardSinglePlayer
        };
        if (p.y < 0) p.downDiagonal = p.x;
        return p;
    }
    public static Player.InputPackage Menu() { var p = Game(); p.jmp |= Held(KeyCode.Return); p.thrw |= Held(KeyCode.Backspace); return p; }
}

[Patch("UnityEngine.Input")]
public static class InputP
{
    public static bool GetKey(KeyCode k) => Keys.Held(k); public static bool GetKeyDown(KeyCode k) => Keys.Pressed(k);
    public static bool GetKey(string k) => Keys.Held(Keys.Named(k)); public static bool GetKeyDown(string k) => Keys.Pressed(Keys.Named(k));
    public static bool GetMouseButton(int b) => Keys.Button(b); public static bool GetMouseButtonDown(int b) => Keys.ButtonDown(b); public static bool GetMouseButtonUp(int b) => Keys.ButtonUp(b);
    public static Vector3 get_mousePosition() => Keys.Mouse; public static bool get_anyKey() => Keys.Any;
    public static float GetAxis(string n) => n == "Mouse ScrollWheel" ? Keys.Wheel : 0f;
    public static string get_inputString() => "";
}

[Patch("Rewired.ReInput")]
public static class ReInputP
{
    public static Rewired.ReInput.PlayerHelper get_players() => (Rewired.ReInput.PlayerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.PlayerHelper));
    public static Rewired.ReInput.ControllerHelper get_controllers() => (Rewired.ReInput.ControllerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.ControllerHelper));
    public static bool get_isReady() => false;
}
[Patch("Rewired.ReInput/ControllerHelper")]
public static class ControllerHelperP
{
    static readonly Rewired.Mouse mouse = (Rewired.Mouse)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.Mouse));
    public static Rewired.Mouse get_Mouse(Rewired.ReInput.ControllerHelper h) => mouse;
}
[Patch("Rewired.Controller")] public static class ControllerP { public static bool GetAnyButton(Rewired.Controller c) => Keys.Button(0) || Keys.Button(1); }
[Patch("Rewired.ReInput/PlayerHelper")]
public static class PlayerHelperP
{
    public static IList<Rewired.Player> GetPlayers(Rewired.ReInput.PlayerHelper h, bool sys) => new List<Rewired.Player>();
    public static Rewired.Player GetPlayer(Rewired.ReInput.PlayerHelper h, int i) => null;
}
[Patch("Options")] public static class OptionsP { public static void LoadControllerOptions(Options o) { } public static bool Before_Save(Options o) => false; public static void ReassignAllJoysticks(Options o) { } }
[Patch("Options/ControlSetup")] public static class ControlSetupP { public static void ctor_(Options.ControlSetup c, int i, bool b) { } public static Options.ControlSetup.Preset GetActivePreset(Options.ControlSetup c) => Options.ControlSetup.Preset.KeyboardSinglePlayer; }
[Patch("ProcessManager")]
public static class ProcessManagerP
{
    // The start-up screen checks downloads, mods and saves. None of that applies here, so the runner opens the main menu itself.
    public static bool Before_PostSwitchMainProcess(ProcessManager m, ProcessManager.ProcessID id) => id != ProcessManager.ProcessID.Initialization;
}
[Patch("RainWorldSteamManager")] public static class SteamP { public static void ctor_(object s, ProcessManager m) => s.GetType().GetField("shutdown").SetValue(s, true); }
[Patch("AssetManager")]
public static class AssetManagerP
{
    static string Strip(string p) => p == null ? "" : p.StartsWith("file:///") ? p[8..] : p;
    public static Texture2D SafeWWWLoadTexture(ref Texture2D t, string path, bool clamp, bool crisp)
    {
        t ??= new Texture2D(1, 1); path = Strip(path);
        if (Files.File_Exists(path)) Tex.LoadPng(t, Files.File_ReadAllBytes(path)); else Env.Log("warning", "image not found: " + path);
        if (clamp) t.wrapMode = TextureWrapMode.Clamp;
        if (crisp) t.filterMode = FilterMode.Point;
        return t;
    }
    public static byte[] PreLoadTexture(string path)
    {
        path = Strip(path); if (Files.File_Exists(path)) return Files.File_ReadAllBytes(path);
        Env.Log("warning", "image not found: " + path); return null;
    }
    public static void HardCleanFutileAssets() { }
}
[Patch("Kittehface.Framework20.UserInput")] public static class UserInputP { public static void SetUserCount(int a, int b) { } public static void SetUserCount(int a) { } public static void SetForceDisconnectControllers(bool b) { } }
[Patch("Watcher.LevelTexCombiner")] public static class LevelTexCombinerP { public static void RemoveAllBuffers(object c) { } public static void UnSetGlobals(object c) { } }
[Patch("Kittehface.Framework20.Platform")] public static class PlatformP { public static bool get_systemMenuShowingExplicit() => false; public static bool get_systemMenuShowing() => false; public static bool get_initialized() => false; }
[Patch("Menu.MainMenu/UnlockCheatSequence")] public static class CheatP { public static void Update(object o, RainWorld r) { } }

// Browsers' .NET has no MD5, which the game uses as a checksum on its save file.
[Patch("RWCustom.Custom")]
public static class CustomP
{
    static readonly string salt = (string)typeof(RWCustom.Custom).GetProperty("CheckSumSalt", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetValue(null);
    public static string Md5Sum(string s) => Convert.ToHexString(Md5(System.Text.Encoding.UTF8.GetBytes(s + salt))).ToLowerInvariant();
    internal static byte[] Md5(byte[] d)
    {
        int[] turn = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];
        var k = new uint[64]; for (int i = 0; i < 64; i++) k[i] = (uint)(long)Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0);
        var m = new byte[(d.Length + 8) / 64 * 64 + 64]; d.CopyTo(m, 0); m[d.Length] = 0x80; BitConverter.TryWriteBytes(m.AsSpan(m.Length - 8), (ulong)d.Length * 8);
        uint A = 0x67452301, B = 0xefcdab89, C = 0x98badcfe, D = 0x10325476;
        for (int o = 0; o < m.Length; o += 64)
        {
            uint a = A, b = B, c = C, e = D;
            for (int i = 0; i < 64; i++)
            {
                uint f; int g;
                if (i < 16) { f = b & c | ~b & e; g = i; } else if (i < 32) { f = e & b | ~e & c; g = (5 * i + 1) & 15; } else if (i < 48) { f = b ^ c ^ e; g = (3 * i + 5) & 15; } else { f = c ^ (b | ~e); g = 7 * i & 15; }
                f += a + k[i] + BitConverter.ToUInt32(m, o + g * 4); a = e; e = c; c = b; b += System.Numerics.BitOperations.RotateLeft(f, turn[i / 16 * 4 + (i & 3)]);
            }
            A += a; B += b; C += c; D += e;
        }
        var r = new byte[16]; BitConverter.TryWriteBytes(r, A); BitConverter.TryWriteBytes(r.AsSpan(4), B); BitConverter.TryWriteBytes(r.AsSpan(8), C); BitConverter.TryWriteBytes(r.AsSpan(12), D); return r;
    }
}
