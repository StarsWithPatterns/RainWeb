// Sound stand-ins. The page does the mixing: this side keeps the state the game asks about (what is playing,
// how far along it is) and sends changes over as short text commands, once per frame.
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AssetBundles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RainWeb.Shim;

public static class Sound
{
    public sealed class Clip { public string Bundle, Name; public float Length; public int Rate, Channels; }
    public sealed class Source
    {
        public int Id; public string Sync = ""; public AudioClip Clip; public bool Loop, Playing; public float Volume = 1, Pitch = 1, Pan, Cutoff = 22000; public double At, Since;
        public float Length => Clip is null ? 0 : Of(Clip).Length;
        public double Position
        {
            get
            {
                if (!Playing) return At; double p = At + (Env.Clock - Since) * Pitch, n = Length;
                return n <= 0 ? 0 : Loop ? (p % n + n) % n : Math.Min(p, n);
            }
        }
        public bool Active => Playing && (Loop || Length <= 0 || At + (Env.Clock - Since) * Pitch < Length);
    }
    static readonly Dictionary<string, Dictionary<string, AudioClip>> bundles = new();
    static readonly ConditionalWeakTable<AudioClip, Clip> clips = new();
    static readonly ConditionalWeakTable<AudioSource, Source> sources = new();
    static readonly StringBuilder queue = new(); static int next = 1;
    public static float Master = 1;

    public static Clip Of(AudioClip c) => clips.GetValue(c, _ => new Clip { Bundle = "", Name = "", Rate = 44100, Channels = 2 });
    public static Source Of(AudioSource s) => sources.GetValue(s, _ => new Source { Id = next++ });
    public static Dictionary<string, AudioClip> Bundle(string name) { if (!bundles.TryGetValue(name, out var b)) bundles[name] = b = new(StringComparer.OrdinalIgnoreCase); return b; }
    // One clip per line: bundle, name, seconds, rate, channels, separated by tabs.
    public static void AddClips(string list)
    {
        foreach (var line in list.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = line.Split('\t'); var c = (AudioClip)RuntimeHelpers.GetUninitializedObject(typeof(AudioClip));
            clips.Add(c, new Clip { Bundle = p[0], Name = p[1], Length = float.Parse(p[2], CultureInfo.InvariantCulture), Rate = int.Parse(p[3]), Channels = int.Parse(p[4]) });
            ObjectP.Of(c).Name = p[1]; Bundle(p[0])[p[1]] = c;
        }
    }
    static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    public static void Send(params string[] parts) => queue.AppendJoin('\t', parts).Append('\n');
    public static void Send(string op, int id, double v) => Send(op, id.ToString(), F(v));
    public static string Flush() { if (queue.Length == 0) return null; var s = queue.ToString(); queue.Clear(); return s; }
    public static void Play(Source s)
    {
        if (s.Clip is null) return; var c = Of(s.Clip); if (c.Bundle == "") return;
        if (s.Playing && !s.Active) s.At = 0;
        s.Since = Env.Clock; s.Playing = true;
        Send("play", s.Id.ToString(), c.Bundle, c.Name, s.Loop ? "1" : "0", F(s.Volume), F(s.Pitch), F(s.Pan), F(s.At), F(s.Cutoff), s.Sync);
    }
    public static void Stop(Source s) { if (!s.Playing) return; s.Playing = false; s.At = 0; Send("stop", s.Id.ToString()); }
    public static void Rebase(Source s) { if (!s.Playing) return; s.At = s.Position; s.Since = Env.Clock; }
    public static void Silence(GameObject g) { foreach (var c in GameObjectP.Of(g).Parts) if (c is AudioSource a) Stop(Of(a)); }
}

[Patch("UnityEngine.AudioClip")]
public static class AudioClipP
{
    public static float get_length(AudioClip c) => Sound.Of(c).Length;
    public static int get_frequency(AudioClip c) => Sound.Of(c).Rate;
    public static int get_channels(AudioClip c) => Sound.Of(c).Channels;
    public static int get_samples(AudioClip c) => (int)(Sound.Of(c).Length * Sound.Of(c).Rate);
    public static AudioDataLoadState get_loadState(AudioClip c) => AudioDataLoadState.Loaded;
    public static bool LoadAudioData(AudioClip c) => true;
    public static bool UnloadAudioData(AudioClip c) => true;
    public static bool GetData(AudioClip c, float[] data, int offset) { Array.Clear(data); return true; }
}

