namespace Hydraulics;

internal static class ValveLaw
{
    public static double Command(float value, bool inverted)
    {
        double level = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0;
        return inverted ? 1 - level : level;
    }

    public static float Trim(int percent, float previous)
    {
        float t = MathF.Acos(MathF.Sqrt(Math.Clamp(percent, 0, 100) * .01f)) / MathF.PI;
        return previous > .5f ? 1 - t : t;
    }

    // One full trim range is a half turn. Both ends are parallel to the
    // pipe. Seat the valve fully around 90 degrees to avoid numeric leakage.
    public static double Position(float degrees, float trim)
    {
        if (!float.IsFinite(degrees)) degrees = 180 * trim;
        if (!float.IsFinite(degrees)) return 0;
        double alignment = Math.Abs(Math.Cos(degrees * Math.PI / 180));
        return alignment < .01 ? 0 : alignment * alignment;
    }
}
