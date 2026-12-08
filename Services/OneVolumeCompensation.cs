using System;

namespace DynamicIsland.Services
{
    internal static class OneVolumeCompensation
    {
        internal static double Target(int sourcePercent,int gainPercent) =>
            Math.Max(0,Math.Min(100,sourcePercent))*Math.Max(0,Math.Min(1600,gainPercent))/100.0;

        internal static int Gain(int sourcePercent,double target) =>
            sourcePercent <= 0 ? 0 : (int)Math.Round(Math.Min(1600,Math.Max(0,target)*100/Math.Min(100,sourcePercent)));
    }
}
