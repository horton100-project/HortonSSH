using System.Text.RegularExpressions;
using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// Variables in pinned commands.
///   {host} {port} {user} {name} {date} {time}  – filled from the tab the command goes to
///   {?Label} or {?Label=default}               – asked when the command is used
///   {{host}}                                   – a literal "{host}" (escape)
/// Anything else in braces (awk '{print $1}', ${HOME}, find -exec {} \;) is left alone.
/// </summary>
public static class CommandVars
{
    const string Names = "host|port|user|name|date|time";

    static readonly Regex Var = new(
        @"\{\{(?<lit>(?:" + Names + @")|\?[^{}]*)\}\}" +          // {{host}} -> {host}
        @"|\{\?(?<ask>[^{}=]+?)\s*(?:=(?<def>[^{}]*))?\}" +       // {?Label=default}
        @"|\{(?<b>" + Names + @")\}",                             // {host}
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The questions in a command, in order, each label once.</summary>
    public static List<(string Label, string Default)> Prompts(string command)
    {
        var list = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (Match m in Var.Matches(command))
        {
            if (!m.Groups["ask"].Success) continue;
            var label = m.Groups["ask"].Value.Trim();
            if (label.Length > 0 && seen.Add(label)) list.Add((label, m.Groups["def"].Value));
        }
        return list;
    }

    public static bool HasVariables(string command) => Var.IsMatch(command);

    /// <summary>Fills in the variables for one session. Unknown answers become empty.</summary>
    public static string Expand(string command, SessionEntry? s, IReadOnlyDictionary<string, string> answers)
    {
        var now = DateTime.Now;
        return Var.Replace(command, m =>
        {
            if (m.Groups["lit"].Success) return "{" + m.Groups["lit"].Value + "}";
            if (m.Groups["ask"].Success)
                return answers.TryGetValue(m.Groups["ask"].Value.Trim(), out var a) ? a : "";
            if (s == null) return m.Value;
            return m.Groups["b"].Value.ToLowerInvariant() switch
            {
                "host" => s.IsSerial ? s.ComPort : s.Host,
                "port" => s.IsSerial ? s.BaudRate.ToString() : s.Port.ToString(),
                "user" => s.User,
                "name" => s.Name,
                "date" => now.ToString("yyyy-MM-dd"),
                "time" => now.ToString("HH:mm:ss"),
                _ => m.Value
            };
        });
    }
}
