namespace DynamicIsland.Services;

public static class IslandTransition
{
    public const int DefaultMs = 360, MaxMs = 700;
    public static int Duration(int requested, bool fast, bool reduced) =>
        reduced ? 0 : (int)Math.Round(Math.Clamp(requested, 0, MaxMs) * (fast ? .78 : 1));
    public static double Frequency(int ms) => 5.2 / Math.Max(.10, ms / 1000.0);
}
