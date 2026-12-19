// The game's own files stay in the player's folder and are read when the game asks for them.
// GamePatcher points the game's File and Directory calls here. Anything outside the game folder,
// and anything the game writes, goes to the browser's temporary file system as usual.
using System.Text;

namespace RainWeb.Shim;

public static class Files
{
    public static Func<int, byte[]> Read = _ => throw new FileNotFoundException();
    static readonly Dictionary<string, int> files = new(); static readonly Dictionary<string, List<string>> inDir = new(), dirsIn = new();
    static readonly HashSet<string> gone = new(); static bool used;
    // Text the game writes to its own data folder (Remix settings and so on) is kept by the page.
    public static Action<string, string> Keep = (_, _) => { };

    // Lower-case paths relative to StreamingAssets, one per line. The line number is the file's id.
    public static void SetIndex(string list)
    {
        used = true; var paths = list.Split('\n'); Dir("");
        for (int i = 0; i < paths.Length; i++) if (paths[i].Length > 0) { files[paths[i]] = i; Dir(Parent(paths[i])).Add(paths[i]); }
    }
    // Files that come with the runner, as if they were in the game folder.
    static readonly List<byte[]> own = new();
    public static void Own(string path, byte[] b) { own.Add(b); files[path] = -own.Count; Dir(Parent(path)).Add(path); }
    // Folders of mods the player added, with where each of their assemblies would be on a computer.
    public static readonly HashSet<string> Added = new(); public static readonly Dictionary<string, string> Places = new(); public static Func<string, bool> InUse = _ => true;
    public static string Assembly_Location(System.Reflection.Assembly a) => Places.GetValueOrDefault(a.GetName().Name) ?? a.Location;
    // An id can hold any text. This is the folder name the page makes from it. Keep in step with folderName in site/js/mods.js.
    public static string FolderOf(string id) => System.Text.RegularExpressions.Regex.Replace(id.ToLowerInvariant(), "[^a-z0-9._-]+", "-").Trim('.', '-');
    static byte[] Load(int id) => id < 0 ? own[-id - 1] : Read(id);
    static string Parent(string p) { int i = p.LastIndexOf('/'); return i < 0 ? "" : p[..i]; }
    static List<string> Dir(string d)
    {
        if (inDir.TryGetValue(d, out var l)) return l;
        inDir[d] = l = new(); dirsIn[d] = new(); if (d != "") { Dir(Parent(d)); dirsIn[Parent(d)].Add(d); }
        return l;
    }
    // The path inside the game folder, or null when it is somewhere else.
    static string In(string p)
    {
        if (!used || p == null) return null;
        p = p.Replace('\\', '/').ToLowerInvariant(); while (p.Contains("//")) p = p.Replace("//", "/");
        var root = Env.StreamingAssets.Replace('\\', '/').ToLowerInvariant(); if (!p.StartsWith(root)) return null;
        return p[root.Length..].Trim('/');
    }
    static byte[] Bytes(string p) { if (System.IO.File.Exists(p)) return System.IO.File.ReadAllBytes(p); return In(p) is { } k && Has(k) && files.TryGetValue(k, out var id) ? Load(id) : System.IO.File.ReadAllBytes(p); }
    static string Text(string p, Encoding e) { using var r = new StreamReader(new MemoryStream(Bytes(p)), e, true); return r.ReadToEnd(); }
    static bool Has(string k) => files.ContainsKey(k) && !gone.Contains(k);
    static string Full(string k) => Norm(Env.StreamingAssets + "/" + k);
    static string Norm(string p) => p.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    public static bool File_Exists(string p) => System.IO.File.Exists(p) || In(p) is { } k && Has(k);
    public static byte[] File_ReadAllBytes(string p) => Bytes(p);
    public static string File_ReadAllText(string p) => Text(p, Encoding.UTF8);
    public static string File_ReadAllText(string p, Encoding e) => Text(p, e);
    public static string[] File_ReadAllLines(string p) => File_ReadAllLines(p, Encoding.UTF8);
    public static string[] File_ReadAllLines(string p, Encoding e)
    {
        var l = new List<string>(); using var r = new StreamReader(new MemoryStream(Bytes(p)), e, true);
        while (r.ReadLine() is { } s) l.Add(s);
        return l.ToArray();
    }
    public static void File_WriteAllText(string p, string s) { Make(p); System.IO.File.WriteAllText(p, s); Remember(p, s); }
    public static void File_WriteAllText(string p, string s, Encoding e) { Make(p); System.IO.File.WriteAllText(p, s, e); Remember(p, s); }
    public static void File_WriteAllLines(string p, string[] l) { Make(p); System.IO.File.WriteAllLines(p, l); }
    public static void File_WriteAllLines(string p, IEnumerable<string> l) { Make(p); System.IO.File.WriteAllLines(p, l); }
    public static void File_WriteAllBytes(string p, byte[] b) { Make(p); System.IO.File.WriteAllBytes(p, b); }
    public static FileStream File_Create(string p) { Make(p); return System.IO.File.Create(p); }
    public static void File_Copy(string a, string b) => File_Copy(a, b, false);
    public static void File_Copy(string a, string b, bool over) { if (!over && System.IO.File.Exists(b)) throw new IOException("already there: " + b); var d = Bytes(a); Make(b); System.IO.File.WriteAllBytes(b, d); }
    public static void File_Delete(string p) { if (System.IO.File.Exists(p)) System.IO.File.Delete(p); if (In(p) is { } k) gone.Add(k); }
    static void Remember(string p, string s)
    {
        p = p.Replace('\\', '/'); while (p.Contains("//")) p = p.Replace("//", "/");
        if (p.StartsWith(Env.Persistent + "/")) Keep(p[(Env.Persistent.Length + 1)..], s);
    }
    public static void Restore(string name, string s) { var p = Env.Persistent + "/" + name; Make(p); System.IO.File.WriteAllText(p, s); }
    // Everything the game wrote inside its own folder: the result of merging mods. Kept so that it is made only once.
    public static byte[] Written()
    {
        var o = new MemoryStream(); using var w = new BinaryWriter(o); var root = Env.StreamingAssets + "/mergedmods";
        foreach (var f in System.IO.Directory.Exists(root) ? System.IO.Directory.GetFiles(root, "*", SearchOption.AllDirectories) : []) { var b = System.IO.File.ReadAllBytes(f); w.Write(f[(Env.StreamingAssets.Length + 1)..].Replace('\\', '/')); w.Write(b.Length); w.Write(b); }
        w.Flush(); return o.ToArray();
    }
    public static void Rewrite(byte[] pack)
    {
        using var r = new BinaryReader(new MemoryStream(pack)); while (r.BaseStream.Position < pack.Length) { var p = Env.StreamingAssets + "/" + r.ReadString(); var b = r.ReadBytes(r.ReadInt32()); Make(p); System.IO.File.WriteAllBytes(p, b); }
    }
    // Changes when the player picks a different or updated game folder.
    // An added mod only counts while it is switched on.
    public static string Stamp()
    {
        uint h = 2166136261; int n = 0; var idle = Added.Where(f => !InUse(f)).Select(f => $"mods/{f}/").ToList();
        foreach (var (k, id) in files) { if (id < 0) continue; bool mod = k.StartsWith("mods/"); if (mod && idle.Any(k.StartsWith)) continue; n++; if (mod) foreach (var c in k) h = (h ^ c) * 16777619; }
        return h.ToString("x8") + "-" + n;
    }
    // Some screens list a folder through DirectoryInfo, which only sees real files. Give them empty ones with the right names.
    public static System.Security.Cryptography.MD5 MD5_Create() => new OwnMd5();
    public static DirectoryInfo DirectoryInfo_New(string p)
    {
        if (System.IO.Directory.Exists(p) || In(p) is not { } k || !inDir.TryGetValue(k, out var l)) return new DirectoryInfo(p);
        var to = "/listing/" + k; if (!System.IO.Directory.Exists(to)) { System.IO.Directory.CreateDirectory(to); foreach (var f in l) System.IO.File.WriteAllBytes(to + "/" + Path.GetFileName(f), []); }
        return new DirectoryInfo(to);
    }
    public static void File_AppendAllText(string p, string s) { Make(p); System.IO.File.AppendAllText(p, s); }
    public static StreamWriter File_CreateText(string p) { Make(p); return System.IO.File.CreateText(p); }
    static void Make(string p) { var d = Path.GetDirectoryName(p); if (!string.IsNullOrEmpty(d)) System.IO.Directory.CreateDirectory(d); }
    public static bool Directory_Exists(string p) => System.IO.Directory.Exists(p) || In(p) is { } k && inDir.ContainsKey(k);
    static string[] Merge(IEnumerable<string> a, string[] b) => a.Select(Full).Union(b.Select(Norm), StringComparer.OrdinalIgnoreCase).ToArray();
    public static string[] Directory_GetFiles(string p)
    {
        bool real = System.IO.Directory.Exists(p); if (In(p) is not { } k || !inDir.TryGetValue(k, out var l)) return System.IO.Directory.GetFiles(p);
        return Merge(l.Where(Has), real ? System.IO.Directory.GetFiles(p) : []);
    }
    public static string[] Directory_GetFiles(string p, string pattern) => Directory_GetFiles(p, pattern, SearchOption.TopDirectoryOnly);
    public static string[] Directory_GetFiles(string p, string pattern, SearchOption o)
    {
        var real = System.IO.Directory.Exists(p) ? System.IO.Directory.GetFiles(p, pattern, o) : []; if (In(p) is not { } k || !inDir.ContainsKey(k)) return real;
        var found = new List<string>(); void Walk(string d) { foreach (var f in inDir[d]) if (Has(f) && System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(f))) found.Add(f); if (o == SearchOption.AllDirectories) foreach (var s in dirsIn[d]) Walk(s); }
        Walk(k); return Merge(found, real);
    }
    public static IEnumerable<string> Directory_EnumerateFileSystemEntries(string p) => Directory_GetFiles(p).Concat(Directory_GetDirectories(p));
    public static string[] Directory_GetDirectories(string p)
    {
        bool real = System.IO.Directory.Exists(p); if (In(p) is not { } k || !dirsIn.TryGetValue(k, out var l)) return real ? System.IO.Directory.GetDirectories(p) : [];
        return Merge(l, real ? System.IO.Directory.GetDirectories(p) : []);
    }
}

