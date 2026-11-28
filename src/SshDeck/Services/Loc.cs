using System.Globalization;
using System.Windows;

namespace SshDeck.Services;

/// <summary>
/// Localization. Each language is one XAML ResourceDictionary in /Lang (en.xaml, hu.xaml, ...).
/// To add a language: copy Lang/en.xaml to Lang/xx.xaml, translate the values, add it to Languages.
/// UI uses {DynamicResource Key}, so switching language updates the open window immediately.
/// </summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"),
        ("hu", "Magyar"),
    };

    public static string Current { get; private set; } = "en";

    static ResourceDictionary? _active;
    static ResourceDictionary? _english;

    public static string DefaultLanguage()
    {
        var sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Any(l => l.Code == sys) ? sys : "en";
    }

    public static void Apply(string code)
    {
        if (!Languages.Any(l => l.Code == code)) code = "en";
        var dict = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Lang/{code}.xaml") };
        var merged = Application.Current.Resources.MergedDictionaries;

        // English stays loaded underneath as fallback for keys a translation is missing.
        if (_english == null)
        {
            _english = new ResourceDictionary { Source = new Uri("pack://application:,,,/Lang/en.xaml") };
            merged.Add(_english);
        }

        if (_active != null) merged.Remove(_active);
        if (code != "en") { merged.Add(dict); _active = dict; }
        else _active = null;

        Current = code;
    }

    static readonly Dictionary<string, ResourceDictionary> _byLang = new();

    /// <summary>A string from a specific language file (not the active one). Null if missing.</summary>
    public static string? TIn(string code, string key)
    {
        if (!_byLang.TryGetValue(code, out var d))
        {
            d = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Lang/{code}.xaml") };
            _byLang[code] = d;
        }
        return d.Contains(key) ? d[key] as string : null;
    }

    /// <summary>Translated string for code-behind. Placeholders {0},{1} via string.Format.</summary>
    public static string T(string key, params object[] args)
    {
        var s = Application.Current.TryFindResource(key) as string ?? key;
        return args.Length > 0 ? string.Format(s, args) : s;
    }
}
