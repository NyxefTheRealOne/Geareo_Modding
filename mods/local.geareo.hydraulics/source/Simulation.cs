using GRP;
using GRP.PNU;
using HarmonyLib;
using Rhizomatic.ImUI;
using Links = Il2CppSystem.Collections.Generic.List<GRP.PNU.AirLink>;

namespace Hydraulics;

[HarmonyPatch]
internal static class Simulation
{
    static readonly Dictionary<IntPtr, Network> scenes = new();
    static string Tag(Part p) => p?.metadata?[Mod.Key]?.ToString();

    [HarmonyPrefix, HarmonyPatch(typeof(BoilerPart), "OnExpositorUI")]
    static bool Panel(BoilerPart __instance, ImUIBuilder __0)
    {
        var b = __instance;
        var tag = Tag(b);
        if (tag != "pump" && tag != "tank") return true;
        var opts = Array.Empty<ViewParam>();
        var ui = __0;
        ui.Title(tag == "pump" ? "Oil pump" : "Return tank", opts);
        if (tag == "pump")
        {
            b.pressure.SetValue(ui.Slider("Pressure", b.pressure.value, 1f, 10f, opts));
            b.heat.SetValue(ui.Slider("Delivery", b.heat.value, .05f, 4f, opts));
            b.useHeat.SetValue(ui.Toggle("Signal control", b.useHeat.value, opts));
            if (b.useHeat.value)
            {
                b.signal.SetValue(SignalExt.SignalField(ui, b.context, b.signal.value, opts));
                b.inverted.SetValue(ui.Toggle("Invert", b.inverted.value, opts));
            }
        }
        else ui.Label("Return pressure   1", opts);
        b.radius.SetValue(ui.Slider("Radius", b.radius.value, .125f, 2f, opts));
        b.height.SetValue(ui.Slider("Height", b.height.value, .125f, 4f, opts));
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ValvePart), "OnExpositorUI")]
    static void ValvePanel(ValvePart __instance, ImUIBuilder __0)
    {
        var p = __instance;
        if (Tag(p) != "valve") return;
        var options = Array.Empty<ViewParam>();
        if (p.useSignal.value)
        {
            __0.Label(p.inverted.value ? "Signal closes valve" : "Signal opens valve", options);
            return;
        }
        // Expose the same handle position as a flow percentage. Do not write
        // rounded values back unless the player actually moves the slider.
        float trim = p.trimPosition.value;
        int before = (int)Math.Round(100 * ValveLaw.Position(float.NaN, trim));
        int after = __0.Slider("Opening %", before, 0, 100, options);
        if (before != after) p.trimPosition.SetValue(ValveLaw.Trim(after, trim));
    }

    // Never patch PartSim._PostBodiesReady. Its shared implementation breaks
    // UnityEvent method resolution in Geareo 0.12. Track live lists instead.
    internal static void Track(ProjectSim sim)
    {
        if (sim.pneumatic == null) return;
        var id = sim.pneumatic.Pointer;
        if (!scenes.ContainsKey(id)) scenes[id] = new Network(sim);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(PneumaticScene), "Clear")]
    static void Clear(PneumaticScene __instance)
    {
        if (scenes.Remove(__instance.Pointer, out var net)) net.spray.Dispose();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(BoilerPartSim), "SimPhysicsUpdate")]
    static bool SkipHeat(BoilerPartSim __instance) =>
        scenes.Count == 0 || !scenes.TryGetValue(__instance.pneumaticHandle.scene.Pointer, out var net)
        || !net.nodes.ContainsKey(__instance.chamber.Pointer);

    // Keep Geareo's geometry and joint forces. Let the gas solver see only gas links.
    [HarmonyPrefix, HarmonyPatch(typeof(PneumaticScene), "Tick")]
    static void Step(PneumaticScene __instance, float __0)
    {
        if (!scenes.TryGetValue(__instance.Pointer, out var net)) return;
        try
        {
            net.Sync(__instance);
            if (net.nodes.Count == 0) return;
            var all = __instance.links;
            if (net.dirty || net.version != all._version || net.source != all.Pointer) net.Build(all);
            net.Tick(__0);
            net.saved = all;
            __instance.links = net.gas;
        }
        catch (Exception ex)
        {
            Clear(__instance);
            Mod.Log.LogError(ex);
        }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(PneumaticScene), "Tick")]
    static void Restore(PneumaticScene __instance)
    {
        if (scenes.TryGetValue(__instance.Pointer, out var net) && net.saved != null)
        {
            __instance.links = net.saved;
            net.saved = null;
        }
    }

    sealed class Node : Cell
    {
        public readonly AirChamber chamber;
        public readonly BoilerPartSim pump;
        public readonly bool tank;
        public readonly PipePartSim pipe;
        public readonly ValvePartSim valve;
        public double line;
        public bool unconnected;
        public double target, delivery;
        public Node(AirChamber c, PartSim owner, string tag) : base(c.volume)
        {
            chamber = c;
            tank = tag == "tank";
            if (tag == "valve") valve = owner.TryCast<ValvePartSim>();
            if (tag == "pipe") pipe = owner.TryCast<PipePartSim>();
            if (tag == "pump") pump = owner.TryCast<BoilerPartSim>();
        }
        public void Read()
        {
            Volume = Math.Max(1e-7, chamber.volume) + line;
            if (pump == null) return;
            var p = pump.part;
            target = Math.Clamp(p.pressure.value, 1, 10);
            bool on = !p.useHeat.value || (pump.receiver != null && pump.receiver.Get(p.signal.value) != p.inverted.value);
            delivery = on ? .18 * Math.Clamp(p.heat.value, .05f, 4f) : 0;
        }
    }

    sealed class Edge
    {
        public AirLink link;
        public Node a, b;
        public bool check;
        public double k, limit;
        public double? portArea;
        public OilValve valve;
        double spill, credit;

        public void SprayIfOpen(Spray spray, float dt)
        {
            if (spill <= 0) return;
            double flow = spill / dt;
            spill = 0;
            var pipe = a.pipe;
            if (pipe == null) return;
            var port = pipe.startLink?.Pointer == link.Pointer ? pipe.startParticle :
                pipe.endLink?.Pointer == link.Pointer ? pipe.endParticle : null;
            if (port == null) return;
            credit += dt * Math.Min(60, 95 * Math.Sqrt(flow));
            int drops = (int)credit;
            credit -= drops;
            if (drops > 0) spray.Emit(port, pipe.startLink?.Pointer == link.Pointer, (float)flow, drops);
        }
        public void Move(double dt)
        {
            if (b == null)
            {
                double before = a.Oil;
                a.Drain(k, dt);
                spill += before - a.Oil;
            }
            else Cell.Flow(a, b, k, dt, check, limit);
        }
    }

    sealed class Network
    {
        readonly ProjectSim project;
        public readonly Spray spray = new();
        readonly Dictionary<IntPtr, double> ports = new();
        int lastParts = -1, lastChambers = -1;
        public Network(ProjectSim project) => this.project = project;
        public Dictionary<IntPtr, Node> nodes = new();

        public void Sync(PneumaticScene scene)
        {
            var parts = project.parts;
            if (parts._version == lastParts && scene.chambers._version == lastChambers) return;
            var old = nodes;
            nodes = new();
            ports.Clear();
            if (scene.chambers.Count != 0)
                foreach (var owner in parts)
                {
                    var tag = Tag(owner.part);
                    if (tag == null) continue;
                    var h = owner.TryCast<IHasPneumatic>()?.pneumaticHandle;
                    if (h?.scene?.Pointer != scene.Pointer) continue;
                    foreach (var ch in h.chambers)
                        nodes[ch.Pointer] = old.TryGetValue(ch.Pointer, out var keep) ? keep : new Node(ch, owner, tag);
                    if (owner.TryCast<PistonPartSim>() is { } ram &&
                        nodes.TryGetValue(ram.chamberBottom.Pointer, out var bottom) &&
                        nodes.TryGetValue(ram.chamberTop.Pointer, out var top))
                    {
                        // Steam side ports follow the head and can bridge both chambers.
                        // Oil ports stay on the end selected by the builder.
                        foreach (var port in ram.links)
                        {
                            if (port.link == null) continue;
                            ports[port.link.Pointer] = (port.position > 0) == port.isTop ? port.size * port.size : 0;
                        }
                        if (bottom.line == 0)
                        {
                            // Trapped volume in the two internal passages.
                            bottom.line = top.line = .08 * (bottom.Volume + top.Volume);
                            bottom.Oil += bottom.line;
                            top.Oil += top.line;
                        }
                        var j = ram.joint;
                        if (j != null)
                        {
                            // Implicit damping on the native sliding axis suppresses
                            // pressure chatter with light rods. Scale with bore area.
                            var d = j.yDrive;
                            float bore = ram.part.radius.value;
                            d.positionDamper = Math.Max(d.positionDamper, Math.Clamp(430f * bore * bore / .0625f, 90, 12000));
                            d.maximumForce = float.MaxValue;
                            j.yDrive = d;

                        }
                    }
                }
            lastChambers = scene.chambers._version;
            lastParts = parts._version;
            dirty = true;
        }
        public Links gas = new(), saved;
        public bool dirty = true;
        public int version;
        public IntPtr source;
        readonly List<Edge> edges = new();
        public void Build(Links all)
        {
            gas.Clear();
            edges.Clear();
            foreach (var n in nodes.Values) n.unconnected = n.line > 0;
            foreach (var l in all)
            {
                AirChamber a, b = null;
                bool check = false;
                double limit = double.PositiveInfinity;
                if (l.TryCast<AirLinkSimple>() is { } s) { a = s.a; b = s.b; }
                else if (l.TryCast<AirLinkAtmosphere>() is { } t) a = t.chamber;
                else if (l.TryCast<AirLinkRegulator>() is { } r) { a = r.a; b = r.b; check = true; limit = r.pressure; }
                else if (l.TryCast<AirLinkCheck>() is { } c) { a = c.a; b = c.b; check = true; }
                else { gas.Add(l); continue; }
                nodes.TryGetValue(a.Pointer, out var left);
                nodes.TryGetValue(b?.Pointer ?? IntPtr.Zero, out var right);
                if (left == null && right == null) gas.Add(l);
                // Mixed steam/oil ports are sealed.
                else
                {
                    bool fixedPort = ports.TryGetValue(l.Pointer, out double area);
                    if (fixedPort && area == 0) continue;
                    if (left != null) left.unconnected = false;
                    if (right != null) right.unconnected = false;
                    if (left != null && (b == null || right != null))
                    {
                        var v = left.valve;
                        var control = v != null && v.airLink?.Pointer == l.Pointer ? new OilValve(v) : null;
                        edges.Add(new Edge { valve = control, link = l, a = left, b = right, check = check, limit = limit, portArea = fixedPort ? area : null });
                    }
                }
            }
            source = all.Pointer;
            version = all._version;
            dirty = false;
        }

        public void Tick(float dt)
        {
            if (dt <= 0 || !float.IsFinite(dt)) return;
            foreach (var n in nodes.Values) n.Read();
            foreach (var e in edges) e.k = 12 * Math.Max(0, e.valve?.Area() ?? e.portArea ?? e.link.conductance);
            int steps = Math.Clamp((int)Math.Ceiling(dt * 3000), 4, 64);
            double h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                foreach (var n in nodes.Values)
                {
                    if (n.tank || n.unconnected) n.Oil = n.Volume;
                    if (n.pump != null)
                    {
                        // Built-in relief bypass returns excess oil under back-drive.
                        n.Oil = Math.Min(n.Oil, n.At(n.target));
                        if (n.delivery > 0) n.Feed(n.target, n.delivery, h);
                    }
                }
                // Alternating sweeps reduce bias at tees.
                if ((i & 1) == 0) foreach (var e in edges) e.Move(h);
                else for (int j = edges.Count - 1; j >= 0; j--) edges[j].Move(h);
            }
            foreach (var e in edges) if (e.b == null) e.SprayIfOpen(spray, dt);
            foreach (var n in nodes.Values)
                n.chamber.air = (float)(n.chamber.volume * (n.tank || n.unconnected ? 1 : Math.Min(16, n.Pressure)));
        }
    }
}




