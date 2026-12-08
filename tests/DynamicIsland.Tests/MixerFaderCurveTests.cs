using System.Runtime.ExceptionServices;
using System.Windows;
using DynamicIsland.Services;
using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class MixerFaderCurveTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(500)]
    [InlineData(1600)]
    public void ExtendedScaleRoundTrips(int percent)
    {
        bool held = false;
        Assert.Equal(percent, MixerFaderCurve.FromPointer(
            MixerFaderCurve.ToTrack(percent, 1600), 200, 1600, ref held));
    }

    [Fact]
    public void JellySliderSendsValuesDuringDragAndSnapsOnlyNearUnity()
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var slider = new JellySlider { Maximum = 1600, UseMixerScale = true };
                slider.Measure(new Size(220, 24));
                slider.Arrange(new Rect(0, 0, 220, 24));
                var reported = new List<int>();
                slider.ValueChanged += (_, e) => { if (slider.IsDragging) reported.Add((int)e.NewValue); };
                var unity = 10 + 200 * MixerFaderCurve.UnityTrack;
                slider.TestPress(unity - 2);
                slider.TestDrag(unity + 4);
                Assert.Equal(100d, slider.Value);
                slider.TestDrag(unity + 9);
                Assert.True(slider.Value > 100);
                slider.TestDrag(210);
                Assert.Equal(1600, reported.Last());
                Assert.Equal(100, reported.First());
                slider.TestRelease();
                Assert.Equal(1600d, slider.Value);
                Assert.False(slider.IsDragging);
            }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(10)));
        error?.Throw();
    }
}
