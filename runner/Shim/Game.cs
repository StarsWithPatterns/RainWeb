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

// The game's own input code runs on top of the key table below.
[Patch("RWInput")]
public static class RWInputP
{
    public static void RefreshSystemControllers() { }
    public static Rewired.Controller PlayerRecentController(int n) => null;
}
[Patch("Options/ControlSetup")]
public static class ControlSetupP
{
    // Which keys do what. Changed keys live in mouseButtonMappings, which the game already saves with its options:
    // "action,1 or 0 for direction" to a mouse button (0 to 9) or a key (1000 and up).
    const int Key = 1000; enum Act { Jump = 0, X = 1, Y = 2, Grab = 3, Throw = 4, Pause = 5, MenuX = 6, MenuY = 7, Accept = 8, Back = 9, Map = 11, MenuMap = 13, Special = 34 }
    static KeyCode[] Defaults(int a, bool up) => (Act)a switch
    {
        Act.Jump => [KeyCode.Z, KeyCode.Space], Act.Accept => [KeyCode.Z, KeyCode.Space, KeyCode.Return], Act.Throw => [KeyCode.X], Act.Back => [KeyCode.X, KeyCode.Backspace],
        Act.Grab => [KeyCode.LeftShift, KeyCode.RightShift, KeyCode.C], Act.Map or Act.MenuMap => [KeyCode.M, KeyCode.Tab], Act.Pause => [KeyCode.Escape], Act.Special => [KeyCode.V],
        Act.X or Act.MenuX => up ? [KeyCode.RightArrow, KeyCode.D] : [KeyCode.LeftArrow, KeyCode.A], Act.Y or Act.MenuY => up ? [KeyCode.UpArrow, KeyCode.W] : [KeyCode.DownArrow, KeyCode.S], _ => []
    };
    static bool Menu(int a) => (Act)a is Act.MenuX or Act.MenuY or Act.Accept or Act.Back or Act.MenuMap;
    static int Twin(int a) => (Act)a switch { Act.MenuX => 1, Act.MenuY => 2, Act.Accept => 0, Act.Back => 4, Act.MenuMap => 11, _ => a };
    static int Set(global::Options.ControlSetup c, int a, bool up) => c.mouseButtonMappings != null && c.mouseButtonMappings.TryGetValue(a + (up ? ",1" : ",0"), out var v) ? v : -1;
    static IEnumerable<KeyCode> Keyboard(global::Options.ControlSetup c, int a, bool up)
    {
        int v = Set(c, Twin(a), up); if (v >= Key) yield return (KeyCode)(v - Key);
        if (v < 0) foreach (var k in Defaults(a, up)) if (!c.mouseButtonMappings.ContainsValue(Key + (int)k)) yield return k;
        // Menus always listen to these too, so no choice of keys can lock anyone out.
        if (v >= 0 && Menu(a)) foreach (var k in Defaults(a, up)) if (k is KeyCode.Return or KeyCode.Backspace or KeyCode.LeftArrow or KeyCode.RightArrow or KeyCode.UpArrow or KeyCode.DownArrow) yield return k;
    }
    static bool Down(global::Options.ControlSetup c, int a, bool up, Func<KeyCode, bool> key, Func<int, bool> mouse)
    {
        if (c.index != 0) return false; int v = Set(c, Twin(a), up); if (Keys.Touched(Twin(a), up, key == Keys.Pressed)) return true;
        if (v is >= 0 and < Key && !Menu(a) && mouse(v)) return true;
        foreach (var k in Keyboard(c, a, up)) if (key(k)) return true;
        return false;
    }
    public static string Label(global::Options.ControlSetup c, int a, bool up)
    {
        int v = Set(c, a, up); if (v is >= 0 and < Key) return v switch { 0 => "Left Click", 1 => "Right Click", 2 => "Middle Click", _ => "Mouse " + v };
        foreach (var k in Keyboard(c, a, up)) return Keys.Name(k); return "???";
    }
    public static void Assign(global::Options.ControlSetup c, int a, bool up, int button, KeyCode k) => c.mouseButtonMappings[a + (up ? ",1" : ",0")] = button >= 0 ? button : Key + (int)k;

