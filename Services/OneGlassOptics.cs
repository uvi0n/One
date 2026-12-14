namespace DynamicIsland.Services;

/// <summary>Stable, bounded shader inputs for the existing frosted-glass lens.</summary>
internal static class OneGlassOptics
{
    internal const double RestFringe = -0.8;

    // Add a small colour split at the moving rim, not a colour shift over the whole scene.
    internal static double Fringe(double widthVelocity, double heightVelocity, double xVelocity, double yVelocity, bool reduced)
    {
        if (reduced || !double.IsFinite(widthVelocity) || !double.IsFinite(heightVelocity)
            || !double.IsFinite(xVelocity) || !double.IsFinite(yVelocity)) return RestFringe;
        double speed = Math.Max(Math.Max(Math.Abs(widthVelocity) / 2, Math.Abs(heightVelocity)),
                                Math.Max(Math.Abs(xVelocity), Math.Abs(yVelocity)));
        return Math.Round((RestFringe - Math.Min(1.2, speed / 900)) * 20) / 20;
    }

    internal static (double X, double Y, double Brightness) RimLight(
        double width, double height, double pointerX, double pointerY, bool active)
    {
        if (!active || !(width > 0) || !(height > 0) || !double.IsFinite(width) || !double.IsFinite(height)
            || !double.IsFinite(pointerX) || !double.IsFinite(pointerY)
            || pointerX < 0 || pointerX > width || pointerY < 0 || pointerY > height)
            return (-0.3, -0.95, 0.1);

        double x = 2 * (pointerX / width) - 1, y = 2 * (pointerY / height) - 1;
        double distance = Math.Min(1, Math.Sqrt(x * x + y * y));
        // Blend the usual upper-left light with the pointer direction. Keep it soft at the centre.
        double lx = x - 0.3 * (1 - distance), ly = y - 0.95 * (1 - distance);
        double length = Math.Max(0.7, Math.Sqrt(lx * lx + ly * ly));
        return (Math.Round(lx / length * 40) / 40,
                Math.Round(ly / length * 40) / 40,
                Math.Round((0.13 + 0.07 * distance) * 100) / 100);
    }
}
