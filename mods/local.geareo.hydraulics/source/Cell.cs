namespace Hydraulics;

// Oil is measured at ambient pressure, independently of the gas proxy used by Geareo.
// Effective stiffness includes hose expansion and entrained air, in game units.
internal class Cell
{
    const double Bulk = 60, Vapor = .05;
    public double Oil, Volume;
    public double Pressure => Math.Max(Vapor, 1 + Bulk * (Oil / Volume - 1));
    public Cell(double volume) => Oil = Volume = Math.Max(1e-7, volume);
    public double At(double pressure) => Volume * (1 + (pressure - 1) / Bulk);

    public void Feed(double target, double rate, double dt)
    {
        Oil += Math.Clamp(At(target) - Oil, 0, rate * dt);
    }

    public void Drain(double area, double dt)
    {
        if (Pressure > 1) Oil -= Math.Min(Oil - Volume, dt * area * Math.Sqrt(Pressure - 1));
    }

    // Integrate an orifice with viscous loss. Limit each transfer to equal pressure
    // including the volume needed to refill any cavity on the receiving side.
    public static void Flow(Cell a, Cell b, double k, double dt, bool oneWay = false, double limit = double.PositiveInfinity)
    {
        if (k <= 0 || a == b) return;
        if (a.Pressure < b.Pressure)
        {
            if (oneWay) return;
            (a, b) = (b, a);
        }
        double dp = a.Pressure - b.Pressure;
        if (dp <= 0 || b.Pressure >= limit) return;
        double q = k * dp / Math.Sqrt(dp + .04);
        double balance = (a.Oil * b.Volume - b.Oil * a.Volume) / (a.Volume + b.Volume);
        double transfer = Math.Min(q * dt, Math.Min(balance, b.At(limit) - b.Oil));
        transfer = Math.Min(transfer, a.Oil - a.At(Vapor));
        if (transfer <= 0) return;
        a.Oil -= transfer;
        b.Oil += transfer;
    }
}
