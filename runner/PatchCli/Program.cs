// Writes prepared DLLs to a local folder, for compiling Runner against. Usage: PatchCli <Managed> <Shim.dll> <out>
// "open" in place of Shim.dll only makes the game's private members visible, for compiling Shim against.
Directory.CreateDirectory(args[2]);
if (args[1] == "open") { File.WriteAllBytes(Path.Combine(args[2], "Assembly-CSharp.dll"), RainWeb.GamePatcher.OpenUp(File.ReadAllBytes(Path.Combine(args[0], "Assembly-CSharp.dll")), Get)); return; }
if (args.Length > 4 && args[3] == "mods")
{   // PatchCli <Managed> <Shim.dll> <prepared game, changed in place> mods <BepInEx.dll> <folder/file.dll>=<path>...
    byte[] From(string n) => n == "Shim" ? File.ReadAllBytes(args[1]) : n == "BepInEx" ? File.ReadAllBytes(args[4]) : File.Exists(Path.Combine(args[2], n + ".dll")) ? File.ReadAllBytes(Path.Combine(args[2], n + ".dll")) : Get(n);
    File.WriteAllText(Path.Combine(args[2], "mods.txt"), RainWeb.GamePatcher.RunMods(From, File.ReadAllBytes(args[1]), args[5..].Select(a => (a.Split('=')[0], File.ReadAllBytes(a.Split('=', 2)[1]))).ToArray(), (n, b) => File.WriteAllBytes(Path.Combine(args[2], n + ".dll"), b))); return;
}
byte[] Get(string n) { var f = Path.Combine(args[0], n + ".dll"); if (n == "Shim") f = args[1]; return File.Exists(f) ? File.ReadAllBytes(f) : null; }
RainWeb.GamePatcher.Run(Get, File.ReadAllBytes(args[1]), (n, b) => File.WriteAllBytes(Path.Combine(args[2], n + ".dll"), b));
foreach (var u in RainWeb.GamePatcher.Unused) Console.WriteLine("stand-in matched nothing: " + u);
