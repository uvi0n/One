using DynamicIsland.Views;
using Xunit;

namespace DynamicIsland.Tests;

public class KaraokePreparedTimingTests
{
    [Theory]
    [InlineData("")]
    [InlineData("One, two; three... four — five")]
    [InlineData("Лето — пауза, снова")]
    [InlineData("こんにちは、世界！")]
    [InlineData("repeat repeat repeat")]
    public void PreparedTimingMatchesOriginalAndHoldsAtMarks(string line)
    {
        var weights = KaraokeTiming.Weights(line);
        var ends = KaraokeTiming.CumulativeWeights(weights);
        var total = ends.Length == 0 ? 0 : ends[^1];
        var progress = Enumerable.Range(-20, 1041).Select(i => i / 1000.0);
        if (total > 0) progress = progress.Concat(ends.Select(w => w / total));
        foreach (var p in progress)
        {
            double expected = KaraokeTiming.CharAt(weights, p);
            double result = KaraokeTiming.CharAtPrepared(weights, ends, p);
            Assert.InRange(Math.Abs(expected - result), 0, 1e-8);
        }
    }
}
