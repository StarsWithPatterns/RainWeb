// Textures kept in memory, the game's packed resources, and global shader values.
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RainWeb.Shim;

public static class Tex
{
    public sealed class State
    {
        public int Id, W = 1, H = 1; public Color32[] Px; public bool Dirty = true;
        public FilterMode Filter = FilterMode.Bilinear; public TextureWrapMode Wrap = TextureWrapMode.Repeat;
        public Color32[] Pixels => Px ??= new Color32[W * H];
        public int At(int x, int y)
        {
            if (Wrap == TextureWrapMode.Repeat) { x %= W; if (x < 0) x += W; y %= H; if (y < 0) y += H; }
            else { x = x < 0 ? 0 : x >= W ? W - 1 : x; y = y < 0 ? 0 : y >= H ? H - 1 : y; }
            return y * W + x;
        }
    }
    static readonly ConditionalWeakTable<Texture, State> map = new(); static int next = 1;
    public static State Of(Texture t) => map.GetValue(t, _ => new State { Id = next++ });
    public static void Size(Texture t, int w, int h) { var s = Of(t); s.W = w; s.H = h; s.Px = null; s.Dirty = true; }
    public static void LoadRaw(Texture2D t, int w, int h, byte[] rgba) { Size(t, w, h); MemoryMarshal.Cast<byte, Color32>(rgba).CopyTo(Of(t).Pixels); }

    // PNG, without interlacing. Rows are flipped because Unity counts them from the bottom.
    public static bool LoadPng(Texture2D t, byte[] d)
    {
        if (d == null || d.Length < 33 || d[1] != 'P') { Env.Log("warning", "not a PNG image"); return false; }
        static int I(byte[] b, int p) => b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3];
        int w = I(d, 16), h = I(d, 20), depth = d[24], type = d[25]; byte[] pal = null, trans = null; var z = new MemoryStream();
        if (d[28] != 0 || depth == 16) { Env.Log("warning", $"PNG kind not supported (depth {depth}, interlace {d[28]})"); return false; }
        for (int p = 8; p + 8 <= d.Length;)
        {
            int n = I(d, p), c = I(d, p + 4);
            if (c == 0x49444154) z.Write(d, p + 8, n);
            else if (c == 0x504C5445) pal = d[(p + 8)..(p + 8 + n)];
            else if (c == 0x74524E53) trans = d[(p + 8)..(p + 8 + n)];
            else if (c == 0x49454E44) break;
            p += n + 12;
        }
        z.Position = 0;
        int ch = type switch { 0 or 3 => 1, 2 => 3, 4 => 2, _ => 4 }, bpp = Math.Max(1, ch * depth / 8), stride = (w * ch * depth + 7) / 8;
        var raw = new byte[(stride + 1) * h]; using (var zs = new ZLibStream(z, CompressionMode.Decompress)) zs.ReadExactly(raw);
        Size(t, w, h); var px = Of(t).Pixels;
        for (int y = 0; y < h; y++)
        {
            int r = y * (stride + 1) + 1, up = r - stride - 1, f = raw[r - 1];
            if (f == 1) for (int i = bpp; i < stride; i++) raw[r + i] += raw[r + i - bpp];
            else if (f == 2) { if (y > 0) for (int i = 0; i < stride; i++) raw[r + i] += raw[up + i]; }
            else if (f == 3) for (int i = 0; i < stride; i++) raw[r + i] += (byte)(((i >= bpp ? raw[r + i - bpp] : 0) + (y > 0 ? raw[up + i] : 0)) >> 1);
            else if (f == 4) for (int i = 0; i < stride; i++)
            {
                int a = i >= bpp ? raw[r + i - bpp] : 0, b = y > 0 ? raw[up + i] : 0, c = i >= bpp && y > 0 ? raw[up + i - bpp] : 0, q = a + b - c;
                int pa = Math.Abs(q - a), pb = Math.Abs(q - b), pc = Math.Abs(q - c);
                raw[r + i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
            }
            int o = (h - 1 - y) * w;
            for (int x = 0; x < w; x++)
            {
                byte R, G, B, A = 255;
                if (type == 6) { int i = r + x * 4; R = raw[i]; G = raw[i + 1]; B = raw[i + 2]; A = raw[i + 3]; }
                else if (type == 2) { int i = r + x * 3; R = raw[i]; G = raw[i + 1]; B = raw[i + 2]; }
                else if (type == 4) { R = G = B = raw[r + x * 2]; A = raw[r + x * 2 + 1]; }
                else
                {
                    int v = depth == 8 ? raw[r + x] : raw[r + x * depth / 8] >> (8 - depth - x * depth % 8) & (1 << depth) - 1;
                    if (type == 3) { R = pal[v * 3]; G = pal[v * 3 + 1]; B = pal[v * 3 + 2]; if (trans != null && v < trans.Length) A = trans[v]; }
                    else R = G = B = (byte)(v * 255 / ((1 << depth) - 1));
                }
                px[o + x] = new Color32(R, G, B, A);
            }
        }
        return true;
    }
    // The game keeps its explored-map pictures in the save file as PNG.
    public static byte[] SavePng(Texture2D t)
    {
        var s = Of(t); var raw = new MemoryStream(); var px = s.Pixels;
        for (int y = s.H - 1; y >= 0; y--) { raw.WriteByte(0); raw.Write(MemoryMarshal.AsBytes(px.AsSpan(y * s.W, s.W))); }
        var z = new MemoryStream(); using (var zs = new ZLibStream(z, System.IO.Compression.CompressionLevel.Fastest, true)) zs.Write(raw.GetBuffer(), 0, (int)raw.Length);
        var o = new MemoryStream(); o.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        static byte[] Big(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data]; uint c = uint.MaxValue;
            foreach (var b in body) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xedb88320 : c >> 1; }
            o.Write(Big((uint)data.Length)); o.Write(body); o.Write(Big(~c));
        }
        Chunk("IHDR", [.. Big((uint)s.W), .. Big((uint)s.H), 8, 6, 0, 0, 0]); Chunk("IDAT", z.ToArray()); Chunk("IEND", []); return o.ToArray();
    }
}

