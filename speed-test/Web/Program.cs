using System.Runtime.InteropServices.JavaScript;
using RainWeb.Shim;
using RainWeb.SpeedTest;

Console.WriteLine("runtime ready: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);

public static partial class Host
{
    static readonly System.Text.StringBuilder log = new();
    // Pack layout: int count, then per file: int nameLength, name, int size, bytes.
    [JSExport] public static void Mount(byte[] pack)
    {
        using var r = new BinaryReader(new MemoryStream(pack)); int n = r.ReadInt32(); string last = null;
        for (int i = 0; i < n; i++)
        {
            var name = "/root/" + System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); var dir = Path.GetDirectoryName(name);
            if (dir != last) Directory.CreateDirectory(last = dir);
            File.WriteAllBytes(name, r.ReadBytes(r.ReadInt32()));
        }
        Directory.CreateDirectory("/save"); Env.StreamingAssets = "/root"; Env.Persistent = "/save";
        Bench.Out = s => { log.AppendLine(s); Console.WriteLine(s); };
    }
    [JSExport] public static string Boot() { log.Clear(); try { Bench.Boot(); } catch (Exception e) { log.AppendLine(e.ToString()); } return log.ToString(); }
    [JSExport] public static string Run(string room, string creatures, int warmup, int frames, bool draw)
    {
        log.Clear(); var o = new Options2 { Room = room, Creatures = creatures, Warmup = warmup, Frames = frames, Draw = draw };
        try { Bench.Start(o); Bench.Run(o); } catch (Exception e) { log.AppendLine(e.ToString()); }
        return log.ToString();
    }
}
