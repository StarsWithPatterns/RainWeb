// The music the game plays when danger is near, for the music player. Every region has a set of loops and a few layers.
// For each layer the game picks one of the loops that layer allows, and danger brings the layers in one after another.
using System.Text.RegularExpressions;
using RainWeb.Shim;
using UnityEngine;

namespace RainWeb;

public static class Threat
{
    public sealed record Region(string Code, string Name, string File);
    public sealed class Loop { public string Clip, Name; public int Layer = -1; public bool? Forced; public AudioSource Source; public float Fade; public bool Running; }

    static List<Region> regions; static readonly System.Random dice = new(); static int round; static double start, stopped;
    public static Region Current; public static readonly List<Loop> Loops = new(); public static int Layers, Danger = 2; public static bool Held;
    public static bool Playing => Current != null;
    static Dictionary<string, AudioClip> Clips => Sound.Bundle("music_procedural");
    public static float Length => Loops.Count == 0 ? 0 : Sound.Of(Clips[Loops[0].Clip]).Length;
    public static float Time => Length <= 0 ? 0 : (float)(((Held ? stopped : Env.Clock) - start) % Length);

    // Downpour's regions are listed whenever its files are there, also while it is switched off in Remix.
    public static List<Region> Regions => regions ??= new[] { "", "mods/moreslugcats/" }.SelectMany(at =>
    {
        var root = Env.StreamingAssets + "/" + at; var dir = root + "music/procedural"; if (!Files.Directory_Exists(dir)) return [];
        return Files.Directory_GetFiles(dir, "*.txt").Select(f =>
        {
            var code = Path.GetFileNameWithoutExtension(f).ToLowerInvariant(); var name = $"{root}world/{code}/displayname.txt";
            return new Region(code, Files.File_Exists(name) ? Files.File_ReadAllText(name).Trim() : code.ToUpperInvariant(), f);
        });
    }).Where(r => Read(r).Any(l => l.Count > 0)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

    sealed record Choice(string Clip, string When, string[] Where);
    // Each "Layer" line lists loops. "{D}" and "{N}" mean day and night, other names in braces are parts of the region.
    static List<List<Choice>> Read(Region r) => Files.File_ReadAllLines(r.File).Where(l => l.StartsWith("Layer")).Select(l => l[(l.IndexOf(':') + 1)..].Split(',').Select(t =>
    {
        t = t.Trim(); string when = null; string[] where = null;
        while (Regex.Match(t, @"^\{([^}]*)\}\s*") is { Success: true } m) { if (m.Groups[1].Value is "D" or "N") when = m.Groups[1].Value; else where = m.Groups[1].Value.Split('|'); t = t[m.Length..]; }
        return new Choice(Regex.Replace(t, @"\s*-\s*", " - "), when, where);
    }).Where(c => Clips.ContainsKey(c.Clip)).ToList()).ToList();

    public static void Play(Region r)
    {
        Stop(); Jukebox.Stop(); var layers = Read(r); var all = layers.SelectMany(l => l).ToList();
        // A region with day and night loops, or with different parts, gets one of them at a time.
        var when = dice.Next(2) == 0 ? "D" : "N"; var parts = all.Where(c => c.Where != null).Select(c => string.Join('|', c.Where)).Distinct().ToList(); var part = parts.Count > 0 ? parts[dice.Next(parts.Count)].Split('|')[0] : null;
        bool Fits(Choice c) => (c.When == null || c.When == when) && (c.Where == null || c.Where.Contains(part));
        foreach (var c in all.Where(Fits)) if (!Loops.Any(l => l.Clip == c.Clip)) Loops.Add(new Loop { Clip = c.Clip, Name = c.Clip[(c.Clip.IndexOf(" - ", StringComparison.Ordinal) + 3)..] });
        Layers = 0; foreach (var l in layers)
        {
            var free = Loops.Where(x => x.Layer < 0 && l.Any(c => Fits(c) && c.Clip == x.Clip)).ToList(); if (free.Count > 0) free[dice.Next(free.Count)].Layer = Layers++;
        }
        Current = r; Danger = Math.Clamp(Danger, 1, Layers); round++; start = Env.Clock; Held = false;
    }
    public static bool Heard(Loop l) => l.Forced ?? (l.Layer >= 0 && l.Layer < Danger);
    public static void Turn(int by) { if (!Playing) return; Danger = Math.Clamp(Danger + by, 0, Layers); foreach (var l in Loops) l.Forced = null; }
    public static void Flip(Loop l) => l.Forced = !Heard(l);
    public static void Pause() { Held = !Held; if (Held) { stopped = Env.Clock; foreach (var l in Loops) End(l); } else { start += Env.Clock - stopped; round++; } }
    public static void Stop() { foreach (var l in Loops) { End(l); if (l.Source != null) UnityEngine.Object.Destroy(l.Source.gameObject); } Loops.Clear(); Current = null; Held = false; }
    static void End(Loop l) { if (l.Running) l.Source.Stop(); l.Running = false; l.Fade = 0; }

    public static void Update(float level)
    {
        if (!Playing || Held) return;
        foreach (var l in Loops)
        {
            bool on = Heard(l); l.Fade = Mathf.MoveTowards(l.Fade, on ? 1 : 0, Env.DeltaTime * 1.6f); if (!on && l.Fade <= 0) { End(l); continue; }
            if (!l.Running)
            {   // Loops that belong together share one clock on the page, so one that joins later is still in time.
                l.Source ??= new GameObject("rainweb threat").AddComponent<AudioSource>(); l.Source.clip = Clips[l.Clip]; l.Source.loop = true; l.Source.volume = 0; Sound.Of(l.Source).Sync = "threat" + round; l.Source.time = Time; l.Source.Play(); l.Running = true;
            }
            l.Source.volume = level * l.Fade;
        }
    }
}
