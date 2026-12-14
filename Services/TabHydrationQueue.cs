using System.Windows.Threading;

namespace DynamicIsland.Services;

/// <summary>One UI timer; a burst of tab changes only initializes the final selection.</summary>
internal sealed class TabHydrationQueue
{
    private readonly DispatcherTimer _timer;
    public TabHydrationQueue(Dispatcher dispatcher, Action hydrate)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(70)
        };
        _timer.Tick += (_, _) => { _timer.Stop(); hydrate(); };
    }
    public void Restart() { _timer.Stop(); _timer.Start(); }
    public void Cancel() => _timer.Stop();
}