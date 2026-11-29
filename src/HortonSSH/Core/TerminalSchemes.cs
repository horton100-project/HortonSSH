namespace HortonSSH.Services;

/// <summary>Color schemes of the terminal (xterm.js theme objects).</summary>
public static class TerminalSchemes
{
    public sealed record Scheme(string Id, string Name, bool Dark, Dictionary<string, string> Colors)
    {
        public string Background => Colors["background"];
        public string Foreground => Colors["foreground"];
    }

    static Dictionary<string, string> Pal(string bg, string fg, string cursor, string selection, params string[] ansi16)
    {
        string[] names =
        {
            "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white",
            "brightBlack", "brightRed", "brightGreen", "brightYellow", "brightBlue", "brightMagenta", "brightCyan", "brightWhite"
        };
        var d = new Dictionary<string, string>
        {
            ["background"] = bg, ["foreground"] = fg, ["cursor"] = cursor, ["cursorAccent"] = bg, ["selectionBackground"] = selection
        };
        for (int i = 0; i < 16 && i < ansi16.Length; i++) d[names[i]] = ansi16[i];
        return d;
    }

    public const string Auto = "auto";

    public static readonly Scheme[] All =
    {
        new("vscode-dark", "VS Code Dark", true, Pal("#1e1e1e", "#d4d4d4", "#d4d4d4", "#264f78",
            "#000000", "#cd3131", "#0dbc79", "#e5e510", "#2472c8", "#bc3fbc", "#11a8cd", "#e5e5e5",
            "#666666", "#f14c4c", "#23d18b", "#f5f543", "#3b8eea", "#d670d6", "#29b8db", "#e5e5e5")),
        new("vscode-light", "VS Code Light", false, Pal("#ffffff", "#1e1e1e", "#1e1e1e", "#add6ff",
            "#000000", "#cd3131", "#107c10", "#949800", "#0451a5", "#bc05bc", "#0598bc", "#555555",
            "#666666", "#cd3131", "#14ce14", "#b5ba00", "#0451a5", "#bc05bc", "#0598bc", "#a5a5a5")),
        new("campbell", "Windows Terminal (Campbell)", true, Pal("#0c0c0c", "#cccccc", "#ffffff", "#3a5a8a",
            "#0c0c0c", "#c50f1f", "#13a10e", "#c19c00", "#0037da", "#881798", "#3a96dd", "#cccccc",
            "#767676", "#e74856", "#16c60c", "#f9f1a5", "#3b78ff", "#b4009e", "#61d6d6", "#f2f2f2")),
        new("putty", "PuTTY", true, Pal("#000000", "#bbbbbb", "#00ff00", "#555555",
            "#000000", "#bb0000", "#00bb00", "#bbbb00", "#0000bb", "#bb00bb", "#00bbbb", "#bbbbbb",
            "#555555", "#ff5555", "#55ff55", "#ffff55", "#5555ff", "#ff55ff", "#55ffff", "#ffffff")),
        new("solarized-dark", "Solarized Dark", true, Pal("#002b36", "#839496", "#93a1a1", "#073642",
            "#073642", "#dc322f", "#859900", "#b58900", "#268bd2", "#d33682", "#2aa198", "#eee8d5",
            "#586e75", "#cb4b16", "#586e75", "#657b83", "#839496", "#6c71c4", "#93a1a1", "#fdf6e3")),
        new("solarized-light", "Solarized Light", false, Pal("#fdf6e3", "#657b83", "#586e75", "#eee8d5",
            "#073642", "#dc322f", "#859900", "#b58900", "#268bd2", "#d33682", "#2aa198", "#eee8d5",
            "#002b36", "#cb4b16", "#586e75", "#657b83", "#839496", "#6c71c4", "#93a1a1", "#fdf6e3")),
        new("dracula", "Dracula", true, Pal("#282a36", "#f8f8f2", "#f8f8f2", "#44475a",
            "#21222c", "#ff5555", "#50fa7b", "#f1fa8c", "#bd93f9", "#ff79c6", "#8be9fd", "#f8f8f2",
            "#6272a4", "#ff6e6e", "#69ff94", "#ffffa5", "#d6acff", "#ff92df", "#a4ffff", "#ffffff")),
        new("one-dark", "One Dark", true, Pal("#282c34", "#abb2bf", "#528bff", "#3e4451",
            "#282c34", "#e06c75", "#98c379", "#e5c07b", "#61afef", "#c678dd", "#56b6c2", "#dcdfe4",
            "#5a6374", "#e06c75", "#98c379", "#e5c07b", "#61afef", "#c678dd", "#56b6c2", "#ffffff")),
        new("nord", "Nord", true, Pal("#2e3440", "#d8dee9", "#d8dee9", "#434c5e",
            "#3b4252", "#bf616a", "#a3be8c", "#ebcb8b", "#81a1c1", "#b48ead", "#88c0d0", "#e5e9f0",
            "#4c566a", "#bf616a", "#a3be8c", "#ebcb8b", "#81a1c1", "#b48ead", "#8fbcbb", "#eceff4")),
        new("gruvbox-dark", "Gruvbox Dark", true, Pal("#282828", "#ebdbb2", "#ebdbb2", "#504945",
            "#282828", "#cc241d", "#98971a", "#d79921", "#458588", "#b16286", "#689d6a", "#a89984",
            "#928374", "#fb4934", "#b8bb26", "#fabd2f", "#83a598", "#d3869b", "#8ec07c", "#ebdbb2")),
    };

    /// <summary>The scheme in use: "auto" follows the app's light/dark mode.</summary>
    public static Scheme Effective()
    {
        var id = AppData.Settings.TerminalScheme;
        if (string.IsNullOrEmpty(id) || id == Auto) id = AppTheme.IsDark ? "vscode-dark" : "vscode-light";
        return All.FirstOrDefault(s => s.Id == id) ?? All[0];
    }

    /// <summary>"#1e1e1e" -> (0x1e, 0x1e, 0x1e)</summary>
    public static (byte R, byte G, byte B) Rgb(string hex)
    {
        hex = hex.TrimStart('#');
        return (Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }
}
