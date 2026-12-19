// Writes prepared DLLs to a local folder, for compiling Runner against. Usage: PatchCli <Managed> <Shim.dll> <out>
Directory.CreateDirectory(args[2]);
byte[] Get(string n) { var f = Path.Combine(args[0], n + ".dll"); if (n == "Shim") f = args[1]; return File.Exists(f) ? File.ReadAllBytes(f) : null; }
RainWeb.GamePatcher.Run(Get, File.ReadAllBytes(args[1]), (n, b) => File.WriteAllBytes(Path.Combine(args[2], n + ".dll"), b));
foreach (var u in RainWeb.GamePatcher.Unused) Console.WriteLine("stand-in matched nothing: " + u);