    public static void ctor_(global::Options.ControlSetup c, int i, bool active)
    {
        c.index = i; c.active = active; c.mouseButtonMappings = new(); c.gamePadGuid = null; c.controlSetupInitialized = true;
        c.controlPreference = i == 0 ? global::Options.ControlSetup.ControlToUse.KEYBOARD : global::Options.ControlSetup.ControlToUse.SPECIFIC_GAMEPAD; c.recentPreset = GetActivePreset(c);
    }
    public static global::Options.ControlSetup.Preset GetActivePreset(global::Options.ControlSetup c) => c.index == 0 ? global::Options.ControlSetup.Preset.KeyboardSinglePlayer : global::Options.ControlSetup.Preset.None;
    public static bool get_gamePad(global::Options.ControlSetup c) => false;
    public static void UpdateControlPreference(global::Options.ControlSetup c, global::Options.ControlSetup.ControlToUse p, bool force) { }
    public static void UpdateActiveController(global::Options.ControlSetup c, Rewired.Controller n, bool force) { }
    public static void SaveAllControllerUserdata() { }
    public static bool GetButton(global::Options.ControlSetup c, int a) => Down(c, a, true, Keys.Held, Keys.Button);
    public static bool GetButtonDown(global::Options.ControlSetup c, int a) => Down(c, a, true, Keys.Pressed, Keys.ButtonDown);
    public static float GetAxis(global::Options.ControlSetup c, int a) => (Down(c, a, true, Keys.Held, Keys.Button) ? 1 : 0) - (Down(c, a, false, Keys.Held, Keys.Button) ? 1 : 0);
    public static bool GetAnyButton(global::Options.ControlSetup c) => c.index == 0 && Keys.Any;
    public static KeyCode KeyCodeFromAction(global::Options.ControlSetup c, int a, int category, bool up) { foreach (var k in Keyboard(c, a, up)) return k; return KeyCode.None; }
}
// The screen for changing controls. The game leaves the listening to its input library, which is not here.
[Patch("Menu.InputOptionsMenu")]
public static class InputMenuP
{
    internal static bool armed;
    public static bool Before_Update(Menu.InputOptionsMenu m)
    {
        if (m.settingInput is not { } at) return true;
        if (!armed) { armed = !Keys.Any; Keys.Forget(); m.freezeMenuFunctionsCounter = 5; return true; } // the click or key that opened this must not count
        m.freezeMenuFunctionsCounter = 5; if (at.x != Menu.InputOptionsMenu.KEYBOARD_ASSIGNMENT) { m.StopInputAssignment(); m.settingInput = null; return true; }
        var key = Keys.Latest; int button = key == KeyCode.None ? Keys.LatestButton : -1;
        if (key == KeyCode.None && button < 0) return true;
        foreach (var a in m.inputActions[at.y]) ControlSetupP.Assign(m.CurrentControlSetup, a, m.inputAxesPositive[at.y], button, key);
        m.StopInputAssignment(); m.settingInput = null; m.keyBoardKeysButtons[at.y].InputAssigned(); m.RefreshInputGreyOut(); m.PlaySound(SoundID.MENU_Button_Successfully_Assigned); return true;
    }
    public static bool Before_Singal(Menu.InputOptionsMenu m, Menu.MenuObject o, string s)
    {
        if (s is not ("KEYBOARD_DEFAULTS" or "GAMEPAD_DEFAULTS")) return true;
        if (s == "KEYBOARD_DEFAULTS") { m.PlaySound(SoundID.MENU_Button_Standard_Button_Pressed); m.CurrentControlSetup.mouseButtonMappings.Clear(); m.RefreshInputGreyOut(); }
        return false;
    }
    public static void UpdateConnectedControllerLabels(Menu.InputOptionsMenu m) { m.currentGamepads = new(); m.currentJoystickObjects = new(); }
}
[Patch("Menu.InputOptionsMenu/InputSelectButton")]
public static class InputButtonP
{
    public static bool IsInputDeviceCurrentlyAvailable(Menu.Menu m, bool gamepad, int player) => !gamepad && player == 0;
    public static string ButtonText(Menu.Menu menu, bool gamepad, int player, int button, bool tester)
    {
        var m = (Menu.InputOptionsMenu)menu; if (gamepad || player != 0) return "-";
        return ControlSetupP.Label(m.manager.rainWorld.options.controls[player], m.inputActions[button][0], m.inputAxesPositive[button]);
    }
    public static void Clicked(Menu.InputOptionsMenu.InputSelectButton b)
    {
        var m = (Menu.InputOptionsMenu)b.menu; if (m.settingInput.HasValue) return;
        InputMenuP.armed = false; m.mouseModeBeforeAssigningInput = m.manager.menuesMouseMode; m.settingInput = new RWCustom.IntVector2(b.gamepad ? Menu.InputOptionsMenu.GAMEPAD_ASSIGNMENT : Menu.InputOptionsMenu.KEYBOARD_ASSIGNMENT, b.index);
        m.PlaySound(SoundID.MENU_Button_Standard_Button_Pressed);
    }
}
[Patch("Rewired.InputMapper")]
public static class InputMapperP
{
    public static void ctor_(Rewired.InputMapper m) { } public static void Stop(Rewired.InputMapper m) { } public static void RemoveAllEventListeners(Rewired.InputMapper m) { }
    public static Rewired.InputMapper.Status get_status(Rewired.InputMapper m) => Rewired.InputMapper.Status.Idle;
    public static Rewired.InputMapper.Options get_options(Rewired.InputMapper m) => new();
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
    public static bool Any => now.Count > 0 || touch.Count > 0 || buttons != 0;
    // The buttons on a touch screen stand for actions, not for keys: "T:0,1" is action 0, forwards.
    static HashSet<string> touch = new(), touchBefore = new();
    public static bool Touched(int a, bool up, bool only) { var t = $"T:{a},{(up ? 1 : 0)}"; return touch.Contains(t) && !(only && touchBefore.Contains(t)); }
    public static float Wheel => wheel;
    // codes: browser key names, separated by spaces
    public static void Set(string codes, float x, float y, int mask, float scroll)
    {
        touchBefore = touch; touch = new(); before = now; lastButtons = buttons; now = new(); buttons = mask; mouse = new Vector2(x, y); wheel = scroll;
        foreach (var c in codes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) if (c.StartsWith("T:")) touch.Add(c); else if (Code(c) is { } k) { now.Add(k); if (!before.Contains(k)) Latest = k; }
        for (int b = 0; b < 3; b++) if (ButtonDown(b)) LatestButton = b;
    }
    static KeyCode? Code(string c) => c switch
    {
        "ArrowLeft" => KeyCode.LeftArrow, "ArrowRight" => KeyCode.RightArrow, "ArrowUp" => KeyCode.UpArrow, "ArrowDown" => KeyCode.DownArrow,
        "ShiftLeft" => KeyCode.LeftShift, "ShiftRight" => KeyCode.RightShift, "ControlLeft" => KeyCode.LeftControl, "ControlRight" => KeyCode.RightControl, "Enter" => KeyCode.Return, "NumpadEnter" => KeyCode.KeypadEnter, "AltLeft" => KeyCode.LeftAlt, "AltRight" => KeyCode.RightAlt,
        "BracketLeft" => KeyCode.LeftBracket, "BracketRight" => KeyCode.RightBracket, "Equal" => KeyCode.Equals, "Backquote" => KeyCode.BackQuote, "IntlBackslash" => KeyCode.Backslash,
        "NumpadAdd" => KeyCode.KeypadPlus, "NumpadSubtract" => KeyCode.KeypadMinus, "NumpadMultiply" => KeyCode.KeypadMultiply, "NumpadDivide" => KeyCode.KeypadDivide, "NumpadDecimal" => KeyCode.KeypadPeriod,
        _ when c.Length == 7 && c.StartsWith("Numpad") && char.IsDigit(c[6]) => (KeyCode)(c[6] - '0' + (int)KeyCode.Keypad0),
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
    public static string Typed()
    {
        var s = ""; bool shift = Held(KeyCode.LeftShift) || Held(KeyCode.RightShift);
        foreach (var k in now) if (!before.Contains(k)) s += k switch
        {
            >= KeyCode.A and <= KeyCode.Z => ((char)((shift ? 'A' : 'a') + (k - KeyCode.A))).ToString(), >= KeyCode.Alpha0 and <= KeyCode.Alpha9 when !shift => ((int)(k - KeyCode.Alpha0)).ToString(), >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => ((int)(k - KeyCode.Keypad0)).ToString(),
            KeyCode.Space => " ", KeyCode.Period or KeyCode.KeypadPeriod => ".", KeyCode.Comma => ",", KeyCode.Minus => shift ? "_" : "-", KeyCode.Backspace => "\b", KeyCode.Return or KeyCode.KeypadEnter => "\r", _ => ""
        };
        return s;
    }
    // The last key and mouse button pressed since Forget. The game looks less often than the screen is drawn, so a press has to wait for it.
    public static KeyCode Latest; public static int LatestButton = -1;
    public static void Forget() { Latest = KeyCode.None; LatestButton = -1; }
    public static string Name(KeyCode k) => k switch
    {
        KeyCode.LeftArrow => "Left Arrow", KeyCode.RightArrow => "Right Arrow", KeyCode.UpArrow => "Up Arrow", KeyCode.DownArrow => "Down Arrow", KeyCode.LeftShift => "Left Shift", KeyCode.RightShift => "Right Shift",
        KeyCode.LeftControl => "Left Control", KeyCode.RightControl => "Right Control", KeyCode.LeftAlt => "Left Alt", KeyCode.RightAlt => "Right Alt", KeyCode.Return => "Enter", KeyCode.Escape => "Esc",
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => ((int)k - (int)KeyCode.Alpha0).ToString(), >= KeyCode.Keypad0 and <= KeyCode.Keypad9 => "Numpad " + ((int)k - (int)KeyCode.Keypad0),
        KeyCode.Comma => ",", KeyCode.Period => ".", KeyCode.Slash => "/", KeyCode.Semicolon => ";", KeyCode.Quote => "'", KeyCode.LeftBracket => "[", KeyCode.RightBracket => "]", KeyCode.Backslash => "\\", KeyCode.Minus => "-", KeyCode.Equals => "=", KeyCode.BackQuote => "`",
        _ => k.ToString()
    };
}

[Patch("UnityEngine.Input")]
public static class InputP
{
    public static bool GetKey(KeyCode k) => Keys.Held(k); public static bool GetKeyDown(KeyCode k) => Keys.Pressed(k);
    public static bool GetKey(string k) => Keys.Held(Keys.Named(k)); public static bool GetKeyDown(string k) => Keys.Pressed(Keys.Named(k));
    public static bool GetMouseButton(int b) => Keys.Button(b); public static bool GetMouseButtonDown(int b) => Keys.ButtonDown(b); public static bool GetMouseButtonUp(int b) => Keys.ButtonUp(b);
    public static Vector3 get_mousePosition() => Keys.Mouse; public static bool get_anyKey() => Keys.Any;
    public static float GetAxis(string n) => n == "Mouse ScrollWheel" ? Keys.Wheel : 0f;
    public static string get_inputString() => Keys.Typed();
}

[Patch("Rewired.ReInput")]
public static class ReInputP
{
    public static Rewired.ReInput.PlayerHelper get_players() => (Rewired.ReInput.PlayerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.PlayerHelper));
    public static Rewired.ReInput.ControllerHelper get_controllers() => (Rewired.ReInput.ControllerHelper)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.ReInput.ControllerHelper));
    public static bool get_isReady() => false;
    public static bool CheckInitialized() => false; // the original writes a page of warnings every time
    public static Rewired.Interfaces.IUserDataStore get_userDataStore() => new Store();
    // Controls are saved with the game's options instead.
    sealed class Store : Rewired.Interfaces.IUserDataStore
    {
        public void Save() { } public void Load() { }
        public void SaveControllerData(int p, Rewired.ControllerType t, int c) { } public void SaveControllerData(Rewired.ControllerType t, int c) { } public void SavePlayerData(int p) { } public void SaveInputBehavior(int p, int b) { }
        public void LoadControllerData(int p, Rewired.ControllerType t, int c) { } public void LoadControllerData(Rewired.ControllerType t, int c) { } public void LoadPlayerData(int p) { } public void LoadInputBehavior(int p, int b) { }
    }
}
[Patch("Rewired.ReInput/ControllerHelper")]
public static class ControllerHelperP
{
    static readonly Rewired.Mouse mouse = (Rewired.Mouse)RuntimeHelpers.GetUninitializedObject(typeof(Rewired.Mouse));
    public static Rewired.Mouse get_Mouse(Rewired.ReInput.ControllerHelper h) => mouse;
    public static IList<Rewired.Joystick> get_Joysticks(Rewired.ReInput.ControllerHelper h) => new List<Rewired.Joystick>();
}
[Patch("Rewired.Controller")] public static class ControllerP { public static bool GetAnyButton(Rewired.Controller c) => Keys.Button(0) || Keys.Button(1); }
[Patch("Rewired.ReInput/PlayerHelper")]
public static class PlayerHelperP
{
    public static int get_allPlayerCount(Rewired.ReInput.PlayerHelper h) => 0;
    public static IList<Rewired.Player> GetPlayers(Rewired.ReInput.PlayerHelper h, bool sys) => new List<Rewired.Player>();
    public static Rewired.Player GetPlayer(Rewired.ReInput.PlayerHelper h, int i) => null;
}
[Patch("Options")] public static class OptionsP { public static void LoadControllerOptions(Options o) { } public static void ReassignAllJoysticks(Options o) { } }
[Patch("ModManager")]
public static class ModManagerP
{
    // These watch other people's mods for errors, through hooks that cannot work here.
    public static void WrapModInitHooks() { } public static bool CheckInitIssues(Action<string> report) => false;
}
// Unity calls this every frame. Mods may hook it, so the runner goes through it too.
[Patch("RainWorld")] public static class RainWorldP { public static void Update(RainWorld r) { if (r.LoadModResourcesCheck) r.LoadModResources(); r.processManager.Update(Env.DeltaTime); } }
[Patch("Player")] public static class PlayerP { public static Func<Player, int, bool, bool> Throw = (_, _, _) => true; public static bool Before_ThrowObject(Player p, int grasp, bool eu) => Throw(p, grasp, eu); }
[Patch("Menu.ModdingMenu")]
public static class ModdingMenuP
{
    public const string AddZip = "RAINWEB_ADD_MOD"; public static Action<string> Ask = _ => { };
    // Mods with code only start together with the game. On a computer this button closes it.
    public static bool Before_Singal(Menu.ModdingMenu m, Menu.MenuObject sender, string message)
    {
        if (message == AddZip) { m.PlaySound(SoundID.MENU_Button_Standard_Button_Pressed); Ask("add-mod"); return false; }
        if (message == "RESTART") { Ask("restart"); return false; }
        return true;
    }
}
[Patch("ModManager/ModApplyer")] public static class ModApplyerP { public static bool Changed; public static bool Before_Start(object a, bool bad) => Changed = true; }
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
    // Only used to notice that a mod changed. Reading every file for that would take minutes.
    public static string CreateDirectoryMd5(string path, string root) => Files.Stamp();
}
[Patch("Kittehface.Framework20.UserInput")] public static class UserInputP { public static void SetUserCount(int a, int b) { } public static void SetUserCount(int a) { } public static void SetForceDisconnectControllers(bool b) { } }
[Patch("Watcher.LevelTexCombiner")] public static class LevelTexCombinerP { public static void RemoveAllBuffers(object c) { } public static void UnSetGlobals(object c) { } }
[Patch("Kittehface.Framework20.Platform")] public static class PlatformP { public static bool get_systemMenuShowingExplicit() => false; public static bool get_systemMenuShowing() => false; public static bool get_initialized() => false; }
[Patch("Menu.MainMenu/UnlockCheatSequence")] public static class CheatP { public static void Update(object o, RainWorld r) { } }

