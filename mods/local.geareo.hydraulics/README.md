# Hydraulics 0.3.1

Enable Hydraulics in Geareo Mod Loader 1.2.0 and restart Geareo 0.12.0. Open the droplet tab. There is one hydraulic piston. All controls come from your circuit.

## First motion test

1. Place an oil pump. Connect its outlet to the base end of the hydraulic piston with an oil pipe. Snap the end of the pipe against the surface and secure the joint with glue. Leave the rod free to slide.
2. Connect another oil pipe from the rod end of the barrel to a return tank. Use the fixed barrel near the rod, clear of the moving shaft. Ports in the lower half of the barrel feed the base chamber. Ports above the midpoint feed the rod chamber.
3. Start simulation. A pump setting of 6 should extend the rod. Swap supply and return to retract it. Use an oil gauge to check each line. A connected tank sits at 1.
4. An unconnected piston chamber vents to ambient pressure. A capped pipe or closed valve traps oil. A pipe end open to the air loses pressure and sprays amber droplets. If the piston stalls, look for a trapped return, a loose pipe, two connections on the same half, or a rod glued to its own barrel. Steam and oil circuits are isolated.

## Flow valves

Use the Flow valve in the Hydraulics tab with an oil pipe at each end. Valve settings apply when you start simulation.

- With signal control off, set **Opening %** to 100 for fully open or 0 for shut. This sets the handle angle. A handle parallel to the pipe opens the valve, and turning it across the pipe closes it. A moving handle can change the opening during simulation.
- With signal control on, bind a signal on the appropriate channel. A positive signal opens the valve proportionally. Invert makes it normally open. For keyboard control, enable keyboard input on the channel and keep Geareo focused.
- Opening sets the available flow area. Actual piston speed also depends on the pump, load and other restrictions. For a quick check, watch a piston with a free return path. Oil trapped beyond a closed valve can keep a gauge pressurized.

## Build your own directional controls

Use four flow valves for independent control of a double-acting cylinder. Branch the pump line to two supply valves. Connect one to each chamber. Add a return valve from each chamber to the tank.

| Motion | Pump to base | Pump to rod | Base to tank | Rod to tank |
| --- | --- | --- | --- | --- |
| Extend | Open | Closed | Closed | Open |
| Hold | Closed | Closed | Closed | Closed |
| Retract | Closed | Open | Open | Closed |

Assign your own signals to the valves. Open opposite pairs together. Closing all four traps oil on both sides. Avoid opening supply and return on the same side together. On a moving linkage, use hoses across pivots and hinge both cylinder mounts.

The pump inspector sets pressure, delivery and optional signal control. Stopping delivery leaves pressure in the circuit. The reducer limits downstream pressure in its forward direction.

## Compatibility and model

The three preset cylinders from 0.2.0 now behave like ordinary externally plumbed hydraulic pistons. Their old keyboard settings are ignored. Add your own plumbing to make those builds move.

The solver conserves oil between connected chambers. It uses a bulk modulus of 60 in game units, substepped flow with viscous loss, changing chamber sizes, a small passage volume, piston damping and cavitation. The pump and return tank use ideal reservoirs. Pressure applied to Geareo is capped at 16 for stability. Spray is visual. The model omits temperature, finite tank inventory and individual fluid particle collisions.

Hydraulic identity lives in part metadata. Some native labels may still refer to Steam. Multiplayer is untested.

## Development

From this folder with the .NET 8 SDK, .NET 6 targeting pack, and installed loader:

```powershell
dotnet build source/Hydraulics.csproj -c Release -p:BepInExRoot="C:\Program Files (x86)\Steam\steamapps\common\Geareo\BepInEx"
dotnet run --project tests
```

Package Hydraulics.dll from source/bin/Release/net6.0 with source/mod.json, cover.png and this guide at the archive root. Update the SHA-256 in the catalog whenever the ZIP changes.

