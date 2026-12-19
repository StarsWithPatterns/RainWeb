// The RainWeb entry in the Remix menu, and its mini map.
using RainWeb.Shim;
using RWCustom;
using UnityEngine;

namespace RainWeb;

public static class RainWebMod
{
    public const string Id = "rainweb";
    public static bool On { get { foreach (var m in ModManager.ActiveMods) if (m.id == Id) return true; return false; } }
    // Puts the entry next to the mods in the player's game folder.
    public static void Install()
    {
        foreach (var n in new[] { "modinfo.json", "thumbnail.png" })
        {
            using var s = typeof(RainWebMod).Assembly.GetManifestResourceStream(n); var b = new byte[s.Length]; s.ReadExactly(b); Files.Own($"mods/{Id}/{n}", b);
        }
    }
    static MiniMap map; static object menu;
    public static bool OnMap(Vector3 mouse) => map?.Covers(mouse) ?? false;
    public static void Update(RainWorld rw)
    {
        var at = rw.processManager.currentMainLoop; Jukebox.Update(rw);
        if (at is Menu.ModdingMenu r && !ReferenceEquals(menu, r)) { menu = r; AddMods.Open(r); }
        if (at is Menu.ModdingMenu open) AddMods.Update(open);
        if (at is Menu.MainMenu m && !ReferenceEquals(menu, m)) { menu = m; if (On) Jukebox.AddButton(m); }
        if (at is RainWorldGame g && On) { if (map == null || map.Game != g) { map?.Remove(); map = new MiniMap(g); } map.Update(); Aim.Update(g); }
        else if (map != null) { map.Remove(); map = null; Aim.Hide(); }
    }
}

// Drawn from the region's own map picture. One point of it is one tile, and it holds three layers above each other.
public sealed class MiniMap(RainWorldGame game)
{
    enum Size { Hidden, Small, Big }
    static Size size = Load(); static string Kept => Env.Persistent + "/rainweb.txt";
    static Size Load() { try { return Files.File_Exists(Kept) && Enum.TryParse<Size>(Files.File_ReadAllText(Kept).Trim(), out var s) ? s : Size.Small; } catch { return Size.Small; } }

    public readonly RainWorldGame Game = game;
    readonly FContainer box = new(); FContainer parent; World world; Color32[] flat; int W, H; Size shown = Size.Hidden; int cx, cy; float age;
    FSprite view, you, ring; FLabel hint; Texture2D picture; readonly List<Mark> marks = new();
    sealed class Mark { public Vector2 At; public bool Gate; public FSprite Icon, Dot; public FLabel Text, Shade; }
    static readonly Color ShelterColor = new(0.45f, 1f, 0.6f), GateColor = new(1f, 0.8f, 0.3f), Frame = new(0.55f, 0.6f, 0.7f);
    static readonly Color32 Empty = new(9, 10, 15, 220), Border = new(112, 122, 143, 255);

    (int w, int h) Extent => shown == Size.Big ? (900, 520) : (230, 150);
    Vector2 Middle { get { var (w, h) = Extent; return shown == Size.Big ? new Vector2(683, 384) : new Vector2(1366 - 16 - w / 2, 768 - 16 - h / 2); } }
    static Vector2 Place(AbstractRoom r) => r.mapPos / 3f + new Vector2(10, 10);

    public void Remove() { box.RemoveAllChildren(); box.RemoveFromContainer(); parent = null; }

    public void Update()
    {
        var hud = Game.cameras[0]?.hud; var w = Game.world; age += Env.DeltaTime;
        bool can = hud != null && w?.region != null && !w.singleRoomWorld && Game.pauseMenu == null && hud.map is not { visible: true };
        if (can && Keys.Pressed(KeyCode.N)) Next(); else if (can && size != Size.Hidden && shown != Size.Hidden && Keys.ButtonDown(0) && Inside(Keys.Mouse)) Next();
        if (!can || size == Size.Hidden) { box.isVisible = false; return; }
        var c = Game.cameras[0].ReturnFContainer("HUD2"); if (parent != c) { box.RemoveFromContainer(); c.AddChild(box); parent = c; }
        if (w != world) { world = w; flat = null; shown = Size.Hidden; Paint(); }
        if (flat == null) { box.isVisible = false; return; }
        if (shown != size) Build();
        if (Player() is { } p) Draw(p);
    }
    void Next() { size = (Size)(((int)size + 1) % 3); Files.File_WriteAllText(Kept, size.ToString()); }
    public bool Covers(Vector3 m) => box.isVisible && Inside(m);
    bool Inside(Vector3 m) { var (w, h) = Extent; var c = Middle; return Math.Abs(m.x - c.x) <= w / 2 && Math.Abs(m.y - c.y) <= h / 2; }