// The save file. The page keeps a copy in the browser's storage.
public sealed class WebSave : Kittehface.Framework20.UserData.File
{
    public static readonly Dictionary<string, Dictionary<string, string>> Stored = new(); public static Action<string, string> Keep = (_, _) => { };
    readonly Dictionary<string, string> data; readonly string name;
    public WebSave(string file) { name = file; if (!Stored.TryGetValue(file, out data)) Stored[file] = data = new(); }
    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\t", "\\t");
    static string Un(string s) { var b = new StringBuilder(); for (int i = 0; i < s.Length; i++) b.Append(s[i] != '\\' ? s[i] : s[++i] == 'n' ? '\n' : s[i] == 't' ? '\t' : '\\'); return b.ToString(); }
    public static void Load(string file, string text) { var d = Stored[file] = new(); foreach (var l in text.Split('\n')) { int t = l.IndexOf('\t'); if (t > 0) d[Un(l[..t])] = Un(l[(t + 1)..]); } }

    public Kittehface.Framework20.Profiles.Profile owner => null; public string filename => name; public string overrideBaseDir => null;
    public bool useRawData => false; public bool cloudEnabled => false; public bool useEncryption => false; public bool prettyPrint => false; public bool useBinarySerialization => false;
    public DateTime fileDateTime => DateTime.Now; public ulong fileRequiredBlocks => 0; public string directoryName => "/save"; public byte[] screenshotBytes { get; set; } public string executeReadError { get; set; }
    public event Action<Kittehface.Framework20.UserData.File, Kittehface.Framework20.UserData.Result> OnReadMetadataCompleted, OnReadCompleted, OnWriteCompleted, OnUnmountCompleted, OnDeleteCompleted, OnBackupExistsCompleted, OnRestoreBackupCompleted;
    public event Kittehface.Framework20.UserData.RequestReconciliation OnRequestReconciliation;
    public event Action<Kittehface.Framework20.UserData.File, Kittehface.Framework20.UserData.ReconciliationResolutionType, Kittehface.Framework20.UserData.Result> OnCheckConflictCompleted;
    const Kittehface.Framework20.UserData.Result Ok = Kittehface.Framework20.UserData.Result.Success;

