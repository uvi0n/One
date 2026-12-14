using System.Windows.Threading;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class TabHydrationQueueTests
{
    [Fact]
    public void RapidNavigationServesInputFirstAndHydratesOnlyTheFinalTab()
    {
        var seen = new List<int>();
        bool inputFirst = false, cancelled = false;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var d = Dispatcher.CurrentDispatcher;
                int selection = -1;
                var load = new TabHydrationQueue(d, () => seen.Add(selection));
                var abandoned = new TabHydrationQueue(d, () => cancelled = true);
                for (int i = 0; i < 80; i++) { selection = i; load.Restart(); }
                abandoned.Restart(); abandoned.Cancel();
                d.BeginInvoke(() => inputFirst = seen.Count == 0, DispatcherPriority.Input);
                var timeout = new DispatcherTimer(DispatcherPriority.ApplicationIdle, d) { Interval = TimeSpan.FromMilliseconds(350) };
                timeout.Tick += (_, _) => { timeout.Stop(); d.BeginInvokeShutdown(DispatcherPriority.Send); };
                timeout.Start();
                Dispatcher.Run();
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        Assert.Null(error);
        Assert.True(inputFirst);
        Assert.False(cancelled);
        Assert.Equal(new[] { 79 }, seen);
    }
}