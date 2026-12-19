using RainWeb.Shim; using RainWeb.SpeedTest;
Env.StreamingAssets = Path.GetFullPath(args[0]); Env.Persistent = Path.GetFullPath(args[1]); Directory.CreateDirectory(Env.Persistent);
Env.Verbose = Environment.GetEnvironmentVariable("V") == "1";
var o = new Options2 { Room = args.ElementAtOrDefault(2) ?? "SU_C04", Creatures = args.ElementAtOrDefault(3) ?? "" };
if (args.Length > 4) o.Warmup = int.Parse(args[4]); if (args.Length > 5) o.Frames = int.Parse(args[5]); o.Draw = Environment.GetEnvironmentVariable("DRAW") != "0";
Bench.Boot(); Bench.Start(o); Bench.Run(o);