// Browsers' .NET has no MD5, which the game uses as a checksum on its save file and to pick colours in Dev Tools.
public sealed class OwnMd5 : System.Security.Cryptography.MD5
{
    readonly MemoryStream all = new(); public override void Initialize() => all.SetLength(0);
    protected override void HashCore(byte[] b, int at, int n) => all.Write(b, at, n); protected override byte[] HashFinal() => CustomP.Md5(all.ToArray());
}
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
[Patch("Menu.Remix.MixedUI.OpKeyBinder")]
public static class OpKeyBinderP
{
    // Remembers which keys the game itself uses, so a mod's key picker can warn about a clash.
    public static void _InitBoundKey()
    {
        var all = Menu.Remix.MixedUI.OpKeyBinder._BoundKey = new(); var c = RWCustom.Custom.rainWorld.options.controls[0];
        foreach (var (a, up) in new[] { (0, true), (3, true), (4, true), (5, true), (11, true), (34, true), (1, true), (1, false), (2, true), (2, false) })
            all[$"{Menu.Remix.MixedUI.OpKeyBinder.VANILLA}{Menu.Remix.MixedUI.OpKeyBinder.SEP}0-{a}{(up ? "" : "-")}"] = ControlSetupP.KeyCodeFromAction(c, a, 0, up).ToString();
    }
}
[Patch("Kittehface.Framework20.UserData")] public static class UserDataP { public static string GetPersistentDataPath() => Env.Persistent; }
