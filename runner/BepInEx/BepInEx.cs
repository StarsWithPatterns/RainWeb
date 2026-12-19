// A small stand-in for the mod loader that Rain World mods are written for. Only the parts mods use themselves:
// the plugin base class, logging, settings and paths. Loading is done by Plugins.cs in the runner.
using System.Globalization;
using RainWeb.Shim;
using UnityEngine;

namespace BepInEx
{
    [AttributeUsage(AttributeTargets.Class)]
    public class BepInPlugin(string GUID, string Name, string Version) : Attribute
    {
        public string GUID { get; } = GUID;
        public string Name { get; } = Name;
        public Version Version { get; } = System.Version.TryParse(Version, out var v) ? v : new Version(1, 0);
    }
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class BepInDependency : Attribute
    {
        [Flags] public enum DependencyFlags { HardDependency = 1, SoftDependency = 2 }
        public string DependencyGUID { get; }
        public DependencyFlags Flags { get; }
        public Version MinimumVersion { get; } = new(0, 0);
        public BepInDependency(string DependencyGUID, DependencyFlags Flags = DependencyFlags.HardDependency) { this.DependencyGUID = DependencyGUID; this.Flags = Flags; }
        public BepInDependency(string DependencyGUID, string MinimumDependencyVersion) : this(DependencyGUID) { if (Version.TryParse(MinimumDependencyVersion, out var v)) MinimumVersion = v; }
    }
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class BepInProcess(string ProcessName) : Attribute { public string ProcessName { get; } = ProcessName; }
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class BepInIncompatibility(string IncompatibilityGUID) : Attribute { public string IncompatibilityGUID { get; } = IncompatibilityGUID; }

