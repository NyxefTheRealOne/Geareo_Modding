using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
namespace GeareoModLoader;

internal sealed class ModManifest
{
    public int ApiVersion { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    public string Creator { get; set; } = "";
    public string Assembly { get; set; } = "";
    public string EntryType { get; set; } = "";
    public int Priority { get; set; }
    public string[] ExclusiveClaims { get; set; } = Array.Empty<string>();
}

internal sealed record ModPackage(string Directory, ModManifest Manifest);
internal sealed record ModSelection(bool Enabled, int? Priority);
internal sealed record ModStatus(string Message, bool Loaded);

internal sealed partial class ModLibrary
{
    internal const int MinPriority = -999;
    internal const int MaxPriority = 999;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
    private static readonly Regex IdPattern = new(@"\A[a-z0-9][a-z0-9._-]{0,95}\z");
    private static readonly Regex DllPattern = new(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\.dll\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ClaimPattern = new(@"\A[A-Za-z0-9][A-Za-z0-9:._/+-]{0,159}\z");

    private readonly string _settingsFile;
    private readonly ManualLogSource _log;
    private Dictionary<string, ModSelection> _selection = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModPackage> _attempted = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModSelection> _startupSelections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModStatus> _status = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, string> _entryModules = new();
    private readonly Dictionary<string, string> _changeErrors = new(StringComparer.Ordinal);
    internal string Root { get; }
    internal string? SettingsError { get; private set; }
    internal IReadOnlyList<ModPackage> Packages { get; private set; } = Array.Empty<ModPackage>();
    internal IReadOnlyList<string> Problems { get; private set; } = Array.Empty<string>();
    internal bool RestartRequired => Packages.Any(IsPending) ||
        Packages.Any(package => Selection(package).Enabled &&
            (!_attempted.TryGetValue(package.Manifest.Id, out var started) ||
             started.Directory != package.Directory || started.Manifest.Version != package.Manifest.Version ||
             EffectivePriority(package) != _startupSelections[package.Manifest.Id].Priority)) ||
        _attempted.Keys.Any(id => !Packages.Any(p => p.Manifest.Id == id && Selection(p).Enabled));

    internal ModLibrary(string root, string settingsFile, ManualLogSource log)
    {
        Root = root;
        _settingsFile = settingsFile;
        _log = log;
    }

    internal void Start()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                var stored = JsonSerializer.Deserialize<Dictionary<string, ModSelection>>(
                    File.ReadAllText(_settingsFile), Json);
                if (stored is null || stored.Values.Any(value => value is null ||
                    value.Priority is < MinPriority or > MaxPriority))
                    throw new InvalidDataException("Invalid mod settings.");
                _selection = new Dictionary<string, ModSelection>(stored, StringComparer.Ordinal);
            }
        }
        catch (Exception ex)
        {
            SettingsError = "Could not read mod settings. See the BepInEx log.";
            _log.LogError(ex);
        }

