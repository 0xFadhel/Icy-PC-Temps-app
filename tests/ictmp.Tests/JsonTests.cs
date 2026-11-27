using System.Text.Json;
using IcTmp;
using Xunit;

namespace IcTmp.Tests;

public class JsonTests
{
    [Fact]
    public void Profile_RoundTripsViaSourceGen()
    {
        var p = new Profile
        {
            Name = "Test",
            UpdateIntervalMs = 1500,
            Controls =
            {
                new FanRule
                {
                    Fan = "nct/0/control/1", Label = "Fan", Mode = "curve", Source = "CPU Package",
                    MinPercent = 28, MaxPercent = 95, HysteresisC = 3,
                    Curve = { new CurvePoint { Temp = 40, Percent = 30 }, new CurvePoint { Temp = 80, Percent = 100 } },
                },
            },
        };

        string json = JsonSerializer.Serialize(p, IcTmpJson.Default.Profile);
        var back = JsonSerializer.Deserialize(json, IcTmpJson.Default.Profile)!;

        Assert.Equal("Test", back.Name);
        Assert.Single(back.Controls);
        Assert.Equal("curve", back.Controls[0].Mode);
        Assert.Equal(28, back.Controls[0].MinPercent);
        Assert.Equal(2, back.Controls[0].Curve.Count);
        Assert.Equal(80, back.Controls[0].Curve[1].Temp);
    }

    [Fact]
    public void AppConfig_PersistsAllSettings()
    {
        var c = new AppConfig
        {
            ActiveProfile = "Balanced", PollMs = 1000, Fahrenheit = true, AlwaysOnTop = false,
            AlarmEnabled = true, CpuAlarmC = 85, GpuAlarmC = 80, AutoRamp = false,
        };

        string json = JsonSerializer.Serialize(c, IcTmpJson.Default.AppConfig);
        var back = JsonSerializer.Deserialize(json, IcTmpJson.Default.AppConfig)!;

        Assert.Equal("Balanced", back.ActiveProfile);
        Assert.Equal(1000, back.PollMs);
        Assert.True(back.Fahrenheit);
        Assert.False(back.AlwaysOnTop);
        Assert.Equal(85, back.CpuAlarmC);
        Assert.Equal(80, back.GpuAlarmC);
        Assert.False(back.AutoRamp);
    }
}