    public void Set(string key, string value, Kittehface.Framework20.UserData.WriteMode m) { data[key] = value; Write(); }
    public string Get(string key, string fallback) => data.GetValueOrDefault(key, fallback);
    public bool Contains(string key) => data.ContainsKey(key);
    public void Remove(string key, Kittehface.Framework20.UserData.WriteMode m) { data.Remove(key); Write(); }
    public void RemoveAll(Kittehface.Framework20.UserData.WriteMode m) { data.Clear(); Write(); }
    public void SetBytes(byte[] b, Kittehface.Framework20.UserData.WriteMode m) { } public byte[] GetBytes() => null;
    public void ReadMetadata() => OnReadMetadataCompleted?.Invoke(this, Ok);
    public void Read() => OnReadCompleted?.Invoke(this, Ok);
    public void Write() { Keep(name, string.Join("\n", data.Select(p => Esc(p.Key) + "\t" + Esc(p.Value)))); OnWriteCompleted?.Invoke(this, Ok); }
    public void Unmount() => OnUnmountCompleted?.Invoke(this, Ok);
    public void Delete() { data.Clear(); Write(); OnDeleteCompleted?.Invoke(this, Ok); }
    public void Reconcile(Kittehface.Framework20.UserData.ReconciliationResolutionType t) { } public void CheckConflict() { } public void BackupExists() { } public void RestoreBackup() { }
    public System.Collections.Hashtable GetCopyOfData() => new(data); public byte[] GetCopyOfRawData() => null;
    public void SetData(System.Collections.Hashtable d) { data.Clear(); foreach (System.Collections.DictionaryEntry e in d) data[(string)e.Key] = e.Value?.ToString(); Write(); }
    public void SetRawData(byte[] d) { }
}
