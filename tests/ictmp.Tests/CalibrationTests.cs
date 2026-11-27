using IcTmp;
using Xunit;

namespace IcTmp.Tests;

public class CalibrationTests
{
    [Theory]
    [InlineData(24, 28)]   // 24 + 4 margin
    [InlineData(8, 12)]    // 8 + 4
    [InlineData(100, 60)]  // clamped to max 60
    [InlineData(1, 5)]     // 1 + 4 = 5 (min)
    [InlineData(0, 5)]     // clamped to min 5
    public void MinSpinFloor_AddsMarginAndClamps(double lastSpin, double expected)
        => Assert.Equal(expected, Calibration.MinSpinFloor(lastSpin));
}
