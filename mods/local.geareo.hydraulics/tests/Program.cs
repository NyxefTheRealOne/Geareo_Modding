using Hydraulics;
static void Check(string name, bool ok)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
var a = new Cell(.8);
var b = new Cell(.02);
a.Feed(6, .18, .01);
Check("finite delivery", a.Pressure > 1 && a.Pressure < 6);
a.Feed(6, .18, 2);
Check("pressure cutoff", Math.Abs(a.Pressure - 6) < 1e-10);
double total = a.Oil + b.Oil;
Cell.Flow(a, b, 0, 1);
Check("shut valve", b.Pressure == 1);
Cell.Flow(b, a, .2, 1, true);
Check("check valve", b.Pressure == 1);
Cell.Flow(a, b, .2, 1, true, 3);
Check("reducer", Math.Abs(b.Pressure - 3) < 1e-10);
Cell.Flow(a, b, .2, 1);
Check("equalization", Math.Abs(a.Pressure - b.Pressure) < 1e-10);
for (int i = 0; i < 20000; i++)
{
    b.Volume = .02 + .018 * Math.Sin(.01 * i);
    Cell.Flow(a, b, .2, .001);
}
Check("moving cylinder conserves oil", Math.Abs(a.Oil + b.Oil - total) < 1e-10);
b.Volume = .05;
Check("cavitation floor", b.Pressure == .05);
b.Volume = b.Oil * .99;
Check("compression", b.Pressure > 1);
b.Drain(1, 1);
Check("outlet", Math.Abs(b.Pressure - 1) < 1e-10);



// Reversible circuit built from independent valves. The free rod responds
// only to the pressure difference. Time step matches Geareo's 300 Hz step.
static (double travel, double leak) RunCircuit(int mode)
{
    var pump = new Cell(.785);
    var tank = new Cell(.785);
    var line = new Cell(.0245);
    var cap = new Cell(.076);
    var rod = new Cell(.076);
    double travel = 0, leak = 0;
    for (int tick = 0; tick < 450; tick++)
    {
        cap.Volume = .076 + travel;
        rod.Volume = .076 - travel;
        for (int sub = 0; sub < 10; sub++)
        {
            const double dt = 1.0 / 3000;
            pump.Feed(6, .18, dt);
            tank.Oil = tank.Volume;
            Cell.Flow(pump, line, .75, dt);
            if (mode == 3)
            {
                double before = line.Oil;
                line.Drain(.75, dt);
                leak += before - line.Oil;
            }
            if (mode == 1 || mode == 2)
            {
                Cell.Flow(line, mode == 1 ? cap : rod, .75, dt);
                Cell.Flow(mode == 1 ? rod : cap, tank, .75, dt);
            }
        }
        travel = Math.Clamp(travel + (cap.Pressure - rod.Pressure) * .00008, -.064, .064);
    }
    return (travel, leak);
}
Check("closed valves hold", RunCircuit(0) == (0, 0));
Check("supply and return extend", RunCircuit(1).travel > .06);
Check("reversed paths retract", RunCircuit(2).travel < -.06);
Check("open end spills", RunCircuit(3).leak > .1);
var sealedLine = new Cell(.0245);
sealedLine.Feed(6, 1, 1);
double charge = sealedLine.Oil;
sealedLine.Drain(0, 1);
Check("capped end retains oil", charge == sealedLine.Oil);

// Valve opening should follow user input on every tick, in both directions.
Check("manual inline opens", ValveLaw.Position(0, 0) == 1 && ValveLaw.Position(180, 1) == 1);
Check("manual perpendicular seals", ValveLaw.Position(90, .5f) == 0);
Check("manual half flow area", Math.Abs(ValveLaw.Position(45, 0) - .5) < 1e-8);
Check("invalid hinge fallback", ValveLaw.Position(float.NaN, 0) == 1 && ValveLaw.Position(float.NaN, .5f) == 0);
Check("signal activation", ValveLaw.Command(0, false) == 0 && ValveLaw.Command(1, false) == 1);
Check("inverted signal", ValveLaw.Command(0, true) == 1 && ValveLaw.Command(1, true) == 0);
Check("proportional opening", ValveLaw.Command(.25f, true) == .75);
var supply = new Cell(.3);
var work = new Cell(.04);
supply.Feed(6, 1, 1);
foreach (float level in new[] { 0f, 1f, 0f, 1f })
{
    work.Oil = work.Volume;
    Cell.Flow(supply, work, .75 * ValveLaw.Command(level, false), .01);
    Check("valve flow at input " + level, (work.Pressure > 1) == (level > 0));
}
foreach (var previous in new[] { .2f, .8f })
    for (int percent = 0; percent <= 100; percent++)
    {
        float trim = ValveLaw.Trim(percent, previous);
        if (Math.Abs(ValveLaw.Position(float.NaN, trim) * 100 - percent) > .001)
            throw new Exception("Valve opening slider failed at " + percent);
    }
Console.WriteLine("PASS 202 manual slider positions");
