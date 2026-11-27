using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanCtl;

/// <summary>A single fan's rule inside a profile.</summary>
public sealed class FanRule
{
    /// <summary>Stable control identifier, e.g. /lpc/nct6798d/0/control/1 (preferred).</summary>
    public string? Fan { get; set; }

    /// <summary>Friendly-name substring fallback used only if Fan is not set or not found.</summary>
    public string? Match { get; set; }

    /// <summary>Free-text label just for humans reading the JSON.</summary>
    public string? Label { get; set; }

    /// <summary>fixed | curve | auto. "auto" releases the header back to BIOS control.</summary>
    public string Mode { get; set; } = "curve";

    /// <summary>Used when Mode == "fixed".</summary>
    public double FixedPercent { get; set; } = 50;

    /// <summary>Temperature sensor identifier OR name substring (e.g. "CPU Package"). Used when Mode == "curve".</summary>
    public string? Source { get; set; }

    /// <summary>Control points for Mode == "curve". Linear interpolation between them.</summary>
    public List<CurvePoint> Curve { get; set; } = new();

    public double MinPercent { get; set; } = 0;
    public double MaxPercent { get; set; } = 100;

    /// <summary>Temperature must fall this many °C below the last used value before the curve steps down (anti-oscillation).</summary>
    public double HysteresisC { get; set; } = 2.0;

    /// <summary>keep | dc | pwm. Drive-mode request (see README for caveats on this board).</summary>
    public string DriveMode { get; set; } = "keep";
}

public sealed class CurvePoint
{
    public double Temp { get; set; }
    public double Percent { get; set; }
}

/// <summary>A named profile: a set of per-fan rules applied together.</summary>
public sealed class Profile
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int UpdateIntervalMs { get; set; } = 2000;
    public List<FanRule> Controls { get; set; } = new();
}

/// <summary>Compile-time (source-generated) JSON for profiles — reflection-free, faster to start,
/// and trim/AOT-safe. Replaces the old runtime JsonSerializerOptions.</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(AppConfig))]
public partial class FanCtlJson : JsonSerializerContext
{
}

/// <summary>Persisted app state (which profile is "active").</summary>
public sealed class AppConfig
{
    public string? ActiveProfile { get; set; }
}
