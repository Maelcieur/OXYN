using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

public class NetworkInfoServiceTests
{
    [Fact]
    public void Stats_JitterAndLoss()
    {
        var (jitter, loss) = NetworkInfoService.Stats(new double?[] { 10, 14, null, 12, 12 });
        Assert.Equal(20, loss);
        Assert.Equal((4 + 2 + 0) / 3.0, jitter!.Value, 3); // 10 -> 14 -> 12 -> 12 (perte ignorée)
    }

    [Fact]
    public void Stats_EmptyOrAllLost()
    {
        Assert.Equal((null, 0), NetworkInfoService.Stats(Array.Empty<double?>()));
        var (jitter, loss) = NetworkInfoService.Stats(new double?[] { null, null });
        Assert.Null(jitter);
        Assert.Equal(100, loss);
    }

    [Theory]
    [InlineData(1_000_000_000L, "1 Gb/s")]
    [InlineData(2_500_000_000L, "2,5 Gb/s")]
    [InlineData(866_000_000L, "866 Mb/s")]
    [InlineData(0L, "")]
    public void FormatSpeed(long bits, string expected) => Assert.Equal(expected, NetworkInfoService.FormatSpeed(bits));
}