[Patch("UnityEngine.AudioSource")]
public static class AudioSourceP
{
    static Sound.Source S(AudioSource s) => Sound.Of(s);
    public static AudioClip get_clip(AudioSource s) => S(s).Clip;
    public static void set_clip(AudioSource s, AudioClip c) { var x = S(s); if (ReferenceEquals(x.Clip, c)) return; Sound.Stop(x); x.Clip = c; x.At = 0; }
    public static bool get_isPlaying(AudioSource s) => S(s).Active;
    public static bool get_loop(AudioSource s) => S(s).Loop;
    public static void set_loop(AudioSource s, bool v) { var x = S(s); if (x.Loop == v) return; Sound.Rebase(x); x.Loop = v; if (x.Playing) Sound.Send("loop", x.Id, v ? 1 : 0); }
    public static float get_volume(AudioSource s) => S(s).Volume;
    public static void set_volume(AudioSource s, float v) { var x = S(s); v = float.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1); if (Math.Abs(x.Volume - v) < 0.002f && (v != 0 || x.Volume == 0)) return; x.Volume = v; if (x.Playing) Sound.Send("vol", x.Id, v); }
    public static float get_pitch(AudioSource s) => S(s).Pitch;
    public static void set_pitch(AudioSource s, float v) { var x = S(s); v = float.IsNaN(v) ? 1 : Math.Clamp(v, 0, 3); if (Math.Abs(x.Pitch - v) < 0.002f) return; Sound.Rebase(x); x.Pitch = v; if (x.Playing) Sound.Send("pitch", x.Id, v); }
    public static float get_panStereo(AudioSource s) => S(s).Pan;
    public static void set_panStereo(AudioSource s, float v) { var x = S(s); v = float.IsNaN(v) ? 0 : Math.Clamp(v, -1, 1); if (Math.Abs(x.Pan - v) < 0.005f) return; x.Pan = v; if (x.Playing) Sound.Send("pan", x.Id, v); }
    public static float get_time(AudioSource s) => (float)S(s).Position;
    public static void set_time(AudioSource s, float v) { var x = S(s); x.At = Math.Max(0, v); x.Since = Env.Clock; if (x.Playing) Sound.Play(x); }
    public static int get_timeSamples(AudioSource s) { var x = S(s); return x.Clip is null ? 0 : (int)(x.Position * Sound.Of(x.Clip).Rate); }
    public static void set_timeSamples(AudioSource s, int v) { var x = S(s); if (x.Clip is not null) set_time(s, v / (float)Sound.Of(x.Clip).Rate); }
    public static void Play(AudioSource s) => Sound.Play(S(s));
    public static void Play(AudioSource s, double delay) => Sound.Play(S(s));
    public static void PlayScheduled(AudioSource s, double time) => Sound.Play(S(s));
    public static void Stop(AudioSource s) => Sound.Stop(S(s));
    public static void Pause(AudioSource s) { var x = S(s); if (!x.Playing) return; double p = x.Position; Sound.Stop(x); x.At = p; }
    public static void UnPause(AudioSource s) { if (!S(s).Playing) Sound.Play(S(s)); }
    public static void PlayOneShot(AudioSource s, AudioClip c, float v) { var x = new Sound.Source { Id = -Env.Frame * 64 - ++shot % 64, Clip = c, Volume = S(s).Volume * v, Pitch = S(s).Pitch, Pan = S(s).Pan }; Sound.Play(x); }
    static int shot;
    public static void GetSpectrumData(AudioSource s, float[] d, int ch, FFTWindow w) => Array.Clear(d);
}

[Patch("UnityEngine.AudioLowPassFilter")]
public static class LowPassP
{
    public static void set_cutoffFrequency(AudioLowPassFilter f, float v)
    {
        foreach (var c in GameObjectP.Of(GameObjectP.Owner(f)).Parts)
            if (c is AudioSource a) { var x = Sound.Of(a); if (Math.Abs(x.Cutoff - v) < 40) continue; x.Cutoff = v; if (x.Playing) Sound.Send("cut", x.Id, v); }
    }
}

[Patch("UnityEngine.AudioListener")]
public static class ListenerP
{
    static bool paused;
    public static float get_volume() => Sound.Master;
    public static void set_volume(float v) { if (Sound.Master == v) return; Sound.Master = v; Sound.Send("master", 0, paused ? 0 : v); }
    public static bool get_pause() => paused;
    public static void set_pause(bool v) { if (paused == v) return; paused = v; Sound.Send("master", 0, v ? 0 : Sound.Master); }
}

// The sound bundles are opened by the page. Here a bundle is just its list of clips.
[Patch("UnityEngine.AssetBundle")]
public static class AssetBundleP
{
    internal static readonly ConditionalWeakTable<AssetBundle, string> Names = new();
    static Dictionary<string, AudioClip> B(AssetBundle b) => Sound.Bundle(Names.TryGetValue(b, out var n) ? n : "");
    public static bool Contains(AssetBundle b, string name) => name != null && B(b).ContainsKey(name);
    // The game remembers what it gets here and trips over a missing sound later, so hand it a silent one instead.
    public static Object LoadAsset(AssetBundle b, string name)
    {
        var all = B(b); if (all.TryGetValue(name, out var c)) return c;
        Env.Log("log", "sound not found: " + name); c = (AudioClip)RuntimeHelpers.GetUninitializedObject(typeof(AudioClip));
        ObjectP.Of(c).Name = name; Sound.Of(c).Length = 1; return all[name] = c;
    }
    public static void Unload(AssetBundle b, bool all) { }
}

[Patch("AssetBundles.AssetBundleManager")]
public static class AssetBundleManagerP
{
    static readonly Dictionary<string, LoadedAssetBundle> loaded = new();
    public static void LoadAssetBundle(string name) { }
    public static void UnloadAssetBundle(string name) { }
    public static LoadedAssetBundle GetLoadedAssetBundle(string name, out string error)
    {
        error = null; if (loaded.TryGetValue(name, out var l)) return l;
        var b = (AssetBundle)RuntimeHelpers.GetUninitializedObject(typeof(AssetBundle)); AssetBundleP.Names.Add(b, name);
        return loaded[name] = new LoadedAssetBundle(b);
    }
    public static AssetBundleLoadAssetOperation LoadAssetAsync(string bundle, string asset, Type type)
    {
        var c = Sound.Bundle(bundle).GetValueOrDefault(asset); if (c is null) Env.Log("log", $"sound not found: {bundle}/{asset}");
        return new Ready { Asset = c };
    }
    sealed class Ready : AssetBundleLoadAssetOperation
    {
        public Object Asset; public override T GetAsset<T>() => Asset as T;
        public override bool Update() => false; public override bool IsDone() => true;
    }
}
