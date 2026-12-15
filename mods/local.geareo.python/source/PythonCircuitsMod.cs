using System.Text.RegularExpressions;
using BepInEx.Configuration;
using BepInEx.Logging;
using GeareoModLoader;
using GRP;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Rhizomatic.ImUI;
using UnityEngine;

namespace GeareoPython;

public sealed class PythonCircuitsMod : IGeareoMod
{
    internal static ManualLogSource Logger = null!;
    internal static string Python = null!;
    internal static string Scripts = null!;
    internal static string Worker = null!;
    internal static string Editor = null!;
    internal static readonly Dictionary<IntPtr, CircuitSession> Circuits = new();
    internal static readonly Dictionary<IntPtr, StepperDrive> Motors = new();
    internal static readonly Dictionary<IntPtr, (int PartCount, int Tick)> ActiveWorlds = new();
    internal const string ScriptKey = "geareo_python_script";
    internal const string AngleSensorKey = "geareo_python_angle_sensor";
    internal const string StepperKey = "geareo_python_stepper";
    internal const string StepperTorqueScaleKey = "geareo_python_stepper_torque_scale";
    internal const string StepperTitle = "geareo_python_stepper_title";

    public void Load(ModContext context)
    {
        Logger = context.Log;
        Worker = Path.Combine(context.Directory, "worker.py");
        Editor = Path.Combine(context.Directory, "editor.py");
        foreach (string file in new[] { Worker, Editor })
        {
            if (!File.Exists(file))
                throw new FileNotFoundException($"Python Circuits requires {Path.GetFileName(file)} in its package.", file);
        }

        var localPython = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Python", "Python313", "python.exe");
        var config = new ConfigFile(Path.Combine(context.DataDirectory, "python.cfg"), saveOnInit: true);
        Python = config.Bind("Python", "Executable", File.Exists(localPython) ? localPython : "python.exe",
            "Python executable for local circuit scripts.").Value;
        Scripts = Path.Combine(context.DataDirectory, "scripts");
        Directory.CreateDirectory(Scripts);
        string examples = Path.Combine(context.Directory, "examples");
        foreach (string example in Directory.Exists(examples)
            ? Directory.EnumerateFiles(examples, "*.py") : Enumerable.Empty<string>())
        {
            string destination = Path.Combine(Scripts, Path.GetFileName(example));
            if (!File.Exists(destination))
                File.Copy(example, destination);
        }

        BuiltinDemo.Install(context.Directory);
        context.Harmony.PatchAll(typeof(PythonCircuitsMod).Assembly);
        Logger.LogInfo("Python circuit and stepper hooks installed.");
    }

    internal static string? ScriptPath(string? file)
    {
        if (file is null || !Regex.IsMatch(file, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,80}\.py\z"))
            return null;
        return Path.Combine(Scripts, file);
    }

    internal static string ReadSetting(Part part, string key) =>
        part.metadata?[key]?.ToString() ?? "";

    internal static void WriteSetting(Part part, string key, string value)
    {
        var metadata = part.metadata;
        if (metadata is null)
            part.metadata = metadata = new JObject();
        if (value.Length == 0)
            metadata.Remove(key);
        else
            metadata[key] = new JValue(value);
    }
}

[HarmonyPatch(typeof(CircuitPart), nameof(CircuitPart.OnExpositorUI))]
internal static class CircuitInspector
{
    private static void Postfix(CircuitPart __instance, ImUIBuilder __0)
    {
        if (__instance is null || __0 is null)
            return;
        var current = PythonCircuitsMod.ReadSetting(__instance, PythonCircuitsMod.ScriptKey);
        var file = (__0.Text("Python script", current, Array.Empty<ViewParam>()) ?? "").Trim();
        if (file != current)
            PythonCircuitsMod.WriteSetting(__instance, PythonCircuitsMod.ScriptKey, file);
        var path = PythonCircuitsMod.ScriptPath(file);
        bool newScript = file.Length == 0;
        if ((newScript || path is not null) &&
            __0.Button(newScript ? "New Python script" : "Edit Python script", Array.Empty<ViewParam>()))
        {
            try
            {
                if (newScript)
                {
                    do
                    {
                        file = $"circuit_{(ulong)__instance.id}_{Guid.NewGuid():N}.py";
                        path = PythonCircuitsMod.ScriptPath(file);
                    }
                    while (File.Exists(path));
                }
                var editor = new System.Diagnostics.ProcessStartInfo(PythonCircuitsMod.Python)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = PythonCircuitsMod.Scripts
                };
                foreach (string argument in new[] { "-I", "-B", PythonCircuitsMod.Editor, path! })
                    editor.ArgumentList.Add(argument);
                using var process = System.Diagnostics.Process.Start(editor);
                if (process is null)
                    throw new InvalidOperationException("Python editor did not start.");
                if (newScript)
                    PythonCircuitsMod.WriteSetting(__instance, PythonCircuitsMod.ScriptKey, file);
            }
            catch (Exception ex)
            {
                PythonCircuitsMod.Logger.LogWarning($"Could not open Python script. {ex.Message}");
            }
        }
    }
}