    public class PluginInfo
    {
        public BepInPlugin Metadata { get; set; }
        public BaseUnityPlugin Instance { get; set; }
        public string Location { get; set; } = "";
        public IEnumerable<BepInDependency> Dependencies { get; set; } = [];
        public IEnumerable<BepInProcess> Processes { get; set; } = [];
        public IEnumerable<BepInIncompatibility> Incompatibilities { get; set; } = [];
        public override string ToString() => $"{Metadata?.Name} {Metadata?.Version}";
    }
    public abstract class BaseUnityPlugin : MonoBehaviour
    {
        public static PluginInfo Starting; // set by the runner right before it creates a plugin
        public PluginInfo Info { get; }
        protected Logging.ManualLogSource Logger { get; }
        public Configuration.ConfigFile Config { get; }
        protected BaseUnityPlugin()
        {
            Info = Starting ?? new PluginInfo { Metadata = (BepInPlugin)Attribute.GetCustomAttribute(GetType(), typeof(BepInPlugin)) };
            Info.Instance = this;
            Logger = Logging.Logger.CreateLogSource(Info.Metadata?.Name ?? GetType().Name);
            Config = new Configuration.ConfigFile(Paths.ConfigPath + "/" + (Info.Metadata?.GUID ?? GetType().Name) + ".cfg", false, Info.Metadata);
        }
    }
    public static class Paths
    {
        public static string GameRootPath => "/game";
        public static string BepInExRootPath => "/game/BepInEx";
        public static string PluginPath => "/game/BepInEx/plugins";
        public static string PatcherPluginPath => "/game/BepInEx/patchers";
        public static string ConfigPath => Env.Persistent + "/BepInEx";
        public static string BepInExConfigPath => ConfigPath + "/BepInEx.cfg";
        public static string CachePath => "/game/BepInEx/cache";
        public static string ManagedPath => "/game/RainWorld_Data/Managed";
        public static string ExecutablePath => "/game/RainWorld.exe";
        public static string ProcessName => "RainWorld";
        public static string BepInExAssemblyDirectory => "/game/BepInEx/core";
        public static string BepInExAssemblyPath => "/game/BepInEx/core/BepInEx.dll";
        public static string[] DllSearchPaths => [];
    }
    public static class Utility
    {
        public static bool IsNullOrWhiteSpace(this string s) => string.IsNullOrWhiteSpace(s);
        public static string CombinePaths(params string[] p) => Path.Combine(p);
        public static string ParentDirectory(string p, int levels = 1) { for (int i = 0; i < levels; i++) p = Path.GetDirectoryName(p); return p; }
        public static bool SafeParseBool(string s, bool fallback = false) => bool.TryParse(s, out var b) ? b : fallback;
        public static bool TryDo(Action a, out Exception e) { try { a(); e = null; return true; } catch (Exception x) { e = x; return false; } }
    }
}
namespace BepInEx.Bootstrap
{
    public static class Chainloader
    {
        public static Dictionary<string, PluginInfo> PluginInfos { get; } = new();
        public static List<string> DependencyErrors { get; } = new();
        public static GameObject ManagerObject { get; set; }
        public static List<BaseUnityPlugin> Plugins => PluginInfos.Values.Select(p => p.Instance).Where(p => p is not null).ToList();
    }
}
namespace BepInEx.Logging
{
    [Flags] public enum LogLevel { None = 0, Fatal = 1, Error = 2, Warning = 4, Message = 8, Info = 16, Debug = 32, All = 63 }
    public class LogEventArgs(object data, LogLevel level, ILogSource source) : EventArgs
    {
        public object Data { get; } = data;
        public LogLevel Level { get; } = level;
        public ILogSource Source { get; } = source;
        public override string ToString() => $"[{Level}:{Source?.SourceName}] {Data}";
    }
    public interface ILogSource : IDisposable { string SourceName { get; } event EventHandler<LogEventArgs> LogEvent; }
    public interface ILogListener : IDisposable { void LogEvent(object sender, LogEventArgs e); }
    public class ManualLogSource(string sourceName) : ILogSource
    {
        public string SourceName { get; } = sourceName;
        public event EventHandler<LogEventArgs> LogEvent;
        public void Log(LogLevel level, object data)
        {
            LogEvent?.Invoke(this, new LogEventArgs(data, level, this));
            Env.Log((level & (LogLevel.Error | LogLevel.Fatal)) != 0 ? "error" : (level & LogLevel.Warning) != 0 ? "warning" : "log", $"[{SourceName}] {data}");
        }
        public void LogFatal(object data) => Log(LogLevel.Fatal, data);
        public void LogError(object data) => Log(LogLevel.Error, data);
        public void LogWarning(object data) => Log(LogLevel.Warning, data);
        public void LogMessage(object data) => Log(LogLevel.Message, data);
        public void LogInfo(object data) => Log(LogLevel.Info, data);
        public void LogDebug(object data) => Log(LogLevel.Debug, data);
        public void Dispose() { }
    }
    public static class Logger
    {
        public static ICollection<ILogListener> Listeners { get; } = new List<ILogListener>();
        public static ICollection<ILogSource> Sources { get; } = new List<ILogSource>();
        public static ManualLogSource CreateLogSource(string name) { var s = new ManualLogSource(name); Sources.Add(s); return s; }
    }
}
namespace BepInEx.Configuration
{
    public class ConfigDefinition(string section, string key) : IEquatable<ConfigDefinition>
    {
        public string Section { get; } = section;
        public string Key { get; } = key;
        public bool Equals(ConfigDefinition o) => o is not null && o.Section == Section && o.Key == Key;
        public override bool Equals(object o) => Equals(o as ConfigDefinition);
        public override int GetHashCode() => HashCode.Combine(Section, Key);
        public override string ToString() => Section + "." + Key;
    }
    public abstract class AcceptableValueBase(Type valueType)
    {
        public Type ValueType { get; } = valueType;
        public abstract object Clamp(object value);
        public abstract bool IsValid(object value);
        public abstract string ToDescriptionString();
    }
    public class AcceptableValueRange<T>(T minValue, T maxValue) : AcceptableValueBase(typeof(T)) where T : IComparable
    {
        public virtual T MinValue { get; } = minValue;
        public virtual T MaxValue { get; } = maxValue;
        public override object Clamp(object v) => MinValue.CompareTo(v) > 0 ? MinValue : MaxValue.CompareTo(v) < 0 ? MaxValue : v;
        public override bool IsValid(object v) => MinValue.CompareTo(v) <= 0 && MaxValue.CompareTo(v) >= 0;
        public override string ToDescriptionString() => $"# From {MinValue} to {MaxValue}";
    }
    public class AcceptableValueList<T>(params T[] values) : AcceptableValueBase(typeof(T)) where T : IEquatable<T>
    {
        public virtual T[] AcceptableValues { get; } = values;
        public override object Clamp(object v) => IsValid(v) ? v : AcceptableValues[0];
        public override bool IsValid(object v) => v is T x && AcceptableValues.Any(a => a.Equals(x));
        public override string ToDescriptionString() => "# One of " + string.Join(", ", AcceptableValues);
    }
    public class ConfigDescription(string description, AcceptableValueBase acceptableValues = null, params object[] tags)
    {
        public string Description { get; } = description;
        public AcceptableValueBase AcceptableValues { get; } = acceptableValues;
        public object[] Tags { get; } = tags;
        public static ConfigDescription Empty { get; } = new("");
    }
    public sealed class SettingChangedEventArgs(ConfigEntryBase changed) : EventArgs { public ConfigEntryBase ChangedSetting { get; } = changed; }
    public abstract class ConfigEntryBase
    {
        public ConfigFile ConfigFile { get; internal set; }
        public ConfigDefinition Definition { get; internal set; }
        public ConfigDescription Description { get; internal set; }
        public Type SettingType { get; internal set; }
        public object DefaultValue { get; internal set; }
        public abstract object BoxedValue { get; set; }
        public string GetSerializedValue() => BoxedValue is KeyboardShortcut k ? k.Serialize() : Convert.ToString(BoxedValue, CultureInfo.InvariantCulture);
        public void SetSerializedValue(string s)
        {
            try { BoxedValue = SettingType.IsEnum ? Enum.Parse(SettingType, s, true) : SettingType == typeof(KeyboardShortcut) ? KeyboardShortcut.Deserialize(s) : Convert.ChangeType(s, SettingType, CultureInfo.InvariantCulture); }
            catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException or ArgumentException) { Env.Log("warning", $"Setting {Definition} could not be read, so it keeps its usual value"); }
        }
    }
    public sealed class ConfigEntry<T> : ConfigEntryBase
    {
        T value;
        public event EventHandler SettingChanged;
        public T Value
        {
            get => value;
            set
            {
                var v = Description?.AcceptableValues is { } a ? (T)a.Clamp(value) : value;
                if (EqualityComparer<T>.Default.Equals(this.value, v)) return;
                this.value = v; SettingChanged?.Invoke(this, new SettingChangedEventArgs(this)); ConfigFile?.Changed(this);
            }
        }
        public override object BoxedValue { get => value; set => Value = (T)value; }
        internal void Start(T v) => value = v;
    }
    public struct KeyboardShortcut(KeyCode mainKey, params KeyCode[] modifiers)
    {
        readonly KeyCode[] more = modifiers;
        public static readonly KeyboardShortcut Empty = default;
        public KeyCode MainKey { get; } = mainKey;
        public IEnumerable<KeyCode> Modifiers => more ?? [];
        bool Held => Modifiers.All(UnityEngine.Input.GetKey);
        public bool IsDown() => MainKey != KeyCode.None && UnityEngine.Input.GetKeyDown(MainKey) && Held;
        public bool IsPressed() => MainKey != KeyCode.None && UnityEngine.Input.GetKey(MainKey) && Held;
        public bool IsUp() => MainKey != KeyCode.None && UnityEngine.Input.GetKeyUp(MainKey) && Held;
        public string Serialize() => string.Join(" + ", Modifiers.Prepend(MainKey));
        public static KeyboardShortcut Deserialize(string s) { var k = s.Split('+').Select(x => Enum.TryParse<KeyCode>(x.Trim(), out var c) ? c : KeyCode.None).ToArray(); return new(k[0], k[1..]); }
        public override string ToString() => Serialize();
    }
    public class ConfigFile
    {
        readonly Dictionary<ConfigDefinition, ConfigEntryBase> entries = new();
        readonly Dictionary<ConfigDefinition, string> saved = new();
        public string ConfigFilePath { get; }
        public bool SaveOnConfigSet { get; set; } = true;
        public event EventHandler ConfigReloaded;
        public event EventHandler<SettingChangedEventArgs> SettingChanged;
        public ICollection<ConfigDefinition> Keys => entries.Keys;
        public int Count => entries.Count;
        public ConfigFile(string configPath, bool saveOnInit) : this(configPath, saveOnInit, null) { }
        public ConfigFile(string configPath, bool saveOnInit, BepInPlugin owner) { ConfigFilePath = configPath; Reload(); if (saveOnInit) Save(); }
        public ConfigEntryBase this[ConfigDefinition d] => entries[d];
        public ConfigEntryBase this[string section, string key] => entries[new(section, key)];
        public void Reload()
        {
            if (!Files.File_Exists(ConfigFilePath)) return;
            var section = "";
            foreach (var raw in Files.File_ReadAllText(ConfigFilePath).Split('\n'))
            {
                var l = raw.Trim(); int i = l.IndexOf('=');
                if (l.StartsWith('[') && l.EndsWith(']')) section = l[1..^1];
                else if (l.Length > 0 && l[0] != '#' && i > 0)
                {
                    var d = new ConfigDefinition(section, l[..i].Trim()); saved[d] = l[(i + 1)..].Trim();
                    if (entries.TryGetValue(d, out var e)) e.SetSerializedValue(saved[d]);
                }
            }
            ConfigReloaded?.Invoke(this, EventArgs.Empty);
        }
        public void Save()
        {
            foreach (var (d, e) in entries) saved[d] = e.GetSerializedValue();
            Files.File_WriteAllText(ConfigFilePath, string.Join("\n", saved.GroupBy(p => p.Key.Section).Select(g => $"[{g.Key}]\n" + string.Join("\n", g.Select(p => $"{p.Key.Key} = {p.Value}")) + "\n")));
        }
        internal void Changed(ConfigEntryBase e) { SettingChanged?.Invoke(this, new(e)); if (SaveOnConfigSet) Save(); }
        public ConfigEntry<T> Bind<T>(ConfigDefinition d, T defaultValue, ConfigDescription c = null)
        {
            if (entries.TryGetValue(d, out var old)) return (ConfigEntry<T>)old;
            var e = new ConfigEntry<T> { Definition = d, Description = c ?? ConfigDescription.Empty, SettingType = typeof(T), DefaultValue = defaultValue };
            e.Start(defaultValue);
            if (saved.TryGetValue(d, out var s)) e.SetSerializedValue(s);
            e.ConfigFile = this; entries[d] = e; return e;
        }
        public ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, ConfigDescription c = null) => Bind(new ConfigDefinition(section, key), defaultValue, c);
        public ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description) => Bind(new ConfigDefinition(section, key), defaultValue, new ConfigDescription(description));
        public bool TryGetEntry<T>(ConfigDefinition d, out ConfigEntry<T> e) { e = entries.TryGetValue(d, out var x) ? x as ConfigEntry<T> : null; return e != null; }
        public bool TryGetEntry<T>(string section, string key, out ConfigEntry<T> e) => TryGetEntry(new ConfigDefinition(section, key), out e);
        public bool ContainsKey(ConfigDefinition d) => entries.ContainsKey(d);
    }
}
