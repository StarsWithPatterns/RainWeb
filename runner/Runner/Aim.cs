// Throwing towards the mouse, or towards where a finger taps. Part of the RainWeb entry in the Remix menu.
// The game only throws sideways, so it makes its usual throw, and then the thing is sent the other way at the same speed.
using RainWeb.Shim;
using RWCustom;
using UnityEngine;

namespace RainWeb;

public static class Aim
{
    const string Throw = " T:4,1", Grab = " T:3,1"; // the game's own numbers for these actions
    static double clicked = -10, moved = -10; static Vector3 was; static bool ignore, busy; static FContainer cross;
    static RainWorldGame Game => Custom.rainWorld?.processManager?.currentMainLoop as RainWorldGame;
    static bool Ready(RainWorldGame g) => g is { GamePaused: false, pauseMenu: null, devUI: null } && g.manager.dialog == null && RainWebMod.On;

    // Left click throws and right click picks up. codes: what is pressed. Gives them with those actions added.
    public static string Clicks(string codes, float x, float y, int buttons)
    {
        bool left = (buttons & 1) != 0, right = (buttons & 2) != 0; if (!left) ignore = false; if ((!left && !right) || !Ready(Game)) return codes;
        if (left && !Keys.Button(0)) ignore = RainWebMod.OnMap(new Vector3(x, y, 0)); // this one belongs to the mini map
        if (left && !ignore) { clicked = Env.Clock; codes += Throw; }
        return right ? codes + Grab : codes;
    }

    // Takes the place of the game's throw. Returns true to leave it to the game.
    public static bool Thrown(Player p, int hand, bool eu)
    {
        if (busy || Env.Clock - clicked > 0.3 || p.isNPC || p.playerState.playerNumber != 0 || p.room?.game is not { } g || !Ready(g) || p.grasps[hand]?.grabbed is not { } thing) return true;
        var cam = g.cameras[0]; if (cam.room != p.room) return true;
        var way = (Vector2)Keys.Mouse + cam.pos - p.mainBodyChunk.pos; if (way.sqrMagnitude < 25) return true; way.Normalize();
        var keys = p.input[0]; int side = Math.Abs(way.x) < 0.05f ? (p.flipDirection == 0 ? 1 : p.flipDirection) : Math.Sign(way.x);
        p.flipDirection = side; p.input[0].x = side; p.input[0].y = 0; busy = true;
        try { p.ThrowObject(hand, eu); } finally { busy = false; p.input[0] = keys; }
        if (p.grasps[hand]?.grabbed == thing) return false; // some things are used instead of thrown
        foreach (var c in thing.bodyChunks) c.vel = way * c.vel.magnitude;
        if (thing is Weapon w)
        {
            // Which way it counts as flying, for what it hits and for sticking in walls.
            w.throwDir = Math.Abs(way.y) > Math.Abs(way.x) ? new IntVector2(0, Math.Sign(way.y)) : new IntVector2(side, 0);
            // When slugcat lies down, the game always throws along the body, so it may have started on the wrong side.
            var at = p.mainBodyChunk.pos + way * 10; if (p.room.GetTile(at).Solid) at = p.mainBodyChunk.pos;
            w.firstChunk.pos = w.firstChunk.lastPos = w.thrownPos = at;
            w.changeDirCounter = 0; w.setRotation = way; w.rotationSpeed = 0; w.firstFrameTraceFromPos = p.mainBodyChunk.pos;
        }
        return false;
    }

    // A small cross at the mouse while something can be thrown.
    public static void Update(RainWorldGame g)
    {
        if (Keys.Mouse != was) { was = Keys.Mouse; moved = Env.Clock; }
        var p = g.Players.Count > 0 ? g.Players[0].realizedCreature as Player : null; bool show = Env.Clock - Math.Max(moved, clicked) < 3 && Ready(g) && p is { dead: false } && p.grasps.Any(x => x != null) && !RainWebMod.OnMap(Keys.Mouse);
        if (!show) { Hide(); return; }
        if (cross == null)
        {
            cross = new FContainer(); Color shade = new(0.02f, 0.02f, 0.04f), light = new(1, 1, 1);
            foreach (var (color, more) in new[] { (shade, 2f), (light, 0f) }) foreach (var (x, y) in new[] { (7, 0), (-7, 0), (0, 7), (0, -7) })
                cross.AddChild(new FSprite("pixel", true) { x = x, y = y, scaleX = (x != 0 ? 6 : 2) + more, scaleY = (y != 0 ? 6 : 2) + more, color = color, alpha = more > 0 ? 0.6f : 0.9f });
        }
        var c = g.cameras[0].ReturnFContainer("HUD2"); if (cross.container != c) { cross.RemoveFromContainer(); c.AddChild(cross); }
        cross.x = (int)Keys.Mouse.x + 0.5f; cross.y = (int)Keys.Mouse.y + 0.5f;
    }
    public static void Hide() { cross?.RemoveFromContainer(); cross = null; }
}
