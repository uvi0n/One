namespace DynamicIsland.Views;

/// <summary>One opt-in building session per monitor; coordinates and mass are supplied by the floor simulation.</summary>
internal sealed class WindowSnowBuilders
{
    private static readonly double[] BallMass = [30, 21, 13];
    private readonly List<double> _completed = [];
    private readonly List<(double X, double Mass)> _receipts = [];
    private double _mass;

    internal bool Active { get; private set; }
    internal int Stage { get; private set; }
    internal double Progress => Active ? _mass / BallMass[Stage] : 0;
    internal double? AnchorX { get; private set; }
    internal IReadOnlyList<double> Completed => _completed;

    internal bool Begin()
    {
        if (Active || _completed.Count >= 6) return false;
        Active = true;
        Stage = 0;
        AnchorX = null;
        _mass = 0;
        return true;
    }

    /// <summary>Gather actual snow only while moving. The supplier must debit at most the requested mass.</summary>
    internal bool Move(double cursorX, double distance, Func<double, double, double> takeSnow)
    {
        if (!Active || !double.IsFinite(cursorX) || !double.IsFinite(distance) || distance < 1) return false;
        double request = Math.Min(BallMass[Stage] - _mass, Math.Min(distance, 30) * .5);
        if (request <= 0) return false;
        double actual = takeSnow(cursorX, request);
        if (!double.IsFinite(actual) || actual <= 0) return false;
        actual = Math.Min(actual, request);
        _mass += actual;
        _receipts.Add((cursorX, actual));
        return true;
    }

    internal bool Place(double cursorX)
    {
        if (!Active || !double.IsFinite(cursorX) || _mass < BallMass[Stage] - 1e-6) return false;
        if (AnchorX is double anchor)
        {
            if (Math.Abs(cursorX - anchor) > 32) return false;
        }
        else
        {
            if (_completed.Any(x => Math.Abs(x - cursorX) < 44)) return false;
            AnchorX = cursorX;
        }

        _mass = 0;
        if (++Stage == BallMass.Length)
        {
            _completed.Add(AnchorX!.Value);
            Reset();
        }
        return true;
    }

    internal void Cancel(Action<double, double>? refund = null)
    {
        var receipts = refund != null ? _receipts.ToArray() : [];
        Reset();
        foreach (var (x, mass) in receipts) refund!(x, mass);
    }

    internal void Clear(Action<double, double>? refund = null)
    {
        Cancel(refund);
        _completed.Clear();
    }

    private void Reset()
    {
        Active = false;
        Stage = 0;
        AnchorX = null;
        _mass = 0;
        _receipts.Clear();
    }
}