[HarmonyPatch(typeof(SandboxFramePage), nameof(SandboxFramePage.Setup))]
internal static class StepperCatalog
{
    private static void Prefix(SandboxFramePage __instance)
    {
        var catalog = __instance?.projectContainer?.project?.sandboxCatalog;
        if (catalog is null)
            return;
        try
        {
            var parts = catalog.parts;
            PartDefinition? motor = null;
            PartDefinition? bearing = null;
            for (int i = 0; i < parts.Count; i++)
            {
                var entry = parts[i];
                if (entry.config.titleKey == PythonCircuitsMod.StepperTitle)
                    return;
                if (entry.config.titleKey == "prj_part_ttl_bearing_motor")
                    motor = entry;
                if (entry.module?.part?.key == "bearing")
                    bearing ??= entry;
            }
            motor ??= bearing;
            if (motor is null)
                return;
            var definition = UnityEngine.Object.Instantiate(motor.config);
            definition.titleKey = PythonCircuitsMod.StepperTitle;
            var stepper = definition.CreateThing<PartDefinition>(catalog.context);
            var module = stepper.module;
            var data = module.data is null ? new JObject() : new JObject(module.data);
            var metadata = data["_m"]?.TryCast<JObject>() ?? new JObject();
            metadata[PythonCircuitsMod.StepperKey] = new JValue("true");
            data["_m"] = metadata;
            data["useMotor"] = new JValue(true);
            module.data = data;
            module.BuildChecksum();
            parts.Add(stepper);
            PythonCircuitsMod.Logger.LogInfo("Added Stepper Motor to the parts catalog.");
        }
        catch (Exception ex)
        {
            PythonCircuitsMod.Logger.LogWarning($"Could not add the Stepper Motor catalog entry. {ex}");
        }
    }
}

[HarmonyPatch(typeof(PartDefinitionConfig), "get_title")]
internal static class StepperCatalogTitle
{
    private static void Postfix(PartDefinitionConfig __instance, ref string __result)
    {
        if (__instance?.titleKey == PythonCircuitsMod.StepperTitle)
            __result = "Stepper Motor";
    }
}

[HarmonyPatch(typeof(PartDefinitionConfig), "get_tooltip")]
internal static class StepperCatalogTooltip
{
    private static void Postfix(PartDefinitionConfig __instance, ref string __result)
    {
        if (__instance?.titleKey == PythonCircuitsMod.StepperTitle)
            __result = "A bearing motor with Python angle, speed, and rotation lock controls.";
    }
}

[HarmonyPatch(typeof(BearingPart), nameof(BearingPart.OnExpositorUI))]
internal static class BearingInspector
{
    private static void Postfix(BearingPart __instance, ImUIBuilder __0)
    {
        if (__instance is null || __0 is null)
            return;
        var sensor = PythonCircuitsMod.ReadSetting(__instance, PythonCircuitsMod.AngleSensorKey) == "true";
        var readOnly = __0.Toggle("Python angle sensor", sensor, Array.Empty<ViewParam>());
        if (readOnly != sensor)
        {
            PythonCircuitsMod.WriteSetting(__instance, PythonCircuitsMod.AngleSensorKey, readOnly ? "true" : "");
            if (readOnly)
            {
                PythonCircuitsMod.WriteSetting(__instance, PythonCircuitsMod.StepperKey, "");
                __instance.useMotor.SetValue(false);
            }
        }
        if (readOnly)
            return;
        var current = PythonCircuitsMod.ReadSetting(__instance, PythonCircuitsMod.StepperKey) == "true";
        var enabled = __0.Toggle("Python stepper", current, Array.Empty<ViewParam>());
        if (enabled == current)
            return;
        PythonCircuitsMod.WriteSetting(__instance, PythonCircuitsMod.StepperKey, enabled ? "true" : "");
        if (enabled)
            __instance.useMotor.SetValue(true);
    }
}

[HarmonyPatch(typeof(HubSim), nameof(HubSim.ShiftReceivers))]
internal static class SimulationSignalTick
{
    private static void Postfix(HubSim __instance)
    {
        if (__instance?.project is { } sim)
            UpdateSimulation(sim);
    }

