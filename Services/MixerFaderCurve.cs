namespace DynamicIsland.Services;

internal static class MixerFaderCurve
{
    internal const int MaxPercent = 1600;
    internal const double UnityTrack = .58;
    private static readonly double UpperLog = Math.Log(MaxPercent / 100.0);

    internal static double ToTrack(double value, double maximum)
    {
        value = Math.Clamp(value, 0, maximum);
        if (maximum <= 100) return value / maximum;
        return value <= 100 ? UnityTrack * value / 100 :
            UnityTrack + (1 - UnityTrack) * Math.Log(value / 100) / UpperLog;
    }

    internal static int FromPointer(double position, double width, double maximum, ref bool held)
    {
        position = Math.Clamp(position, 0, 1);
        held = Math.Abs(position - ToTrack(100, maximum)) * width <= (held ? 5 : 3);
        if (held) return 100;
        if (maximum <= 100) return (int)Math.Round(position * maximum);
        return (int)Math.Round(position <= UnityTrack ? position * 100 / UnityTrack :
            100 * Math.Exp(UpperLog * (position - UnityTrack) / (1 - UnityTrack)));
    }
}