    // Where the player is on the map picture. In a pipe, this is the room the pipe belongs to.
    Vector2? Player()
    {
        var a = Game.Players.Count > 0 ? Game.Players[0] : null; if (a == null || a.pos.room < world.firstRoomIndex || a.pos.room >= world.firstRoomIndex + world.NumberOfRooms) return null;
        var r = world.GetAbstractRoom(a.pos.room); if (r == null || r.offScreenDen) return null;
        var v = Place(r); if (a.realizedCreature is { room: { } room } body && room.abstractRoom == r) v += body.mainBodyChunk.pos / 20f - new Vector2(r.size.x, r.size.y) / 2f;
        return v;
    }

    // Puts the three layers on top of each other, the front one last.
    void Paint()
    {
        var name = world.region.name; var t = new Texture2D(1, 1);
        string Find(string n) { var f = AssetManager.ResolveFilePath(Path.Combine("World", name, $"map_{n}.png")); return Files.File_Exists(f) ? f : null; }
        var path = Find(WorldLoader.MapNameManipulator(name, Game)) ?? Find($"{name}-{Game.StoryCharacter?.value}") ?? Find(name); if (path == null || !Tex.LoadPng(t, Files.File_ReadAllBytes(path))) return;
        var s = Tex.Of(t); var px = s.Pixels; W = s.W; H = s.H / 3; flat = new Color32[W * H]; Array.Fill(flat, Empty);
        Color32[] open = [new(138, 152, 176, 255), new(84, 94, 114, 255), new(50, 57, 72, 255)], solid = [new(20, 22, 30, 255), new(17, 19, 26, 255), new(14, 16, 22, 255)], water = [new(66, 124, 168, 255), new(46, 84, 116, 255), new(32, 58, 80, 255)];
        for (int l = 2; l >= 0; l--)
            for (int i = 0, o = l * W * H; i < W * H; i++)
            {
                var c = px[o + i]; if (c.g > 127 || c.a < 128) continue;
                flat[i] = c.r < 77 ? solid[l] : c.b > c.r * 0.7f && c.r > 178 ? water[l] : open[l];
            }
        marks.Clear(); var here = world.region.name;
        foreach (var r in world.abstractRooms)
            if ((r.shelter || r.gate) && !world.DisabledMapRooms.Contains(r.name)) marks.Add(new Mark { At = Place(r), Gate = r.gate, Text = r.gate ? new FLabel(Custom.GetFont(), Leads(r.name, here)) : null });
    }
    // "GATE_SU_HI" seen from SU leads to HI. Expansions rename some regions for some slugcats.
    string Leads(string gate, string here)
    {
        var p = gate.Split('_'); if (p.Length < 3) return "";
        var mine = Region.GetVanillaEquivalentRegionAcronym(here); string Full(string a) => Region.GetRegionFullName(Region.GetProperRegionAcronym(Game.TimelinePoint, a), Game.StoryCharacter);
        bool Same(string a) => a == here || Region.GetVanillaEquivalentRegionAcronym(a) == mine;
        return Same(p[1]) ? Full(p[2]) : Same(p[2]) ? Full(p[1]) : $"{Full(p[1])} / {Full(p[2])}";
    }

