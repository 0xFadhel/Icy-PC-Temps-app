using IcTmp;
using Xunit;

namespace IcTmp.Tests;

public class CurveEngineTests
{
    private static List<CurvePoint> Curve() => new()
    {
        new CurvePoint { Temp = 30, Percent = 20 },
        new CurvePoint { Temp = 60, Percent = 50 },
        new CurvePoint { Temp = 90, Percent = 100 },
    };

    [Fact]
    public void BelowFirstPoint_HoldsFirstPercent()
        => Assert.Equal(20d, CurveEngine.Interpolate(Curve(), 10), 6);

    [Fact]
    public void AboveLastPoint_HoldsLastPercent()
        => Assert.Equal(100d, CurveEngine.Interpolate(Curve(), 120), 6);

    [Fact]
    public void BetweenPoints_LinearlyInterpolates()
        => Assert.Equal(35d, CurveEngine.Interpolate(Curve(), 45), 6); // halfway 30->60 => 20->50

    [Fact]
    public void ExactPoint_ReturnsThatPercent()
        => Assert.Equal(50d, CurveEngine.Interpolate(Curve(), 60), 6);

    [Fact]
    public void EmptyCurve_ReturnsZero()
        => Assert.Equal(0d, CurveEngine.Interpolate(new List<CurvePoint>(), 50), 6);

    [Fact]
    public void UnsortedCurve_IsSortedFirst()
    {
        var c = new List<CurvePoint>
        {
            new CurvePoint { Temp = 90, Percent = 100 },
            new CurvePoint { Temp = 30, Percent = 20 },
        };
        Assert.Equal(60d, CurveEngine.Interpolate(c, 60), 6); // halfway of 30->90 => 20->100
    }

    [Fact]
    public void Monotonic_NeverExceedsEndpoints()
    {
        var curve = Curve();
        for (double t = 0; t <= 120; t += 3)
        {
            double p = CurveEngine.Interpolate(curve, t);
            Assert.InRange(p, 20d, 100d);
        }
    }
}
