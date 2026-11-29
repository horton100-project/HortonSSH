using System.Globalization;
using System.Xml.Linq;
using Avalonia;

namespace HortonSSH.Services;

/// <summary>
/// Localization. The language files are the same as in the Windows (WPF) version (Lang/*.xml,
/// embedded): every x:Key → text. The active texts are put into Application.Resources, so
/// {DynamicResource Key} in the windows changes immediately when the language is switched.
/// To add a language: copy Lang/en.xml to Lang/xx.xml, translate it, add it to Languages.
/// </summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"),
        ("hu", "Magyar"),
    };

    public static string Current { get; private set; } = "en";

    /// <summary>Raised after the language was switched.</summary>
    public static event Action? Changed;

    static readonly Dictionary<string, Dictionary<string, string>> Files = new();
    static Dictionary<string, string> _active = new();

    public static string DefaultLanguage()
    {
        var sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Any(l => l.Code == sys) ? sys : "en";
    }

    static Dictionary<string, string> Load(string code)
    {
        if (Files.TryGetValue(code, out var d)) return d;
        d = new Dictionary<string, string>();
        using var s = typeof(Loc).Assembly.GetManifestResourceStream($"HortonSSH.Lang.{code}.xml");
        if (s != null)
        {
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
            var doc = XDocument.Load(s, LoadOptions.PreserveWhitespace);
            foreach (var el in doc.Root!.Elements())
                if (el.Attribute(x + "Key")?.Value is { } key) d[key] = el.Value;
        }
        Files[code] = d;
        return d;
    }

    public static void Apply(string code)
    {
        if (!Languages.Any(l => l.Code == code)) code = "en";
        var en = Load("en");
        var tr = Load(code);
        // English underneath as fallback for keys a translation is missing.
        _active = new Dictionary<string, string>(en);
        foreach (var (k, v) in tr) _active[k] = v;

        var res = Application.Current!.Resources;
        foreach (var (k, v) in _active) res[k] = v;
        Current = code;
        Changed?.Invoke();
    }

    /// <summary>A string from a specific language file (not the active one). Null if missing.</summary>
    public static string? TIn(string code, string key) => Load(code).TryGetValue(key, out var v) ? v : null;

    /// <summary>Translated string for code. Placeholders {0},{1} via string.Format.</summary>
    public static string T(string key, params object[] args)
    {
        var s = _active.TryGetValue(key, out var v) ? v : key;
        return args.Length > 0 ? string.Format(s, args) : s;
    }
}
