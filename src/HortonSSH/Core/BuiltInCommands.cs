using HortonSSH.Models;

namespace HortonSSH.Services;

/// <summary>
/// The starter commands. Title and description come from the language files (Def_*),
/// and follow the UI language as long as the user has not edited them.
/// </summary>
public static class BuiltInCommands
{
    static readonly (string Key, string Group, string Command)[] Defs =
    {
        ("Disk", "Linux", "df -h"),
        ("Failed", "Linux", "systemctl --failed"),
        ("Errors", "Linux", "journalctl -p err -b --no-pager | tail -50"),
        ("Ports", "Linux", "ss -tulpn"),
        ("Updates", "Linux", "apt list --upgradable"),
        ("Repl", "Samba AD", "samba-tool drs showrepl"),
        ("DbCheck", "Samba AD", "samba-tool dbcheck --cross-ncs"),
        ("Fsmo", "Samba AD", "samba-tool fsmo show"),
    };

    public static List<CommandEntry> Create() => Defs.Select(d => new CommandEntry
    {
        Group = d.Group,
        Command = d.Command,
        Title = Loc.T($"Def_{d.Key}_T"),
        Description = Loc.T($"Def_{d.Key}_D")
    }).ToList();

    /// <summary>Switches untouched built-in commands to the current language. True if anything changed.</summary>
    public static bool Relocalize(List<CommandEntry> list)
    {
        bool changed = false;
        foreach (var c in list)
        {
            foreach (var d in Defs)
            {
                if (c.Command != d.Command || c.Group != d.Group) continue;
                bool untouched = Loc.Languages.Any(l =>
                    c.Title == Loc.TIn(l.Code, $"Def_{d.Key}_T") &&
                    c.Description == Loc.TIn(l.Code, $"Def_{d.Key}_D"));
                if (!untouched) continue;

                var title = Loc.T($"Def_{d.Key}_T");
                var desc = Loc.T($"Def_{d.Key}_D");
                if (c.Title != title || c.Description != desc)
                {
                    c.Title = title;
                    c.Description = desc;
                    changed = true;
                }
            }
        }
        return changed;
    }
}
