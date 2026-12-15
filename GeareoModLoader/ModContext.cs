using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace GeareoModLoader;

public interface IGeareoMod
{
    void Load(ModContext context);
}

public sealed class ModContext
{
    private readonly int _prefixOrder;
    private readonly int _resultOrder;
    private readonly List<Action> _rollback = new();

    public string Id { get; }
    public string Directory { get; }
    public string DataDirectory { get; }
    public int Priority { get; }
    public ManualLogSource Log { get; }
    public Harmony Harmony { get; }

    internal ModContext(ModPackage package, string dataDirectory, int priority, int prefixOrder, int resultOrder)
    {
        Id = package.Manifest.Id;
        Directory = package.Directory;
        DataDirectory = dataDirectory;
        Priority = priority;
        _prefixOrder = prefixOrder;
        _resultOrder = resultOrder;
        Log = Logger.CreateLogSource(Id);
        Harmony = new Harmony("geareo.mods." + Id);
    }

    /// <summary>Registers a patch using the priority selected in the Mods menu.</summary>
    public void Patch(MethodBase target, MethodInfo? prefix = null, MethodInfo? postfix = null,
        MethodInfo? transpiler = null, MethodInfo? finalizer = null, MethodInfo? ilManipulator = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        Harmony.Patch(target, Ordered(prefix, _prefixOrder), Ordered(postfix, _resultOrder),
            Ordered(transpiler, _resultOrder), Ordered(finalizer, _resultOrder),
            Ordered(ilManipulator, _resultOrder));
    }

    /// <summary>Registers cleanup for a startup side effect in case Load throws.</summary>
    public void OnLoadFailure(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        _rollback.Add(cleanup);
    }

    internal void CompleteLoad() => _rollback.Clear();

    internal void RollBack()
    {
        try { Harmony.UnpatchSelf(); }
        catch (Exception ex) { Log.LogError(ex); }
        for (int i = _rollback.Count - 1; i >= 0; i--)
        {
            try { _rollback[i](); }
            catch (Exception ex) { Log.LogError(ex); }
        }
        _rollback.Clear();
        Logger.Sources.Remove(Log);
    }

    private static HarmonyMethod? Ordered(MethodInfo? method, int order) =>
        method is null ? null : new HarmonyMethod(method) { priority = order };
}
