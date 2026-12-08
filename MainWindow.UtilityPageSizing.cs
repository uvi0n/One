using System.Windows;

namespace DynamicIsland;

public partial class MainWindow
{
    // Match the fixed expanded header, page gap and bottom inset in TargetSize.
    private const double UtilityPageChrome = 66;

    internal static double UtilityPageHeight(double workAreaDip, double scale, double safeInsetDip) =>
        Math.Max(32, Math.Floor((workAreaDip - safeInsetDip) / scale) - UtilityPageChrome);

    private double VisibleUtilityPageHeight()
    {
        double available = _edgeArea.IsEmpty || _edgeArea.Height <= 0
            ? SystemParameters.WorkArea.Height
            : _edgeArea.Height;
        // The panel grows inward from its anchor. Leave room for the positioning margin,
        // taskbar gap and brief morph overshoot, not just for the settled content.
        double inset = IslandTopMargin + 24 + (_editMode && (_inBar || _edge == Edge.Bottom) ? EditLift : 0);
        return UtilityPageHeight(available, UiScale, inset);
    }
}