[Patch("UnityEngine.Texture")]
public static class TextureP
{
    public static bool get_isReadable(Texture t) => true;
    public static int get_width(Texture t) => Tex.Of(t).W; public static int get_height(Texture t) => Tex.Of(t).H;
    public static FilterMode get_filterMode(Texture t) => Tex.Of(t).Filter;
    public static void set_filterMode(Texture t, FilterMode f) { var s = Tex.Of(t); s.Filter = f; s.Dirty = true; }
    public static TextureWrapMode get_wrapMode(Texture t) => Tex.Of(t).Wrap;
    public static void set_wrapMode(Texture t, TextureWrapMode f) { var s = Tex.Of(t); s.Wrap = f; s.Dirty = true; }
}

[Patch("UnityEngine.Texture2D")]
public static class Texture2DP
{
    public static void ctor_(Texture2D t, int w, int h) => Tex.Size(t, w, h);
    public static void ctor_(Texture2D t, int w, int h, TextureFormat f, bool m) => Tex.Size(t, w, h);
    public static void ctor_(Texture2D t, int w, int h, TextureFormat f, bool m, bool l) => Tex.Size(t, w, h);
    public static bool get_isReadable(Texture2D t) => true;
    public static TextureFormat get_format(Texture2D t) => TextureFormat.RGBA32;
    public static bool Resize(Texture2D t, int w, int h) { Tex.Size(t, w, h); return true; }
    static Texture2D white, black;
    static Texture2D Flat(byte v) { var t = new Texture2D(4, 4); Array.Fill(Tex.Of(t).Pixels, new Color32(v, v, v, 255)); return t; }
    public static Texture2D get_whiteTexture() => white ??= Flat(255);
    public static Texture2D get_blackTexture() => black ??= Flat(0);
    public static Color GetPixel(Texture2D t, int x, int y) { var s = Tex.Of(t); return s.Pixels[s.At(x, y)]; }
    public static Color GetPixelBilinear(Texture2D t, float u, float v)
    {
        var s = Tex.Of(t); float x = u * s.W - .5f, y = v * s.H - .5f; int X = (int)MathF.Floor(x), Y = (int)MathF.Floor(y); x -= X; y -= Y; var p = s.Pixels;
        return Color.Lerp(Color.Lerp(p[s.At(X, Y)], p[s.At(X + 1, Y)], x), Color.Lerp(p[s.At(X, Y + 1)], p[s.At(X + 1, Y + 1)], x), y);
    }
    public static Color[] GetPixels(Texture2D t) { var s = Tex.Of(t); return GetPixels(t, 0, 0, s.W, s.H); }
    public static Color[] GetPixels(Texture2D t, int x, int y, int w, int h, int m) => GetPixels(t, x, y, w, h);
    public static Color[] GetPixels(Texture2D t, int x, int y, int w, int h)
    {
        var s = Tex.Of(t); var p = s.Pixels; var o = new Color[w * h];
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) o[j * w + i] = p[s.At(x + i, y + j)];
        return o;
    }
    public static Color32[] GetPixels32(Texture2D t) => (Color32[])Tex.Of(t).Pixels.Clone();
    public static void SetPixel(Texture2D t, int x, int y, Color c) { var s = Tex.Of(t); s.Pixels[s.At(x, y)] = c; s.Dirty = true; }
    public static void SetPixels(Texture2D t, Color[] c) { var s = Tex.Of(t); SetPixels(t, 0, 0, s.W, s.H, c); }
    public static void SetPixels(Texture2D t, int x, int y, int w, int h, Color[] c, int m) => SetPixels(t, x, y, w, h, c);
    public static void SetPixels(Texture2D t, int x, int y, int w, int h, Color[] c)
    {
        var s = Tex.Of(t); var p = s.Pixels;
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) p[s.At(x + i, y + j)] = c[j * w + i];
        s.Dirty = true;
    }
    public static void SetPixels32(Texture2D t, Color32[] c) { var s = Tex.Of(t); Array.Copy(c, s.Pixels, Math.Min(c.Length, s.Pixels.Length)); s.Dirty = true; }
    public static void SetPixels32(Texture2D t, int x, int y, int w, int h, Color32[] c)
    {
        var s = Tex.Of(t); var p = s.Pixels;
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) p[s.At(x + i, y + j)] = c[j * w + i];
        s.Dirty = true;
    }
    public static void Apply(Texture2D t) => Tex.Of(t).Dirty = true;
    public static void Apply(Texture2D t, bool a) => Tex.Of(t).Dirty = true;
    public static void Apply(Texture2D t, bool a, bool b) => Tex.Of(t).Dirty = true;
}

