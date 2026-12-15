using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using GRP;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GeareoPython;

internal sealed record ButtonAddress(string Channel, string Signal);
internal sealed record ButtonValue(string Channel, string Signal, bool Down);
internal sealed record InputValue(string Channel, string Signal, bool Down, bool Pressed);
internal sealed record MotorCommand(string Part, float? Speed, bool? Locked, float? Target, float? Velocity);
internal sealed record WorkerReply(List<ButtonAddress>? Watch, List<ButtonValue>? Buttons,
    List<ButtonAddress>? Pulses, List<MotorCommand>? Motors, string? Error);
internal sealed record Snapshot(float Dt, List<InputValue> Inputs, Dictionary<string, float> Angles, Dictionary<string, bool> Grabbers);

internal sealed class CircuitSession : IDisposable
{
    private sealed record Endpoint(Channel Channel, Signal Signal);
    private sealed class Input(Endpoint endpoint, HubReceiver receiver)
    {
        public readonly Endpoint Endpoint = endpoint;
        public readonly HubReceiver Receiver = receiver;
        public bool Down;
        public bool Pressed;
        public int KeyboardFrame = -1;
    }

    private readonly CircuitPartSim sim;
    private readonly CircuitPart part;
    private readonly ProjectSim projectSim;
    private readonly HubSim hub;
    private readonly Dictionary<ButtonAddress, Input> inputs = new();
    private readonly Dictionary<string, GrabberPartSim> grabbers = new(StringComparer.Ordinal);
    private readonly Dictionary<int, HubReceiver> receivers = new();
    private readonly Dictionary<ButtonAddress, Endpoint> endpoints = new();
    private readonly Dictionary<ButtonAddress, bool> held = new();
    private readonly Dictionary<ButtonAddress, int> pulses = new();
    private Process? process;
    private Task<string?>? pending;
    private long requestedAt;
    private float elapsed;

    public IntPtr PartPointer => sim.Pointer;
    public IntPtr Simulation => projectSim.Pointer;

