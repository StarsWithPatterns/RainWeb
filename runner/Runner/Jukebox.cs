// Plays the game's own songs from the main menu. Part of the RainWeb entry in the Remix menu.
using RainWeb.Shim;
using UnityEngine;

namespace RainWeb;

public static class Jukebox
{
    public sealed record Song(string Name, string Title, float Length);
    static List<Song> songs; static AudioSource source; static int now = -1; static bool held;
    public static bool Shuffle, Loop;
    static readonly System.Random dice = new();

    public static List<Song> Songs => songs ??= Sound.Bundle("music_songs").Select(p => new Song(p.Key, Title(p.Key), Sound.Of(p.Value).Length)).Where(s => s.Length >= 30).OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
    // "RW_24 - Kayava" becomes "Kayava", and "RW_Intro_Theme" becomes "Intro Theme".
    static string Title(string n) { int i = n.IndexOf(" - ", StringComparison.Ordinal); if (i > 0) return n[(i + 3)..]; var p = n.Split('_'); return string.Join(' ', p.Length > 1 && p[0] is "RW" or "NA" or "BM" or "RWTW" or "WMPA" ? p.Skip(1) : p); }

    public static bool Playing => now >= 0; public static bool Held => held; public static Song Current => now < 0 ? null : Songs[now];
    public static float Time => source == null ? 0 : source.time;
    public static void Play(int i) { Threat.Stop(); source ??= new GameObject("rainweb music").AddComponent<AudioSource>(); source.Stop(); now = i; held = false; source.clip = Sound.Bundle("music_songs")[Songs[i].Name]; source.time = 0; source.volume = Level; source.Play(); }
    public static void Pause() { if (!Playing) return; held = !held; if (held) source.Pause(); else source.UnPause(); }
    public static void Stop() { if (!Playing) return; source.Stop(); now = -1; held = false; }
    public static void Skip(int by) => Play(Shuffle ? dice.Next(Songs.Count) : ((now < 0 ? 0 : now + by) % Songs.Count + Songs.Count) % Songs.Count);
    static float Level { get { var rw = RWCustom.Custom.rainWorld; return Mathf.Clamp01(Mathf.Pow(rw.options.musicVolume, rw.processManager.soundLoader.volumeExponent)); } }

    public static void AddButton(Menu.MainMenu m) => m.AddMainMenuButton(new Menu.SimpleButton(m, m.pages[0], "MUSIC", "RAINWEB_MUSIC", Vector2.zero, new Vector2(m.mainMenuButtons[0].size.x, 30)), () => { m.PlaySound(SoundID.MENU_Switch_Page_In); m.manager.ShowDialog(new MusicDialog(m.manager)); }, 1);

    public static void Update(RainWorld rw)
    {
        if (!Playing && !Threat.Playing) return; var pm = rw.processManager;
        if (pm.currentMainLoop is not Menu.Menu || pm.currentMainLoop is Menu.SlideShow) { Stop(); Threat.Stop(); return; } // the game has music of its own
        Threat.Update(Level); if (pm.musicPlayer is { } mp) { mp.nextSong = null; if (mp.song is { FadingOut: false } s) s.FadeOut(20); }
        if (!Playing) return; source.volume = Level;
        if (!held && !source.isPlaying) { if (Loop) Play(now); else Skip(1); }
    }
}

public sealed class MusicDialog : Menu.Dialog
{
    const int Columns = 3, Rows = 14, PerPage = Columns * Rows; int page; static bool threat;
    readonly List<(Menu.PositionedMenuObject item, Vector2 home, bool? threat)> items = new(); // which page each thing is on, or both
    readonly Menu.SimpleButton[] list = new Menu.SimpleButton[PerPage], loops = new Menu.SimpleButton[10]; readonly List<Menu.SimpleButton> places = new();
    readonly Menu.SimpleButton pause, shuffle, loop, tab, less, more, mix; readonly Menu.MenuLabel title, where, danger, help;
    static int Pages => (Jukebox.Songs.Count + PerPage - 1) / PerPage;

