using System.Windows;

namespace DynamicIsland.Views;

/// <summary>Pixels local to one monitor; input is a front-to-back snapshot of ordinary application windows.</summary>
internal sealed class WindowSnowField
{
    internal readonly record struct Window(nint Id, Rect Frame);
    internal readonly record struct Mark(double X, double Y, double Width, double Height, bool Settled);
    private sealed class Bank
    {
        public Rect Frame;
        public readonly Dictionary<int, double> Snow = [];
        public int Direction;
        public bool Vertical;
        public double LastMotion = -10;
    }
    private struct Grain(double x, double y, double vx, double vy, double radius, nint skip = 0)
    {
        public double X = x, Y = y, Vx = vx, Vy = vy, Radius = radius;
        public nint Skip = skip;
    }

    private const int Cell = 16, MaxGrains = 175, MaxMarks = 850;
    private const double MaxDepth = 23;
    private readonly Dictionary<nint, Bank> _banks = [];
    private readonly List<Grain> _grains = [];
    private Window[] _windows = [];
    private readonly Random _random;
    private readonly Rect _screen;
    private readonly double _floor;
    private double _budget;
    private Point? _brush;
    private readonly List<int> _swept = [];
    internal readonly record struct Journey(int Id, double Start, double Duration, double From, double To);
    private double _plowDue, _plowX, _clock;
    private int _plowInterval, _journeyId, _journeySpeed;
    private string? _plowMode;
    private bool _plowArmed = true, _plowing, _plowNow;
    internal Journey? PlowJourney { get; private set; }
    internal double? PlowX => _plowing ? _plowX : null;
    internal double GroundSnowPercent => Math.Min(100.0, _banks[0].Snow.Values.Sum() * 100.0 / (Math.Ceiling(_screen.Width / Cell) * MaxDepth));
    internal static int CleanSpeed(int speed) => Math.Clamp(speed, 40, 220);
    internal static int CleanThreshold(int threshold) => Math.Clamp(threshold, 8, 70);
    internal static string CleanMode(string? mode) => mode is "accumulation" or "manual" ? mode : "timer";
    internal double Floor => _floor;
    internal static int CleanInterval(int seconds) => seconds is 15 or 30 or 60 or 120 or 300 ? seconds : 60;
    internal void PlowNow() => _plowNow = true;
    internal readonly List<Mark> Marks = [];

    internal WindowSnowField(double width, double height, double floor, Random? random = null)
    {
        _screen = new Rect(0, 0, width, height);
        _floor = Math.Clamp(floor, height / 2, height - 2);
        _random = random ?? Random.Shared;
        _banks[0] = new Bank { Frame = new Rect(0, _floor, width, 1) };
    }

    internal void UpdateWindows(IEnumerable<Window> windows, double now)
    {
        var next = windows.Where(w => w.Id != 0 && w.Frame.IntersectsWith(_screen)).Take(48).ToArray();
        if (_windows.AsSpan().SequenceEqual(next)) return;
        _windows = next;
        var seen = _windows.Select(w => w.Id).ToHashSet();
        foreach (var id in _banks.Keys.Where(id => id != 0 && !seen.Contains(id)).ToArray()) _banks.Remove(id);
        foreach (var w in _windows)
        {
            if (!_banks.TryGetValue(w.Id, out var bank))
            {
                _banks[w.Id] = new Bank { Frame = w.Frame };
                continue;
            }

            var before = bank.Frame;
            double dx = w.Frame.X - before.X, dy = w.Frame.Y - before.Y;
            if (Math.Abs(w.Frame.Width - before.Width) > 160 || Math.Abs(w.Frame.Height - before.Height) > 160)
            {
                bank.Snow.Clear(); // a maximization or resize is not a shake
                bank.Direction = 0;
            }
            else if (Math.Max(Math.Abs(dx), Math.Abs(dy)) >= 13)
            {
                bool vertical = Math.Abs(dy) > Math.Abs(dx);
                int direction = Math.Sign(vertical ? dy : dx);
                if (bank.Vertical == vertical && bank.Direction != 0 && bank.Direction != direction && now - bank.LastMotion < .65)
                    Spill(w.Id, bank, w.Frame, dx);
                bank.Direction = direction;
                bank.Vertical = vertical;
                bank.LastMotion = now;
            }
            bank.Frame = w.Frame;
            foreach (var slot in bank.Snow.Keys.Where(slot => slot * Cell >= w.Frame.Width).ToArray())
                bank.Snow.Remove(slot);
        }
    }

    private void Spill(nint id, Bank bank, Rect moved, double dx)
    {
        foreach (var (slot, depth) in bank.Snow)
        {
            double x = Column(moved, slot);
            if (x < 0 || x >= _screen.Right || moved.Top < 0 || !Exposed(id, x, moved.Top)) continue;
            Shed(x, moved.Top - depth * .5, Math.Clamp(dx * 2.4, -170, 170), 28, id, Math.Clamp(depth / 3, 1.5, 6));
        }
        bank.Snow.Clear();
    }