    public CircuitSession(CircuitPartSim sim, CircuitPart part, string? script)
    {
        this.sim = sim;
        this.part = part;
        projectSim = sim.project;
        hub = projectSim.hub;
        if (script is null)
            return;
        if (!File.Exists(script))
        {
            PythonCircuitsMod.Logger.LogWarning($"Python script {Path.GetFileName(script)} is missing.");
            return;
        }

        try
        {
            var start = new ProcessStartInfo(PythonCircuitsMod.Python)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = PythonCircuitsMod.Scripts
            };
            foreach (string argument in new[] { "-I", "-B", "-u", "-X", "utf8", PythonCircuitsMod.Worker, script })
                start.ArgumentList.Add(argument);
            process = Process.Start(start) ?? throw new InvalidOperationException("Python did not start.");
            process.ErrorDataReceived += (_, args) =>
            {
                if (!string.IsNullOrEmpty(args.Data))
                    PythonCircuitsMod.Logger.LogInfo($"Python {Path.GetFileName(script)} | {args.Data}");
            };
            process.BeginErrorReadLine();
            requestedAt = Stopwatch.GetTimestamp();
            pending = process.StandardOutput.ReadLineAsync();
            PythonCircuitsMod.Logger.LogInfo($"Started {Path.GetFileName(script)} on circuit {part.name.value}.");
        }
        catch (Exception ex)
        {
            Fail(ex.ToString());
        }
    }

    public void Tick(float dt)
    {
        if (process is null)
            return;
        try
        {
            elapsed += dt;
            int frame = Time.frameCount;
            var keyboard = Keyboard.current;
            foreach (var input in inputs.Values)
            {
                var endpoint = input.Endpoint;
                bool down = input.Receiver.GetValue(endpoint.Signal) > 0.5f;
                if (endpoint.Channel.keyboard.value && endpoint.Signal.type == SignalType.Keyboard)
                {
                    if (keyboard is not null && Application.isFocused && keyboard[endpoint.Signal.inputKey] is { } key)
                    {
                        down |= key.isPressed;
                        if (input.KeyboardFrame != frame && key.wasPressedThisFrame)
                        {
                            input.KeyboardFrame = frame;
                            input.Pressed = true;
                        }
                    }
                }
                input.Pressed |= down && !input.Down;
                input.Down = down;
            }

            if (pending?.IsCompleted == true)
            {
                var line = pending.GetAwaiter().GetResult();
                var reply = line is null ? null : JsonSerializer.Deserialize<WorkerReply>(line);
                if (reply is null)
                    throw new InvalidOperationException("Python exited without returning a result.");
                if (reply.Error is not null)
                    throw new InvalidOperationException(reply.Error);
                var drives = FindSteppers();
                Apply(reply, drives);
                var angles = drives.Where(pair => pair.Value.HasAngle)
                    .ToDictionary(pair => pair.Key, pair => pair.Value.Angle);
                var snapshot = new Snapshot(elapsed, inputs.Select(pair =>
                    new InputValue(pair.Key.Channel, pair.Key.Signal, pair.Value.Down, pair.Value.Pressed)).ToList(),
                    angles, grabbers.ToDictionary(pair => pair.Key, pair => pair.Value.joints?.Count > 0));
                foreach (var input in inputs.Values)
                    input.Pressed = false;
                elapsed = 0;
                requestedAt = Stopwatch.GetTimestamp();
                pending = Exchange(process, JsonSerializer.Serialize(snapshot));
            }
            else if ((Stopwatch.GetTimestamp() - requestedAt) / (double)Stopwatch.Frequency > 5)
            {
                throw new TimeoutException("Python took more than five seconds to answer.");
            }

            foreach (var button in held.Keys.Concat(pulses.Keys).Distinct())
            {
                var endpoint = Resolve(button);
                if (endpoint is not null && sim.transmitter)
                {
                    var transmitter = sim.transmitter;
                    if (!transmitter.hub)
                    {
                        // The normal Circuit setup skips its transmitter when
                        // the block has no visual circuit assigned.
                        transmitter.Setup(sim, part.Cast<IWithTransmitter>());
                    }
                    transmitter.Transmit(endpoint.Channel.id, endpoint.Signal, 1f);
                }
            }
            foreach (var button in pulses.Keys.ToArray())
            {
                if (pulses[button] <= 1)
                    pulses.Remove(button);
                else
                    pulses[button]--;
            }
        }
        catch (Exception ex)
        {
            Fail(ex.ToString());
        }
    }

    internal void RegisterGrabber(GrabberPartSim grabber)
    {
        if (grabber.part.project.Pointer != part.project.Pointer)
            return;
        grabbers.TryAdd(grabber.part.name.value, grabber);
        grabbers.TryAdd("id:" + (ulong)grabber.part.id, grabber);
    }

    private static async Task<string?> Exchange(Process worker, string snapshot)
    {
        await worker.StandardInput.WriteLineAsync(snapshot).ConfigureAwait(false);
        await worker.StandardInput.FlushAsync().ConfigureAwait(false);
        return await worker.StandardOutput.ReadLineAsync().ConfigureAwait(false);
    }

    private Dictionary<string, StepperDrive> FindSteppers()
    {
        var result = new Dictionary<string, StepperDrive>(StringComparer.Ordinal);
        var sameProject = PythonCircuitsMod.Motors.Values
            .Where(drive => drive.Project == part.project.Pointer && drive.Simulation == Simulation)
            .ToArray();
        foreach (var drive in sameProject)
            result[drive.Id] = drive;
        foreach (var group in sameProject.GroupBy(drive => drive.Name))
        {
            if (group.Count() == 1)
                result.TryAdd(group.Key, group.First());
        }
        return result;
    }

    private void Apply(WorkerReply reply, Dictionary<string, StepperDrive> drives)
    {
        var changedReceivers = new HashSet<int>();
        foreach (var watch in reply.Watch ?? Enumerable.Empty<ButtonAddress>())
        {
            if (inputs.ContainsKey(watch))
                continue;
            var endpoint = Resolve(watch);
            if (endpoint is null)
                continue;
            int channelId = endpoint.Channel.id;
            if (!receivers.TryGetValue(channelId, out var receiver))
            {
                receiver = sim.gameObject.AddComponent<HubReceiver>();
                receiver.Setup(hub, channelId);
                hub.AddReceiver(part, channelId, receiver);
                receivers.Add(channelId, receiver);
            }
            inputs.Add(watch, new Input(endpoint, receiver));
            changedReceivers.Add(channelId);
        }
        foreach (var channelId in changedReceivers)
        {
            RegisterSignals(receivers[channelId], inputs.Values
                .Where(input => (int)input.Endpoint.Channel.id == channelId)
                .Select(input => input.Endpoint.Signal).ToArray());
        }
        if (changedReceivers.Count > 0)
            hub.SetupInputs();
        foreach (var value in reply.Buttons ?? Enumerable.Empty<ButtonValue>())
        {
            var address = new ButtonAddress(value.Channel, value.Signal);
            if (value.Down)
                held[address] = true;
            else
            {
                held.Remove(address);
                pulses.Remove(address);
            }
        }
        foreach (var pulse in reply.Pulses ?? Enumerable.Empty<ButtonAddress>())
            pulses[pulse] = 2;
        foreach (var command in reply.Motors ?? Enumerable.Empty<MotorCommand>())
        {
            if (drives.TryGetValue(command.Part, out var drive))
                drive.Apply(command);
        }
    }

    private static unsafe void RegisterSignals(HubReceiver receiver, Signal[] watched)
    {
        // The generated params wrapper references a struct array of a boxed
        // IL2CPP type, which prevents CoreCLR from compiling the wrapper.
        RuntimeHelpers.RunClassConstructor(typeof(HubReceiver).TypeHandle);
        var method = HarmonyLib.AccessTools.Field(typeof(HubReceiver),
            "NativeMethodInfoPtr_RegisterKeys_Public_Void_Il2CppReferenceArray_1_Signal_0");
        var pointer = (IntPtr)(method?.GetValue(null) ?? IntPtr.Zero);
        if (pointer == IntPtr.Zero)
            throw new MissingMethodException("Could not locate Geareo's HubReceiver.RegisterKeys.");
        var signals = new Il2CppReferenceArray<Signal>(watched);
        var arguments = stackalloc void*[1];
        arguments[0] = (void*)signals.Pointer;
        var exception = IntPtr.Zero;
        IL2CPP.il2cpp_runtime_invoke(pointer, receiver.Pointer, arguments, ref exception);
        GC.KeepAlive(signals);
        Il2CppException.RaiseExceptionIfNecessary(exception);
    }

    private Endpoint? Resolve(ButtonAddress button)
    {
        if (endpoints.TryGetValue(button, out var cached))
            return cached;
        var partHub = part.project.hub;
        Channel? channel = null;
        if (int.TryParse(button.Channel, out int id))
            channel = partHub.GetChannel(id);
        else
        {
            for (int i = 0; i < partHub.channels.Count; i++)
            {
                var candidate = partHub.channels[i];
                if (string.Equals(candidate.name.value, button.Channel, StringComparison.OrdinalIgnoreCase))
                {
                    channel = candidate;
                    break;
                }
            }
        }
        if (channel is null || string.IsNullOrWhiteSpace(button.Signal))
            return null;

        Signal signal;
        if (button.Signal.StartsWith("key:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse<SignalKey>(button.Signal[4..], true, out var key) ||
                !Enum.IsDefined(typeof(SignalKey), key) || key == SignalKey.None)
                return null;
            signal = Signal.FromSignalKey(key);
        }
        else
        {
            signal = Signal.FromMessage(button.Signal);
        }
        return endpoints[button] = new Endpoint(channel, signal);
    }

    private void Fail(string reason)
    {
        PythonCircuitsMod.Logger.LogWarning($"Python circuit {part.name.value} stopped. {reason}");
        Dispose();
    }

    public void Dispose()
    {
        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally
            {
                process.Dispose();
                process = null;
            }
        }
        foreach (var (channel, receiver) in receivers)
        {
            if (hub && hub.receivers.TryGetValue(channel, out var registered))
                registered.Remove(receiver);
            if (hub && hub.projectByReceivers.TryGetValue(part.project, out var projectReceivers))
                projectReceivers.Remove(receiver);
            if (receiver)
                UnityEngine.Object.Destroy(receiver);
        }
        receivers.Clear();
        inputs.Clear();
        held.Clear();
        pulses.Clear();
    }
}