    internal static void UpdateSimulation(ProjectSim __instance)
    {
        var parts = __instance.parts?.Count > 0 ? __instance.parts : __instance.currentParts;
        var handles = __instance.simHandles;
        int partCount = parts?.Count ?? 0;
        if (partCount == 0 && handles is not null)
        {
            for (int i = 0; i < handles.Count; i++)
                partCount += handles[i]?.partSims?.Count ?? 0;
        }
        if (partCount == 0)
        {
            SimulationEnd.RemoveWorld(__instance.Pointer);
            return;
        }

        var pointer = __instance.Pointer;
        var tick = __instance.ticks;
        bool known = PythonCircuitsMod.ActiveWorlds.TryGetValue(pointer, out var last);
        if (!known || last.PartCount != partCount || tick == 8)
        {
            PythonCircuitsMod.Logger.LogDebug($"Scanning {partCount} simulation parts at tick {tick}.");
            if (parts?.Count > 0)
            {
                for (int i = 0; i < parts.Count; i++)
                    AddPart(parts[i]);
            }
            else if (handles is not null)
            {
                for (int i = 0; i < handles.Count; i++)
                {
                    var handleParts = handles[i]?.partSims;
                    if (handleParts is null)
                        continue;
                    for (int j = 0; j < handleParts.Count; j++)
                        AddPart(handleParts[j]);
                }
            }
        }
        PythonCircuitsMod.ActiveWorlds[pointer] = (partCount, tick);
        if ((known && last.Tick == tick) || __instance.paused?.value == true)
            return;

        foreach (var circuit in PythonCircuitsMod.Circuits.Values)
        {
            if (circuit.Simulation == pointer)
                circuit.Tick(__instance.deltaTime * Math.Max(1, known ? tick - last.Tick : 1));
        }
        foreach (var drive in PythonCircuitsMod.Motors.Values)
        {
            if (drive.Simulation == pointer)
                drive.Update();
        }
    }

    internal static void AddPart(PartSim sim)
    {
        var part = sim?.part;
        if (part is null)
            return;
        if (sim!.TryCast<GrabberPartSim>() is { } grabber)
        {
            foreach (var existing in PythonCircuitsMod.Circuits.Values)
                if (existing.Simulation == sim.project.Pointer)
                    existing.RegisterGrabber(grabber);
        }
        if (!PythonCircuitsMod.Circuits.ContainsKey(sim.Pointer))
        {
            string? script = PythonCircuitsMod.ScriptPath(PythonCircuitsMod.ReadSetting(part, PythonCircuitsMod.ScriptKey));
            if (script is not null && sim.TryCast<CircuitPartSim>() is { } circuit &&
                part.TryCast<CircuitPart>() is { } definition)
            {
                var session = new CircuitSession(circuit, definition, script);
                PythonCircuitsMod.Circuits.Add(sim.Pointer, session);
                var parts = sim.project.parts;
                if (parts is not null)
                {
                    for (int i = 0; i < parts.Count; i++)
                        if (parts[i].TryCast<GrabberPartSim>() is { } existingGrabber)
                            session.RegisterGrabber(existingGrabber);
                }
            }
        }
        bool sensor = PythonCircuitsMod.ReadSetting(part, PythonCircuitsMod.AngleSensorKey) == "true";
        bool stepper = PythonCircuitsMod.ReadSetting(part, PythonCircuitsMod.StepperKey) == "true";
        if (!PythonCircuitsMod.Motors.ContainsKey(sim.Pointer) && (sensor || stepper) &&
            sim.TryCast<BearingPartSim>() is { } bearing && bearing.joint)
        {
            PythonCircuitsMod.Motors.Add(sim.Pointer, new StepperDrive(bearing, sensor));
        }
    }
}

[HarmonyPatch(typeof(BearingPartSim), nameof(BearingPartSim.BodiesReady))]
internal static class BearingSetup
{
    private static void Postfix(BearingPartSim __instance)
    {
        if (__instance is not null)
            SimulationSignalTick.AddPart(__instance);
    }
}

[HarmonyPatch(typeof(BearingPartSim), nameof(BearingPartSim.SimPrePhysicsUpdate))]
internal static class BearingPhysics
{
    private static void Postfix(BearingPartSim __instance)
    {
        if (__instance is not null && PythonCircuitsMod.Motors.TryGetValue(__instance.Pointer, out var drive))
            drive.Update();
    }
}

[HarmonyPatch(typeof(ProjectSim), nameof(ProjectSim.Clear))]
internal static class SimulationEnd
{
    private static void Prefix(ProjectSim __instance)
    {
        if (__instance is not null)
            RemoveWorld(__instance.Pointer);
    }

    internal static void RemoveWorld(IntPtr pointer)
    {
        if (!PythonCircuitsMod.ActiveWorlds.Remove(pointer))
            return;
        foreach (var circuit in PythonCircuitsMod.Circuits.Values.Where(session => session.Simulation == pointer).ToArray())
        {
            PythonCircuitsMod.Circuits.Remove(circuit.PartPointer);
            circuit.Dispose();
        }
        foreach (var drive in PythonCircuitsMod.Motors.Values.Where(drive => drive.Simulation == pointer).ToArray())
            PythonCircuitsMod.Motors.Remove(drive.PartPointer);
    }
}