    internal void Step(double dt, bool light, Point? brush, int plowSeconds = 0, string? plowMode = null,
        int speed = 100, int threshold = 20, double? now = null)
    {
        dt = Math.Clamp(dt, 0, .1);
        _clock = now ?? (_clock + dt);
        Sweep(brush);
        AdvancePlow(_clock, plowSeconds, CleanMode(plowMode), CleanSpeed(speed), CleanThreshold(threshold));
        _budget += dt * Math.Clamp(_screen.Width / 46, 16, 49) * (light ? .52 : 1);
        while (_budget >= 1)
        {
            _budget--;
            if (_grains.Count >= (light ? 88 : 148)) continue;
            double r = .9 + _random.NextDouble() * 2.2;
            _grains.Add(new Grain(_random.NextDouble() * _screen.Width, -r, _random.NextDouble() * 36 - 17, 120 + r * 30, r));
        }

        for (int i = _grains.Count - 1; i >= 0; i--)
        {
            var g = _grains[i];
            double y = g.Y;
            g.X += g.Vx * dt;
            g.Y += g.Vy * dt;
            if ((g.Vy < 185 && g.Skip != 0) || g.Vy < 70) g.Vy = Math.Min(190, g.Vy + 220 * dt);
            if (g.X < -10 || g.X > _screen.Right + 10 || g.Y > _floor + 20 ||
                g.Vy > 0 && Land(g.X, y, g.Y, g.Radius, g.Skip))
            {
                _grains.RemoveAt(i);
                continue;
            }
            _grains[i] = g;
        }
        Redraw();
    }

    private bool Land(double x, double oldY, double newY, double radius, nint skip)
    {
        if (x < 0 || x >= _screen.Right) return false;
        nint surface = 0;
        double level = _floor;
        foreach (var w in _windows)
        {
            var f = w.Frame;
            if (w.Id == skip || f.Top < 0 || x < f.Left + 2 || x >= f.Right - 2 ||
                f.Top < oldY || f.Top >= level || f.Top > newY || !Exposed(w.Id, x, f.Top)) continue;
            level = f.Top;
            surface = w.Id;
        }
        if (oldY > level || newY < level) return false;
        if (surface == 0 && _plowing && x >= _plowX - 56 && x <= _plowX + 16) return true;
        var bank = _banks[surface];
        var slot = Math.Max(0, (int)((x - bank.Frame.Left) / Cell));
        Deposit(bank, slot, radius * .9);
        return true;
    }

    private bool Exposed(nint id, double x, double y)
    {
        if (id == 0) return true; // ground is above the work-area edge even if a window spans that edge
        foreach (var w in _windows)
        {
            if (w.Id == id) return true;
            if (w.Frame.Contains(x, y - .5) || w.Frame.Contains(x, y + .5)) return false;
        }
        return true;
    }

    private static double Column(Rect frame, int slot) => frame.Left + (slot + .5) * Cell;

    private static void Deposit(Bank bank, int slot, double mass)
    {
        double Add(int col, double amount)
        {
            if (col < 0 || col * Cell >= bank.Frame.Width) return amount;
            double depth = bank.Snow.GetValueOrDefault(col), accepted = Math.Min(amount, MaxDepth - depth);
            if (accepted > 0) bank.Snow[col] = depth + accepted;
            return amount - accepted;
        }
        // Accumulation spreads towards lower neighbors instead of forming spikes at isolated cells.
        double l = bank.Snow.GetValueOrDefault(slot - 1), r = bank.Snow.GetValueOrDefault(slot + 1);
        int step = l < r ? -1 : 1;
        double center = bank.Snow.GetValueOrDefault(slot);
        double spill = center >= 5 && center > Math.Min(l, r) + 2 ? mass * .33 : 0;
        mass = Add(slot, mass - spill) + Add(slot + step, spill);
        if (mass > 0) mass = Add(slot + step, mass);
        if (mass > 0) Add(slot - step, mass);
    }
    private void Sweep(Point? brush)
    {
        var before = _brush;
        _brush = brush;
        if (before is not { } a || brush is not { } b) return;
        var v = b - a;
        if (v.LengthSquared < 4 || v.LengthSquared > 1200 * 1200) return;
        foreach (var (id, bank) in _banks)
        {
            if (bank.Snow.Count == 0 || Math.Max(a.Y, b.Y) < bank.Frame.Top - 60 || Math.Min(a.Y, b.Y) > bank.Frame.Top + 35) continue;
            _swept.Clear();
            foreach (var (slot, d) in bank.Snow)
            {
                double x = Column(bank.Frame, slot), y = bank.Frame.Top - d / 2;
                if (!Exposed(id, x, bank.Frame.Top)) continue;
                var point = new Point(x, y);
                var t = Math.Clamp(Vector.Multiply(point - a, v) / v.LengthSquared, 0, 1);
                if ((point - (a + v * t)).LengthSquared > 34 * 34) continue;
                _swept.Add(slot);
                double push = Math.Abs(v.X) < 2 ? Math.Sign(x - b.X) * 55 : Math.Clamp(v.X * 5, -290, 290);
                Shed(x, y, push, -110, id, Math.Clamp(d / 3, 1.5, 5));
            }
            foreach (int slot in _swept) bank.Snow.Remove(slot);
        }
    }