[Patch("UnityEngine.RenderTexture")]
public static class RenderTextureP
{
    // Hidden pictures are never drawn into here, so one is as good as another. Effects that need them show nothing.
    public static RenderTexture GetTemporary(RenderTextureDescriptor d) { var t = (RenderTexture)RuntimeHelpers.GetUninitializedObject(typeof(RenderTexture)); Tex.Size(t, d.width, d.height); return t; }
    public static RenderTexture GetTemporaryImpl(int w, int h, int d, UnityEngine.Experimental.Rendering.GraphicsFormat f, int aa, RenderTextureMemoryless m, VRTextureUsage v, bool s) { var t = (RenderTexture)RuntimeHelpers.GetUninitializedObject(typeof(RenderTexture)); Tex.Size(t, w, h); return t; }
    public static void ctor_(RenderTexture t, int w, int h, int d) => Tex.Size(t, w, h);
    public static void ctor_(RenderTexture t, int w, int h, int d, RenderTextureFormat f) => Tex.Size(t, w, h);
    public static void ctor_(RenderTexture t, int w, int h, int d, RenderTextureFormat f, RenderTextureReadWrite r) => Tex.Size(t, w, h);
}

[Patch("UnityEngine.ImageConversion")]
public static class ImageConversionP
{
    public static byte[] EncodeToPNG(Texture2D t) => Tex.SavePng(t);
    public static bool LoadImage(Texture2D t, byte[] d) => Tex.LoadPng(t, d);
    public static bool LoadImage(Texture2D t, byte[] d, bool u) => Tex.LoadPng(t, d);
}

// Textures and text the page extracted from the player's resources files, by lower-case path.
[Patch("UnityEngine.Resources")]
public static class ResourcesP
{
    public static readonly Dictionary<string, Texture2D> Textures = new();
    public static readonly Dictionary<string, string> Texts = new();
    public static Object Load(string path) => Load(path, null);
    public static Object Load(string path, Type type)
    {
        path = path.ToLowerInvariant();
        if (type != typeof(TextAsset) && Textures.TryGetValue(path, out var t)) return t;
        if ((type == null || type == typeof(TextAsset)) && Texts.TryGetValue(path, out var s)) return new TextAsset(s);
        Env.Log("log", "resource not extracted: " + path); return null;
    }
    public static void UnloadAsset(Object o) { }
}

