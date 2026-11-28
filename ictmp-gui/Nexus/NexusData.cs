using System;

namespace IcTmp.Gui.Nexus;

/// <summary>Immutable-ish snapshot the widget hands to <see cref="NexusDisplay"/> each poll tick.
/// Build a NEW instance each time (don't mutate a shared one) so the render thread reads it safely.</summary>
internal sealed class NexusData
{
    public double? CpuLoad, GpuLoad, RamLoad, CpuTemp, GpuTemp;
    public FanRow[] Fans = Array.Empty<FanRow>();
    public string[] Profiles = Array.Empty<string>();
    public string ActiveProfile = "";
    public bool Boost;
    public bool Fahrenheit;
}

internal readonly record struct FanRow(string Name, double Pct, double? Rpm);
