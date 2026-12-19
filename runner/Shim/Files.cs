// The game's own files stay in the player's folder and are read when the game asks for them.
// GamePatcher points the game's File and Directory calls here. Anything outside the game folder,
// and anything the game writes, goes to the browser's temporary file system as usual.
using System.Text;

namespace RainWeb.Shim;

public static class Files
{
    public static Func<int, byte[]> Read = _ => throw new FileNotFoundException();
    static readonly Dictionary<string, int> files = new(); static readonly Dictionary<string, List<string>> inDir = new(), dirsIn = new();
    static bool used;

    // Lower-case paths relative to StreamingAssets, one per line. The line number is the file's id.
    public static void SetIndex(string list)
    {
        used = true; var paths = list.Split('\n'); Dir("");
        for (int i = 0; i < paths.Length; i++) if (paths[i].Length > 0) { files[paths[i]] = i; Dir(Parent(paths[i])).Add(paths[i]); }
    }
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
        var root = Env.StreamingAssets.ToLowerInvariant(); if (!p.StartsWith(root)) return null;
        return p[root.Length..].Trim('/');
    }
    static byte[] Bytes(string p) { if (System.IO.File.Exists(p)) return System.IO.File.ReadAllBytes(p); return In(p) is { } k && files.TryGetValue(k, out var id) ? Read(id) : System.IO.File.ReadAllBytes(p); }
    static string Text(string p, Encoding e) { using var r = new StreamReader(new MemoryStream(Bytes(p)), e, true); return r.ReadToEnd(); }
    static string Full(string k) => Env.StreamingAssets + "/" + k;

    public static bool File_Exists(string p) => System.IO.File.Exists(p) || In(p) is { } k && files.ContainsKey(k);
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
    public static void File_WriteAllText(string p, string s) { Make(p); System.IO.File.WriteAllText(p, s); }
    public static void File_AppendAllText(string p, string s) { Make(p); System.IO.File.AppendAllText(p, s); }
    public static StreamWriter File_CreateText(string p) { Make(p); return System.IO.File.CreateText(p); }
    static void Make(string p) { var d = Path.GetDirectoryName(p); if (!string.IsNullOrEmpty(d)) System.IO.Directory.CreateDirectory(d); }
    public static bool Directory_Exists(string p) => System.IO.Directory.Exists(p) || In(p) is { } k && inDir.ContainsKey(k);
    static string[] Merge(IEnumerable<string> a, string[] b) => a.Select(Full).Union(b.Select(x => x.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase).ToArray();
    public static string[] Directory_GetFiles(string p)
    {
        bool real = System.IO.Directory.Exists(p); if (In(p) is not { } k || !inDir.TryGetValue(k, out var l)) return System.IO.Directory.GetFiles(p);
        return Merge(l, real ? System.IO.Directory.GetFiles(p) : []);
    }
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
