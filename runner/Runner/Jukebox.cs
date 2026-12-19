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
    public static void Play(int i) { source ??= new GameObject("rainweb music").AddComponent<AudioSource>(); source.Stop(); now = i; held = false; source.clip = Sound.Bundle("music_songs")[Songs[i].Name]; source.time = 0; source.volume = Level; source.Play(); }
    public static void Pause() { if (!Playing) return; held = !held; if (held) source.Pause(); else source.UnPause(); }
    public static void Stop() { if (!Playing) return; source.Stop(); now = -1; held = false; }
    public static void Skip(int by) => Play(Shuffle ? dice.Next(Songs.Count) : ((now < 0 ? 0 : now + by) % Songs.Count + Songs.Count) % Songs.Count);
    static float Level { get { var rw = RWCustom.Custom.rainWorld; return Mathf.Clamp01(Mathf.Pow(rw.options.musicVolume, rw.processManager.soundLoader.volumeExponent)); } }

    public static void AddButton(Menu.MainMenu m) => m.AddMainMenuButton(new Menu.SimpleButton(m, m.pages[0], "MUSIC", "RAINWEB_MUSIC", Vector2.zero, new Vector2(m.mainMenuButtons[0].size.x, 30)), () => { m.PlaySound(SoundID.MENU_Switch_Page_In); m.manager.ShowDialog(new MusicDialog(m.manager)); }, 1);

    public static void Update(RainWorld rw)
    {
        if (!Playing) return; var pm = rw.processManager;
        if (pm.currentMainLoop is not Menu.Menu || pm.currentMainLoop is Menu.SlideShow) { Stop(); return; } // the game has music of its own
        source.volume = Level; if (pm.musicPlayer is { } mp) { mp.nextSong = null; if (mp.song is { FadingOut: false } s) s.FadeOut(20); }
        if (!held && !source.isPlaying) { if (Loop) Play(now); else Skip(1); }
    }
}

public sealed class MusicDialog : Menu.Dialog
{
    const int Columns = 3, Rows = 14; int page; readonly Menu.SimpleButton[] list = new Menu.SimpleButton[Columns * Rows];
    readonly Menu.SimpleButton pause, shuffle, loop; readonly Menu.MenuLabel title, where; readonly Menu.MenuObject first;
    static int Pages => (Jukebox.Songs.Count + Columns * Rows - 1) / (Columns * Rows);

    public MusicDialog(ProcessManager manager) : base("", new Vector2(960, 640), manager)
    {
        Menu.SimpleButton Button(string text, string signal, float x, float y, float w) { var b = new Menu.SimpleButton(this, dialogPage, text, signal, pos + new Vector2(x, y), new Vector2(w, 30)); dialogPage.subObjects.Add(b); return b; }
        Menu.MenuLabel Label(string text, float y, bool big) { var l = new Menu.MenuLabel(this, dialogPage, text, pos + new Vector2(0, y), new Vector2(960, 24), big, null); dialogPage.subObjects.Add(l); return l; }
        title = Label("", 596, true); where = Label("", 572, false);
        for (int i = 0; i < list.Length; i++) list[i] = Button("", "SONG" + i, 30 + i / Rows * 302, 528 - i % Rows * 34, 296);
        Button("PAGE BACK", "PAGE-", 30, 40, 92); Button("PAGE NEXT", "PAGE+", 130, 40, 92); Button("PREVIOUS", "SKIP-", 246, 40, 90); pause = Button("PAUSE", "PAUSE", 344, 40, 90); Button("NEXT", "SKIP+", 442, 40, 90);
        shuffle = Button("", "SHUFFLE", 540, 40, 120); loop = Button("", "LOOP", 668, 40, 120); first = Button("CLOSE", "CLOSE", 830, 40, 100);
        if (Jukebox.Current is { } c) page = Jukebox.Songs.IndexOf(c) / list.Length; Show(); selectedObject = list[0];
    }
    static string Clock(float s) => $"{(int)s / 60}:{(int)s % 60:00}";
    void Show()
    {
        for (int i = 0; i < list.Length; i++)
        {
            int n = page * list.Length + i; bool there = n < Jukebox.Songs.Count; var s = there ? Jukebox.Songs[n] : null; var t = s?.Title ?? ""; if (t.Length > 34) t = t[..33] + "…";
            list[i].menuLabel.text = there ? $"{t}   {Clock(s.Length)}" : ""; list[i].buttonBehav.greyedOut = !there; list[i].toggled = there && s == Jukebox.Current;
        }
    }
    public override void Update()
    {
        base.Update(); var c = Jukebox.Current;
        title.text = c?.Title ?? "Music"; where.text = c != null ? $"{Clock(Jukebox.Time)} / {Clock(c.Length)}{(Jukebox.Held ? "   paused" : "")}" : $"{Jukebox.Songs.Count} songs. Page {page + 1} of {Pages}";
        pause.menuLabel.text = Jukebox.Playing ? Jukebox.Held ? "PLAY" : "PAUSE" : "PLAY"; shuffle.menuLabel.text = "SHUFFLE: " + (Jukebox.Shuffle ? "ON" : "OFF"); loop.menuLabel.text = "REPEAT: " + (Jukebox.Loop ? "ON" : "OFF"); Show();
    }
    public override void Singal(Menu.MenuObject sender, string m)
    {
        PlaySound(m == "CLOSE" ? SoundID.MENU_Switch_Page_Out : SoundID.MENU_Button_Standard_Button_Pressed);
        if (m.StartsWith("SONG")) { int n = page * list.Length + int.Parse(m[4..]); if (n < Jukebox.Songs.Count) Jukebox.Play(n); }
        else if (m == "PAGE-") page = (page + Pages - 1) % Pages; else if (m == "PAGE+") page = (page + 1) % Pages;
        else if (m == "SKIP-") Jukebox.Skip(-1); else if (m == "SKIP+") Jukebox.Skip(1);
        else if (m == "PAUSE") { if (Jukebox.Playing) Jukebox.Pause(); else Jukebox.Skip(0); }
        else if (m == "SHUFFLE") Jukebox.Shuffle = !Jukebox.Shuffle; else if (m == "LOOP") Jukebox.Loop = !Jukebox.Loop;
        else if (m == "CLOSE") manager.StopSideProcess(this);
        if (m.StartsWith("S") && Jukebox.Current is { } c) page = Jukebox.Songs.IndexOf(c) / list.Length;
    }
}
