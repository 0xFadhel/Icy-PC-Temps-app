using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IcTmp.Gui.Nexus;

public enum NxWidget { Stat, Text, Image, Button, FanControls, NowPlaying }
public enum NxAction { None, Profile, Boost, MediaPrev, MediaPlayPause, MediaNext, Launch, Url, Hotkey }

/// <summary>One element on a Nexus page. Rect is in 640x48 device pixels. Display widgets (Stat/Text/
/// Image) place freely; interactive ones (Button/FanControls/NowPlaying) are hit by their X-range only
/// (the Nexus has no touch Y axis).</summary>
public sealed class NexusWidget
{
    public NxWidget Type { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 120;
    public double H { get; set; } = 20;

    public string? Source { get; set; }         // Stat: cpu|gpu|ram|net-down|net-up
    public string Style { get; set; } = "bar";  // Stat: bar|arc|value ; Text: static|clock|date
    public string Color { get; set; } = "auto"; // "auto" or #RRGGBB
    public string? Label { get; set; }
    public string? Text { get; set; }            // Text content, or a date/time format
    public bool ShowTemp { get; set; }

    public NxAction Action { get; set; }         // Button only
    public string? ActionArg { get; set; }

    public NexusWidget Clone() => (NexusWidget)MemberwiseClone();
}

public sealed class NexusPage
{
    public string Name { get; set; } = "Page";
    public string Background { get; set; } = "plain";   // plain | cyber | image
    public string? Image { get; set; }                   // file name for Background=image (local, gitignored)
    public List<NexusWidget> Widgets { get; set; } = new();
}

public sealed class NexusLayout
{
    public List<NexusPage> Pages { get; set; } = new();

    public static string FilePath => Path.Combine(IcTmp.ProfileStore.BaseDir, "nexus-layout.json");

    private static string? FindBackdrop()
    {
        foreach (var n in new[] { "nexus-bg.png", "nexus-bg.jpg", "nexus-bg.jpeg" })
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, n))) return n;
        return null;
    }

    public static NexusLayout Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var l = JsonSerializer.Deserialize(File.ReadAllText(FilePath), NexusJson.Default.NexusLayout);
                if (l != null && l.Pages.Count > 0) return l;
            }
        }
        catch { /* fall through to default */ }
        return Default();
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, NexusJson.Default.NexusLayout)); }
        catch { /* best effort */ }
    }

    public NexusLayout DeepClone()
    {
        var c = new NexusLayout();
        foreach (var p in Pages)
        {
            var pc = new NexusPage { Name = p.Name, Background = p.Background, Image = p.Image };
            foreach (var w in p.Widgets) pc.Widgets.Add(w.Clone());
            c.Pages.Add(pc);
        }
        return c;
    }

    /// <summary>The built-in four pages expressed as widgets — the default when no layout file exists, so
    /// current behaviour is just the default (and fully editable).</summary>
    public static NexusLayout Default()
    {
        var stats = new NexusPage { Name = "Stats", Background = "plain" };
        stats.Widgets.Add(new() { Type = NxWidget.Stat, Source = "cpu", Style = "bar", ShowTemp = true, X = 6, Y = 5, W = 284, H = 16 });
        stats.Widgets.Add(new() { Type = NxWidget.Stat, Source = "ram", Style = "bar", X = 6, Y = 27, W = 284, H = 16 });
        stats.Widgets.Add(new() { Type = NxWidget.Stat, Source = "gpu", Style = "bar", ShowTemp = true, X = 330, Y = 5, W = 226, H = 16 });
        stats.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-down", Style = "value", Color = "#50AAFF", X = 330, Y = 25, W = 74, H = 16 });
        stats.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-up", Style = "value", Color = "#FF5F5F", X = 412, Y = 25, W = 74, H = 16 });
        stats.Widgets.Add(new() { Type = NxWidget.Text, Style = "clock", Text = "HH:mm", Color = "#FFFFFF", X = 572, Y = 24, W = 62, H = 18 });

        // Use the user's local backdrop image if present (e.g. their nexus-bg.png), else the coded skyline.
        string? bg = FindBackdrop();
        var gauges = new NexusPage { Name = "Gauges", Background = bg != null ? "image" : "cyber", Image = bg };
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "cpu", Style = "arc", ShowTemp = true, Color = "#00E6FF", X = 65, Y = 5, W = 30, H = 30 });
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "gpu", Style = "arc", ShowTemp = true, Color = "#FF2E97", X = 225, Y = 5, W = 30, H = 30 });
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "ram", Style = "arc", Color = "#A0FF3C", X = 385, Y = 5, W = 30, H = 30 });
        // NET: ↓ number (left) · ↓/↑ arcs (middle) · ↑ number (right)
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-down", Style = "digital", Color = "#00E6FF", X = 460, Y = 15, W = 58, H = 16 });
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-down", Style = "arc", Color = "#00E6FF", X = 520, Y = 13, W = 20, H = 20 });
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-up", Style = "arc", Color = "#FF2E97", X = 546, Y = 13, W = 20, H = 20 });
        gauges.Widgets.Add(new() { Type = NxWidget.Stat, Source = "net-up", Style = "digital", Color = "#FF2E97", X = 570, Y = 15, W = 66, H = 16 });

        var fans = new NexusPage { Name = "Fans", Background = "plain" };
        fans.Widgets.Add(new() { Type = NxWidget.FanControls, X = 0, Y = 0, W = 640, H = 48 });

        var np = new NexusPage { Name = "Now Playing", Background = "plain" };
        np.Widgets.Add(new() { Type = NxWidget.NowPlaying, X = 0, Y = 0, W = 640, H = 48 });

        return new NexusLayout { Pages = { stats, gauges, fans, np } };
    }
}

[JsonSourceGenerationOptions(WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(NexusLayout))]
internal partial class NexusJson : JsonSerializerContext
{
}