    private void AdvancePlow(double now, int seconds, string mode, int speed, int threshold)
    {
        int interval = seconds <= 0 ? 0 : CleanInterval(seconds);
        if (interval != _plowInterval || mode != _plowMode)
        {
            _plowInterval = interval;
            _plowMode = mode;
            _plowDue = now + interval;
            _plowArmed = true;
        }
        if (interval == 0)
        {
            _plowing = false; _plowNow = false; PlowJourney = null;
            return;
        }
        if (!_plowing)
        {
            bool auto = false;
            if (mode == "accumulation")
            {
                double snow = GroundSnowPercent;
                if (snow <= threshold * .55) _plowArmed = true;
                auto = _plowArmed && snow >= threshold;
            }
            else if (mode == "timer") auto = now >= _plowDue;

            if (!_plowNow && !auto) return;
            _plowNow = false;
            _plowing = true;
            _plowArmed = false;
            _plowX = -28;
            double end = _screen.Right + 112;
            double pxPerSecond = Math.Max(160, _screen.Width / 7.5) * speed / 100.0;
            PlowJourney = new(++_journeyId, now, (end - _plowX) / pxPerSecond, _plowX, end);
            _journeySpeed = speed;
        }

        if (PlowJourney is not { } journey) return;
        double previous = _plowX;
        double age = Math.Clamp(now - journey.Start, 0, journey.Duration);
        _plowX = journey.From + (journey.To - journey.From) * age / journey.Duration;
        var ground = _banks[0];
        if (ground.Snow.Count > 0)
        {
            int left = Math.Max(0, (int)Math.Floor((previous - 93) / Cell));
            int right = (int)Math.Ceiling((_plowX + 8) / Cell);
            for (int slot = left; slot <= right; slot++) ground.Snow.Remove(slot);
        }
        if (age < journey.Duration && speed != _journeySpeed)
        {
            _journeySpeed = speed;
            double pxPerSecond = Math.Max(160, _screen.Width / 7.5) * speed / 100.0;
            PlowJourney = new(++_journeyId, now, (journey.To - _plowX) / pxPerSecond, _plowX, journey.To);
        }
        if (age >= journey.Duration)
        {
            _plowing = false;
            PlowJourney = null;
            _plowDue = now + interval;
        }
    }

    internal double TakeFloorSnow(double x, double wanted)
    {
        var ground = _banks[0];
        int column = (int)Math.Clamp(x / Cell, 0, (_screen.Width - 1) / Cell);
        double collected = 0;
        for (int step = 0; step <= 3 && collected < wanted; step++)
        {
            for (int side = -1; side <= 1 && collected < wanted; side += 2)
            {
                int slot = column + side * step;
                if (!ground.Snow.TryGetValue(slot, out var depth)) continue;
                var take = Math.Min(wanted - collected, depth);
                collected += take;
                if (depth - take <= .0001) ground.Snow.Remove(slot); else ground.Snow[slot] = depth - take;
                if (step == 0) break;
            }
        }
        return collected;
    }

    internal void ReturnFloorSnow(double x, double mass) => Deposit(_banks[0], (int)Math.Clamp(x / Cell, 0, (_screen.Width - 1) / Cell), mass);

    internal void Suspend()
    {
        ResetPointer();
        _plowing = false;
        _plowNow = false;
        PlowJourney = null;
        _plowInterval = -1;
    }

    private void Shed(double x, double y, double vx, double vy, nint skip, double radius)
    {
        if (_grains.Count >= MaxGrains) return;
        _grains.Add(new Grain(x, y, vx + _random.NextDouble() * 45 - 22, vy, radius, skip));
        if (radius > 3 && _grains.Count < MaxGrains)
            _grains.Add(new Grain(x + 3, y + 1, vx * .7, vy + 18, radius * .55, skip));
    }

    private void Redraw()
    {
        Marks.Clear();
        foreach (var g in _grains)
            if (g.Y >= -4) Marks.Add(new Mark(g.X - g.Radius, g.Y - g.Radius, 2 * g.Radius, 2 * g.Radius, false));
        MovingMarks = Marks.Count;
        // Front windows first; caps keep extreme desktops from creating thousands of visuals.
        foreach (var w in _windows.Append(new Window(0, _banks[0].Frame)))
        {
            foreach (var (slot, depth) in _banks[w.Id].Snow)
            {
                if (Marks.Count >= MaxMarks) return;
                double x = Column(w.Frame, slot), y = w.Frame.Top;
                if (x < 0 || x >= _screen.Right || y < 0 || !Exposed(w.Id, x, y)) continue;
                double width = Cell + 4, h = Math.Max(2, depth + 2);
                Marks.Add(new Mark(x - width / 2, y - h + 1.5, width, h, true));
            }
        }
    }

    internal int SettledColumns(nint id) => _banks.TryGetValue(id, out var bank) ? bank.Snow.Count : 0;
    internal void ResetPointer() => _brush = null;
    internal int MovingMarks { get; private set; }
    internal int FallingCount => _grains.Count;
}
