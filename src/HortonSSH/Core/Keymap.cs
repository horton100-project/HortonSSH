using Avalonia.Input;

namespace HortonSSH.Services;

/// <summary>
/// The keyboard shortcuts of the program. Each command has a default; the user can change it
/// (Help > Keyboard shortcuts), e.g. when a graphics card tool takes Ctrl+Shift+S for itself.
/// Used by the main window (keys in the app's own controls), the terminal page (keys while the
/// terminal has the focus) and the menus (the gesture shown next to the item).
/// A gesture is "Ctrl+Shift+S" (Ctrl / Shift / Alt + a key); "" = no shortcut.
/// </summary>
public static class Keymap
{
    public sealed record Command(string Id, string Default, string LabelKey);

    /// <summary>The commands that can be bound, in the order the editor shows them.</summary>
    public static readonly Command[] All =
    {
        new("new", "Ctrl+Shift+N", "Km_new"),
        new("quick", "Ctrl+Shift+T", "Km_quick"),
        new("dup", "Ctrl+Shift+D", "Km_dup"),
        new("close", "Ctrl+Shift+W", "Km_close"),
        new("reconnect", "Ctrl+Shift+R", "Km_reconnect"),
        new("nexttab", "Ctrl+Tab", "Km_nexttab"),
        new("prevtab", "Ctrl+Shift+Tab", "Km_prevtab"),
        new("moveleft", "Ctrl+Shift+PageUp", "Km_moveleft"),
        new("moveright", "Ctrl+Shift+PageDown", "Km_moveright"),
        new("split", "Ctrl+Shift+S", "Km_split"),
        new("files", "Ctrl+Shift+E", "Km_files"),
        new("ai", "Ctrl+Shift+A", "Km_ai"),
        new("search", "Ctrl+Shift+F", "Km_search"),
        new("bcast", "Ctrl+Shift+B", "Km_bcast"),
        new("copy", "Ctrl+Shift+C", "Km_copy"),
        new("paste", "Ctrl+Shift+V", "Km_paste"),
    };

    /// <summary>The gesture of a command now (the user's or the default). "" = none.</summary>
    public static string Get(string id) =>
        AppData.Settings.KeyBindings.TryGetValue(id, out var g) ? g : All.FirstOrDefault(c => c.Id == id)?.Default ?? "";

    /// <summary>For menus: the gesture as Avalonia shows it, or null.</summary>
    public static KeyGesture? Gesture(string id)
    {
        if (!TryParse(Get(id), out var mods, out var key)) return null;
        return new KeyGesture(key, mods);
    }

    /// <summary>The command bound to this key press, or null.</summary>
    public static string? Find(KeyModifiers mods, Key key)
    {
        var g = Format(mods, key);
        if (g == null) return null;
        return All.FirstOrDefault(c => string.Equals(Get(c.Id), g, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    /// <summary>For the terminal page: "CS|KeyS" (Ctrl, Shift, Alt + KeyboardEvent.code) -> command.</summary>
    public static Dictionary<string, string> JsMap()
    {
        var map = new Dictionary<string, string>();
        foreach (var c in All)
        {
            if (!TryParse(Get(c.Id), out var mods, out var key) || JsCode(key) is not { } code) continue;
            var id = (mods.HasFlag(KeyModifiers.Control) ? "C" : "") + (mods.HasFlag(KeyModifiers.Shift) ? "S" : "")
                     + (mods.HasFlag(KeyModifiers.Alt) ? "A" : "") + "|" + code;
            map.TryAdd(id, c.Id);
        }
        return map;
    }

    /// <summary>
    /// "Ctrl+Shift+S" from a key press, or null when it cannot be a shortcut: only letters, digits,
    /// F1–F12 and a few navigation keys, and with Ctrl or Alt (F-keys may stand alone).
    /// </summary>
    public static string? Format(KeyModifiers mods, Key key)
    {
        var name = KeyName(key);
        if (name == null) return null;
        bool ctrl = mods.HasFlag(KeyModifiers.Control), shift = mods.HasFlag(KeyModifiers.Shift), alt = mods.HasFlag(KeyModifiers.Alt);
        bool fkey = key is >= Key.F1 and <= Key.F12;
        if (!ctrl && !alt && !fkey) return null;
        return (ctrl ? "Ctrl+" : "") + (shift ? "Shift+" : "") + (alt ? "Alt+" : "") + name;
    }

    public static bool TryParse(string gesture, out KeyModifiers mods, out Key key)
    {
        mods = KeyModifiers.None;
        key = Key.None;
        if (string.IsNullOrWhiteSpace(gesture)) return false;
        var parts = gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (var p in parts[..^1])
        {
            if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) mods |= KeyModifiers.Control;
            else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase)) mods |= KeyModifiers.Shift;
            else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase)) mods |= KeyModifiers.Alt;
            else return false;
        }
        var last = parts[^1];
        if (last.Length == 1 && char.IsDigit(last[0])) key = Key.D0 + (last[0] - '0');
        else if (!Enum.TryParse(last, true, out key)) return false;
        return KeyName(key) != null;
    }

    /// <summary>The name of a key that may be used in a shortcut, or null.</summary>
    static string? KeyName(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.F1 and <= Key.F12 => key.ToString(),
        Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Insert or Key.Delete or Key.Tab or Key.Space => key.ToString(),
        _ => null
    };

    /// <summary>KeyboardEvent.code in the browser for the same key.</summary>
    static string? JsCode(Key key) => key switch
    {
        >= Key.A and <= Key.Z => "Key" + key,
        >= Key.D0 and <= Key.D9 => "Digit" + (int)(key - Key.D0),
        >= Key.F1 and <= Key.F12 => key.ToString(),
        Key.PageUp => "PageUp", Key.PageDown => "PageDown", Key.Home => "Home", Key.End => "End",
        Key.Insert => "Insert", Key.Delete => "Delete", Key.Tab => "Tab", Key.Space => "Space",
        _ => null
    };
}