    void Build()
    {
        shown = size; box.RemoveAllChildren(); var (w, h) = Extent; var c = Middle; var name = "rainweb_map_" + shown; cx = cy = int.MinValue;
        picture = new Texture2D(w, h) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp }; Futile.atlasManager.UnloadAtlas(name); Futile.atlasManager.LoadAtlasFromTexture(name, picture, false);
        void Add(FNode n) => box.AddChild(n);
        Add(view = new FSprite(name, true) { x = c.x, y = c.y });
        foreach (var m in marks)
        {
            Add(m.Dot = new FSprite("Circle20", true) { color = new Color(0.02f, 0.02f, 0.04f), scale = 0.95f, alpha = 0.75f });
            Add(m.Icon = new FSprite(m.Gate ? "ShortcutGate" : "ShortcutShelter", true) { color = m.Gate ? GateColor : ShelterColor });
            if (m.Text == null) continue;
            Add(m.Shade = new FLabel(Custom.GetFont(), m.Text.text) { color = new Color(0, 0, 0), alpha = 0.9f }); m.Text.color = GateColor; Add(m.Text);
        }
        Add(ring = new FSprite("Circle20", true) { color = new Color(1, 1, 1) }); Add(you = new FSprite("Circle4", true) { color = new Color(1, 1, 1) });
        Add(hint = new FLabel(Custom.GetFont(), shown == Size.Big ? $"{Region.GetRegionFullName(world.region.name, Game.StoryCharacter)}     N: hide the map" : "N: bigger map") { x = c.x, y = c.y - h / 2 - 12, color = Frame }); age = 0;
    }

    void Draw(Vector2 p)
    {
        box.isVisible = true; var (w, h) = Extent; var c = Middle; int step = shown == Size.Big ? 40 : 1;
        int nx = (int)Math.Round(p.x / step) * step, ny = (int)Math.Round(p.y / step) * step;
        if (shown == Size.Big) { nx = Fit(nx, w, W); ny = Fit(ny, h, H); }
        if (nx != cx || ny != cy) { cx = nx; cy = ny; Copy(w, h); }
        Vector2 On(Vector2 v) => new(v.x - cx, v.y - cy);
        var me = On(p); you.x = ring.x = c.x + me.x; you.y = ring.y = c.y + me.y; float beat = (float)(Env.Clock * 0.9 % 1); ring.scale = 0.25f + beat * 0.7f; ring.alpha = (1 - beat) * 0.8f;
        hint.alpha = shown == Size.Big ? 1 : Math.Clamp(10 - age, 0, 1);
        Mark near = null; float best = float.MaxValue; foreach (var m in marks) if (!m.Gate && (m.At - p).sqrMagnitude < best) { best = (m.At - p).sqrMagnitude; near = m; }
        float mx = w / 2f - 10, my = h / 2f - 10; var rows = new List<(Mark m, Vector2 v, bool right)>();
        foreach (var m in marks)
        {
            var v = On(m.At); bool inside = Math.Abs(v.x) <= mx && Math.Abs(v.y) <= my; bool show = inside || m.Gate || m == near;
            m.Icon.isVisible = m.Dot.isVisible = show; if (m.Text != null) m.Text.isVisible = m.Shade.isVisible = show; if (!show) continue;
            // Things outside the picture wait at its edge, in their direction.
            if (!inside) { float k = Math.Max(Math.Abs(v.x) / mx, Math.Abs(v.y) / my); v /= k; }
            m.Icon.x = m.Dot.x = c.x + v.x; m.Icon.y = m.Dot.y = c.y + v.y; m.Icon.alpha = inside ? 1 : 0.75f;
            if (m.Text != null) rows.Add((m, v, v.x > 0));
        }
        foreach (var side in rows.GroupBy(r => r.right))
        {
            float last = float.MaxValue; // keeps names from covering each other
            foreach (var (m, v, right) in side.OrderByDescending(r => r.v.y))
            {
                float y = Math.Min(v.y, last - 13); last = y; y = Math.Max(y, -h / 2f + 8);
                m.Text.alignment = m.Shade.alignment = right ? FLabelAlignment.Right : FLabelAlignment.Left; m.Text.x = (int)(c.x + v.x + (right ? -11 : 11)) + 0.5f; m.Text.y = (int)(c.y + y) + 0.5f; m.Shade.x = m.Text.x + 1; m.Shade.y = m.Text.y - 1;
            }
        }
    }
    static int Fit(int at, int view, int all) => all <= view ? all / 2 : Math.Clamp(at, view / 2, all - view / 2);
    void Copy(int w, int h)
    {
        var s = Tex.Of(picture); var to = s.Pixels; Array.Fill(to, Empty); int left = cx - w / 2, low = cy - h / 2, from = Math.Max(0, left), until = Math.Min(W, left + w);
        if (until > from) for (int y = 0; y < h; y++) if (low + y >= 0 && low + y < H) Array.Copy(flat, (low + y) * W + from, to, y * w + from - left, until - from);
        Array.Fill(to, Border, 0, w * 2); Array.Fill(to, Border, w * (h - 2), w * 2); for (int y = 0; y < h; y++) { int o = y * w; to[o] = to[o + 1] = to[o + w - 2] = to[o + w - 1] = Border; }
        s.Dirty = true;
    }
}
