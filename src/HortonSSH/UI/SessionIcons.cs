using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Icons a session can have (what kind of machine it is), drawn as simple 24×24 shapes so they take
/// the text color of the theme. Shown in the session list, on the session cards and in the editor.
/// </summary>
public static class SessionIcons
{
    /// <summary>Key (saved in sessions.json), shape. The label is the "Icon_&lt;key&gt;" text.</summary>
    public static readonly (string Key, string Path)[] All =
    {
        ("server", "M3,4 H21 V10 H3 Z M3,13 H21 V19 H3 Z"),
        ("linux", "M4,6 L10,12 L4,18 L5.5,19.5 L13,12 L5.5,4.5 Z M12,18 H20 V20 H12 Z"),
        ("windows", "M3,3 H11 V11 H3 Z M13,3 H21 V11 H13 Z M3,13 H11 V21 H3 Z M13,13 H21 V21 H13 Z"),
        ("hypervisor", "M2,15 H22 V21 H2 Z M3,8 H11 V13 H3 Z M13,8 H21 V13 H13 Z M8,2 H16 V6 H8 Z"),
        ("ai", "M7,7 H17 V17 H7 Z M9,2 H11 V6 H9 Z M13,2 H15 V6 H13 Z M9,18 H11 V22 H9 Z M13,18 H15 V22 H13 Z M2,9 H6 V11 H2 Z M2,13 H6 V15 H2 Z M18,9 H22 V11 H18 Z M18,13 H22 V15 H18 Z"),
        ("database", "M4,5 C4,1.5 20,1.5 20,5 V19 C20,22.5 4,22.5 4,19 Z"),
        ("storage", "M4,3 H20 V8 H4 Z M4,10 H20 V15 H4 Z M4,17 H20 V22 H4 Z"),
        ("router", "M2,13 H22 V19 H2 Z M5,4 H7 V13 H5 Z M17,4 H19 V13 H17 Z"),
        ("switch", "M2,8 H22 V16 H2 Z M5,17 H7 V20 H5 Z M17,17 H19 V20 H17 Z"),
        ("firewall", "M2,4 H11 V8 H2 Z M13,4 H22 V8 H13 Z M2,10 H6 V14 H2 Z M8,10 H16 V14 H8 Z M18,10 H22 V14 H18 Z M2,16 H11 V20 H2 Z M13,16 H22 V20 H13 Z"),
        ("cloud", "M6,19 H18 A4,4 0 0 0 18,11 A6,6 0 0 0 6.5,9.5 A4.5,4.5 0 0 0 6,19 Z"),
        ("container", "M3,7 L12,3 L21,7 V17 L12,21 L3,17 Z"),
        ("desktop", "M3,4 H21 V16 H3 Z M9,18 H15 V20 H9 Z"),
        ("iot", "M12,3 A9,9 0 1 0 12.01,3 Z"),
        ("serial", "M9,2 H11 V7 H9 Z M13,2 H15 V7 H13 Z M7,7 H17 V13 A5,5 0 0 1 7,13 Z M11,17 H13 V22 H11 Z"),
    };

    static readonly Dictionary<string, Geometry> Cache = new();

    public static Geometry? Shape(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (Cache.TryGetValue(key, out var g)) return g;
        var path = All.FirstOrDefault(i => i.Key == key).Path;
        if (path == null) return null;
        g = Avalonia.Media.Geometry.Parse(path);
        Cache[key] = g;
        return g;
    }

    /// <summary>The session's icon (or null when it has none), the size given.</summary>
    public static Control? Of(SessionEntry s, double size) => Make(s.Icon, size);

    public static Control? Make(string? key, double size) =>
        Shape(key) is { } g
            ? new PathIcon { Data = g, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center }
            : null;
}