[Patch("UnityEngine.TextAsset")]
public static class TextAssetP
{
    static readonly ConditionalWeakTable<TextAsset, string> text = new();
    public static void ctor_(TextAsset t, string s) => text.AddOrUpdate(t, s);
    public static string get_text(TextAsset t) => text.TryGetValue(t, out var s) ? s : "";
}

[Patch("UnityEngine.Shader")]
public static class ShaderP
{
    static readonly Dictionary<string, int> ids = new(); static readonly List<string> names = [""];
    static readonly ConditionalWeakTable<Shader, string> found = new();
    // What changed since the page last heard. Shader values are shared by everything that is drawn.
    public static readonly Dictionary<int, Vector4> Values = new(); public static readonly HashSet<int> Changed = new();
    public static readonly Dictionary<int, Vector4[]> Arrays = new(); public static readonly HashSet<int> ChangedArrays = new();
    public static readonly Dictionary<int, Texture> Textures = new();
    public static readonly HashSet<string> Keywords = new(); public static readonly Dictionary<string, bool> Switched = new();
    public static string Name(int id) => names[id];
    public static string NameOf(Shader s) => s is not null && found.TryGetValue(s, out var n) ? n : "";
    public static Shader Find(string n) { var s = (Shader)RuntimeHelpers.GetUninitializedObject(typeof(Shader)); found.Add(s, n); return s; }
    public static int PropertyToID(string n) { if (!ids.TryGetValue(n, out var i)) { ids[n] = i = names.Count; names.Add(n); } return i; }
    static void Set(int id, Vector4 v) { if (Values.TryGetValue(id, out var o) && o.x == v.x && o.y == v.y && o.z == v.z && o.w == v.w) return; Values[id] = v; Changed.Add(id); }
    public static void SetGlobalTexture(int id, Texture t) => Textures[id] = t;
    public static void SetGlobalTexture(string n, Texture t) => Textures[PropertyToID(n)] = t;
    public static void SetGlobalFloat(int id, float v) => Set(id, new Vector4(v, 0, 0, 0));
    public static void SetGlobalFloat(string n, float v) => Set(PropertyToID(n), new Vector4(v, 0, 0, 0));
    public static void SetGlobalInt(int id, int v) => Set(id, new Vector4(v, 0, 0, 0));
    public static void SetGlobalInt(string n, int v) => Set(PropertyToID(n), new Vector4(v, 0, 0, 0));
    public static float GetGlobalFloat(string n) => Values.TryGetValue(PropertyToID(n), out var v) ? v.x : 0;
    public static void SetGlobalVector(int id, Vector4 v) => Set(id, v);
    public static void SetGlobalVector(string n, Vector4 v) => Set(PropertyToID(n), v);
    public static void SetGlobalColor(int id, Color c) => Set(id, new Vector4(c.r, c.g, c.b, c.a));
    public static void SetGlobalColor(string n, Color c) => Set(PropertyToID(n), new Vector4(c.r, c.g, c.b, c.a));
    public static void SetGlobalVectorArray(string n, Vector4[] v) { int id = PropertyToID(n); Arrays[id] = v; ChangedArrays.Add(id); }
    public static void EnableKeyword(string k) { if (Keywords.Add(k)) Switched[k] = true; }
    public static void DisableKeyword(string k) { if (Keywords.Remove(k)) Switched[k] = false; }
    public static bool IsKeywordEnabled(string k) => Keywords.Contains(k);
}

[Patch("UnityEngine.MeshFilter")]
public static class MeshFilterP
{
    static readonly ConditionalWeakTable<MeshFilter, Mesh> meshes = new();
    public static Mesh get_mesh(MeshFilter f) => meshes.GetValue(f, _ => new Mesh());
    public static Mesh get_sharedMesh(MeshFilter f) => get_mesh(f);
    public static void set_mesh(MeshFilter f, Mesh m) => meshes.AddOrUpdate(f, m);
    public static void set_sharedMesh(MeshFilter f, Mesh m) => meshes.AddOrUpdate(f, m);
}

// The runner reads sprite batches straight from the game, so meshes never need their own copy.
[Patch("UnityEngine.Mesh")]
public static class MeshP
{
    public static void set_vertices(Mesh m, Vector3[] v) { }
    public static void set_triangles(Mesh m, int[] v) { }
    public static void set_uv(Mesh m, Vector2[] v) { }
    public static void set_colors(Mesh m, Color[] v) { }
    public static void set_colors32(Mesh m, Color32[] v) { }
    public static void RecalculateBounds(Mesh m) { }
    public static void Clear(Mesh m) { }
}