        ApplyPendingChanges();
        Refresh();
        var enabled = OrderedPackages().Where(package => Selection(package).Enabled).ToArray();
        var owners = new Dictionary<string, ModPackage>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < enabled.Length; i++)
        {
            var package = enabled[i];
            var id = package.Manifest.Id;
            _attempted.Add(id, package);
            _startupSelections.Add(id, new ModSelection(true, EffectivePriority(package)));
            var conflict = package.Manifest.ExclusiveClaims.FirstOrDefault(owners.ContainsKey);
            if (conflict is not null)
            {
                var message = $"Blocked by {owners[conflict].Manifest.Name} ({conflict})";
                _log.LogWarning($"{id} v{package.Manifest.Version}: {message}");
                _status.Add(id, new ModStatus(message, false));
                continue;
            }
            if (!TryLoad(package, i, enabled.Length))
                continue;
            foreach (string claim in package.Manifest.ExclusiveClaims)
                owners.Add(claim, package);
        }
    }

    internal void Refresh()
    {
        var packages = new List<ModPackage>();
        var problems = _changeErrors.Values.ToList();
        try
        {
            Directory.CreateDirectory(Root);
            foreach (string folder in Directory.GetDirectories(Root).OrderBy(path => path, StringComparer.Ordinal))
            {
                string path = Path.Combine(folder, "mod.json");
                if (!File.Exists(path))
                    continue;
                try
                {
                    packages.Add(new ModPackage(folder, ReadManifest(folder)));
                }
                catch (Exception ex)
                {
                    problems.Add($"{Path.GetFileName(folder)}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            problems.Add($"Could not scan mods. {ex.Message}");
        }
        Packages = packages.GroupBy(p => p.Manifest.Id, StringComparer.Ordinal).Where(group =>
        {
            if (group.Count() == 1)
                return true;
            problems.Add($"Duplicate mod ID {group.Key} in {string.Join(", ", group.Select(p => Path.GetFileName(p.Directory)))}");
            return false;
        }).Select(group => group.Single()).ToArray();
        Problems = problems;
        foreach (string problem in problems)
            _log.LogWarning(problem);
    }

    internal IEnumerable<ModPackage> OrderedPackages() => Packages
        .OrderByDescending(EffectivePriority).ThenBy(p => p.Manifest.Id, StringComparer.Ordinal);

    internal ModSelection Selection(ModPackage package) =>
        _selection.GetValueOrDefault(package.Manifest.Id) ?? new ModSelection(false, null);
    internal int EffectivePriority(ModPackage package) =>
        Selection(package).Priority ?? package.Manifest.Priority;

    internal string Status(ModPackage package)
    {
        string id = package.Manifest.Id;
        bool enabled = Selection(package).Enabled;
        if (!_status.TryGetValue(id, out var status))
            return enabled ? "Enables after restart" : "Disabled";
        if (!enabled)
            return "Disables after restart";
        if (_attempted[id].Manifest.Version != package.Manifest.Version)
            return "Version changes after restart";
        if (EffectivePriority(package) != _startupSelections[id].Priority)
            return "Priority changes after restart";
        return status.Message;
    }

    internal void SetSelection(ModPackage package, bool enabled, int? priority)
    {
        var next = new Dictionary<string, ModSelection>(_selection, StringComparer.Ordinal)
        {
            [package.Manifest.Id] = new(enabled, priority)
        };
        SaveSelections(next);
    }

    private void SaveSelections(Dictionary<string, ModSelection> next)
    {
        if (SettingsError is not null)
            throw new InvalidOperationException(SettingsError);
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
        string temporary = _settingsFile + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(next, Json));
        File.Move(temporary, _settingsFile, overwrite: true);
        _selection = next;
    }

    private bool TryLoad(ModPackage package, int position, int count)
    {
        var manifest = package.Manifest;
        ModContext? context = null;
        try
        {
            string entryPath = Path.Combine(package.Directory, manifest.Assembly);
            Guid moduleId = ReadModuleId(entryPath);
            if (_entryModules.TryGetValue(moduleId, out string? owner))
                throw new InvalidDataException($"The entry DLL is a copy of the one loaded for {owner}.");
            string dataDirectory = Path.Combine(Paths.ConfigPath, "GeareoMods", manifest.Id);
            Directory.CreateDirectory(dataDirectory);
            var loadContext = new PackageLoadContext(package);
            var assembly = loadContext.LoadFromAssemblyPath(entryPath);
            _entryModules.Add(moduleId, manifest.Id);
            var type = assembly.GetType(manifest.EntryType, throwOnError: true)!;
            if (!typeof(IGeareoMod).IsAssignableFrom(type) || !type.IsClass || type.IsAbstract)
                throw new InvalidDataException($"{manifest.EntryType} must be a concrete IGeareoMod.");
            int prefixOrder = HarmonyLib.Priority.Normal + count - position;
            int resultOrder = HarmonyLib.Priority.Normal + position + 1;
            context = new ModContext(package, dataDirectory, EffectivePriority(package), prefixOrder, resultOrder);
            var mod = (IGeareoMod)Activator.CreateInstance(type)!;
            mod.Load(context);
            context.CompleteLoad();
            _status.Add(manifest.Id, new ModStatus("Loaded", true));
            _log.LogInfo($"Loaded {manifest.Id} v{manifest.Version} at priority {context.Priority}.");
            return true;
        }
        catch (Exception ex)
        {
            context?.RollBack();
            _status.Add(manifest.Id, new ModStatus("Load failed. See BepInEx log.", false));
            _log.LogError($"Could not load {manifest.Id} v{manifest.Version}: {ex}");
            return false;
        }
    }

    private static Guid ReadModuleId(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new PEReader(stream);
        var metadata = reader.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }

    internal static ModManifest ReadManifest(string folder)
    {
        var manifest = JsonSerializer.Deserialize<ModManifest>(
            File.ReadAllText(Path.Combine(folder, "mod.json")), Json);
        Validate(manifest, folder);
        return manifest!;
    }

    internal static bool IsValidId(string? id) =>
        id is not null && IdPattern.IsMatch(id) && !id.EndsWith('.') &&
        id.Split('.')[0] is not ("con" or "prn" or "aux" or "nul") &&
        !Regex.IsMatch(id, @"\A(?:com|lpt)[0-9](?:\.|\z)");

    private static void Validate(ModManifest? manifest, string folder)
    {
        if (manifest is null || manifest.ApiVersion != 1)
            throw new InvalidDataException("Expected apiVersion 1.");
        if (!IsValidId(manifest.Id))
            throw new InvalidDataException("Use a lowercase mod ID such as author.example.");
        if (string.IsNullOrWhiteSpace(manifest.Name) || string.IsNullOrWhiteSpace(manifest.Version) ||
            string.IsNullOrWhiteSpace(manifest.EntryType))
            throw new InvalidDataException("Name, version and entryType are required.");
        if (manifest.Assembly is null || !DllPattern.IsMatch(manifest.Assembly) ||
            !File.Exists(Path.Combine(folder, manifest.Assembly)))
            throw new InvalidDataException("Assembly must name an existing DLL in the mod folder.");
        if (manifest.Priority is < MinPriority or > MaxPriority)
            throw new InvalidDataException($"Priority must be between {MinPriority} and {MaxPriority}.");
        if (manifest.ExclusiveClaims is null ||
            manifest.ExclusiveClaims.Any(claim => claim is null || !ClaimPattern.IsMatch(claim)) ||
            manifest.ExclusiveClaims.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.ExclusiveClaims.Length)
            throw new InvalidDataException("Exclusive claims must be unique resource names.");
    }
}
internal sealed class PackageLoadContext : AssemblyLoadContext
{
    private static readonly Assembly Loader = typeof(ModContext).Assembly;
    private static readonly AssemblyLoadContext Game = GetLoadContext(Loader) ?? Default;
    private readonly ModPackage _package;

    internal PackageLoadContext(ModPackage package) : base("GeareoMod:" + package.Manifest.Id)
    {
        _package = package;
    }

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is null)
            return null;
        if (name.Name == Loader.GetName().Name)
            return Loader;
        if (name.Name.StartsWith("System.", StringComparison.Ordinal) ||
            name.Name is "System" or "mscorlib" or "netstandard")
        {
            try { return Default.LoadFromAssemblyName(name); }
            catch (FileNotFoundException) { }
        }
        string dll = name.Name + ".dll";
        string corePath = Path.Combine(Paths.BepInExRootPath, "core", dll);
        string interopPath = Path.Combine(Paths.BepInExRootPath, "interop", dll);
        if (File.Exists(corePath) || File.Exists(interopPath))
        {
            var loaded = Game.Assemblies.Concat(Default.Assemblies)
                .FirstOrDefault(candidate => AssemblyName.ReferenceMatchesDefinition(candidate.GetName(), name));
            return loaded ?? Game.LoadFromAssemblyPath(File.Exists(corePath) ? corePath : interopPath);
        }
        string path = Path.Combine(_package.Directory, dll);
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string name)
    {
        if (name != Path.GetFileName(name))
            return IntPtr.Zero;
        string dll = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll";
        string runtime = "win-" + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        foreach (string folder in new[] { Path.Combine(_package.Directory, "runtimes", runtime, "native"), _package.Directory })
        {
            string path = Path.Combine(folder, dll);
            if (File.Exists(path))
                return LoadUnmanagedDllFromPath(path);
        }
        return IntPtr.Zero;
    }
}