    public MusicDialog(ProcessManager manager) : base("", new Vector2(960, 640), manager)
    {
        Menu.SimpleButton Button(string text, string signal, float x, float y, float w, bool? on = null) { var b = new Menu.SimpleButton(this, dialogPage, text, signal, pos + new Vector2(x, y), new Vector2(w, 30)); dialogPage.subObjects.Add(b); items.Add((b, b.pos, on)); return b; }
        Menu.MenuLabel Label(string text, float x, float y, float w, bool big, bool? on = null) { var l = new Menu.MenuLabel(this, dialogPage, text, pos + new Vector2(x, y), new Vector2(w, 24), big, null); dialogPage.subObjects.Add(l); items.Add((l, l.pos, on)); return l; }
        title = Label("", 180, 596, 600, true); where = Label("", 180, 572, 600, false); tab = Button("", "TAB", 790, 584, 140);
        for (int i = 0; i < PerPage; i++) list[i] = Button("", "SONG" + i, 30 + i / Rows * 302, 528 - i % Rows * 34, 296, false);
        Button("PAGE BACK", "PAGE-", 30, 40, 92, false); Button("PAGE NEXT", "PAGE+", 130, 40, 92, false); Button("PREVIOUS", "SKIP-", 246, 40, 90, false); Button("NEXT", "SKIP+", 442, 40, 90, false);
        shuffle = Button("", "SHUFFLE", 540, 40, 120, false); loop = Button("", "LOOP", 668, 40, 120, false);
        pause = Button("PAUSE", "PAUSE", 344, 40, 90); Button("CLOSE", "CLOSE", 830, 40, 100);
        int half = (Threat.Regions.Count + 1) / 2; for (int i = 0; i < Threat.Regions.Count; i++) places.Add(Button(Threat.Regions[i].Name, "PLACE" + i, 30 + i / half * 302, 528 - i % half * 34, 296, true));
        float low = 528 - half * 34 - 30; danger = Label("", 30, low, 598, true, true); less = Button("LESS DANGER", "LESS", 120, low - 44, 130, true); mix = Button("OTHER LOOPS", "MIX", 264, low - 44, 130, true); more = Button("MORE DANGER", "MORE", 408, low - 44, 130, true);
        help = Label("Danger brings the loops in one by one, like in the game. Click a loop to switch it yourself.", 30, low - 84, 598, false, true);
        for (int i = 0; i < loops.Length; i++) loops[i] = Button("", "LOOP#" + i, 634, 528 - i * 34, 296, true);
        if (Jukebox.Playing) threat = false; else if (Threat.Playing) threat = true;
        Turn(); Show(); selectedObject = pause;
    }
    static string Clock(float s) => $"{(int)s / 60}:{(int)s % 60:00}";
    // Things on the other page wait far below the screen.
    void Turn() { foreach (var (item, home, on) in items) { item.pos = on == null || on == threat ? home : home - new Vector2(0, 5000); item.lastPos = item.pos; } if (Jukebox.Current is { } c) page = Jukebox.Songs.IndexOf(c) / PerPage; }
    void Show()
    {
        tab.menuLabel.text = threat ? "SONGS" : "THREAT MUSIC"; pause.menuLabel.text = (threat ? Threat.Playing && !Threat.Held : Jukebox.Playing && !Jukebox.Held) ? "PAUSE" : "PLAY"; pause.buttonBehav.greyedOut = threat && !Threat.Playing;
        if (threat)
        {
            var r = Threat.Current; title.text = r?.Name ?? "Threat music"; where.text = r != null ? $"{Clock(Threat.Time)} / {Clock(Threat.Length)}{(Threat.Held ? "   paused" : "")}" : "Pick a region";
            danger.text = r == null ? "" : $"Danger: {Threat.Danger} of {Threat.Layers}"; less.buttonBehav.greyedOut = r == null || Threat.Danger == 0; more.buttonBehav.greyedOut = r == null || Threat.Danger == Threat.Layers; mix.buttonBehav.greyedOut = r == null;
            for (int i = 0; i < places.Count; i++) places[i].toggled = r == Threat.Regions[i];
            for (int i = 0; i < loops.Length; i++) { var l = i < Threat.Loops.Count ? Threat.Loops[i] : null; loops[i].menuLabel.text = l == null ? "" : $"{l.Name}: {(Threat.Heard(l) ? "ON" : "OFF")}"; loops[i].buttonBehav.greyedOut = l == null; loops[i].toggled = l != null && Threat.Heard(l); }
            return;
        }
        var c = Jukebox.Current; title.text = c?.Title ?? "Music"; where.text = c != null ? $"{Clock(Jukebox.Time)} / {Clock(c.Length)}{(Jukebox.Held ? "   paused" : "")}" : $"{Jukebox.Songs.Count} songs. Page {page + 1} of {Pages}";
        shuffle.menuLabel.text = "SHUFFLE: " + (Jukebox.Shuffle ? "ON" : "OFF"); loop.menuLabel.text = "REPEAT: " + (Jukebox.Loop ? "ON" : "OFF");
        for (int i = 0; i < PerPage; i++)
        {
            int n = page * PerPage + i; bool there = n < Jukebox.Songs.Count; var s = there ? Jukebox.Songs[n] : null; var t = s?.Title ?? ""; if (t.Length > 34) t = t[..33] + "…";
            list[i].menuLabel.text = there ? $"{t}   {Clock(s.Length)}" : ""; list[i].buttonBehav.greyedOut = !there; list[i].toggled = there && s == c;
        }
    }
    public override void Update() { base.Update(); Show(); }
    public override void Singal(Menu.MenuObject sender, string m)
    {
        PlaySound(m == "CLOSE" ? SoundID.MENU_Switch_Page_Out : SoundID.MENU_Button_Standard_Button_Pressed); int N(string before) => int.Parse(m[before.Length..]); var playing = Jukebox.Current;
        if (m == "CLOSE") manager.StopSideProcess(this);
        else if (m == "TAB") { threat = !threat; Turn(); }
        else if (m.StartsWith("SONG")) { int n = page * PerPage + N("SONG"); if (n < Jukebox.Songs.Count) Jukebox.Play(n); }
        else if (m.StartsWith("PLACE")) Threat.Play(Threat.Regions[N("PLACE")]);
        else if (m.StartsWith("LOOP#")) { if (N("LOOP#") < Threat.Loops.Count) Threat.Flip(Threat.Loops[N("LOOP#")]); }
        else if (m == "LESS") Threat.Turn(-1); else if (m == "MORE") Threat.Turn(1); else if (m == "MIX") { if (Threat.Playing) Threat.Play(Threat.Current); }
        else if (m == "PAGE-") page = (page + Pages - 1) % Pages; else if (m == "PAGE+") page = (page + 1) % Pages;
        else if (m == "SKIP-") Jukebox.Skip(-1); else if (m == "SKIP+") Jukebox.Skip(1);
        else if (m == "PAUSE") { if (threat) { if (Threat.Playing) Threat.Pause(); } else if (Jukebox.Playing) Jukebox.Pause(); else Jukebox.Skip(0); }
        else if (m == "SHUFFLE") Jukebox.Shuffle = !Jukebox.Shuffle; else if (m == "LOOP") Jukebox.Loop = !Jukebox.Loop;
        if (Jukebox.Current is { } c && c != playing) page = Jukebox.Songs.IndexOf(c) / PerPage;
    }
}
