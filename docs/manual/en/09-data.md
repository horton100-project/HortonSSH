# 9. Data, backups, moving to another computer

## Data folder

The program keeps its settings in one folder; *Tools → Data folder* opens it.

| System | Location |
| --- | --- |
| Windows | `%APPDATA%\HortonSSH` |
| Linux | `~/.config/HortonSSH` |
| macOS | among the user's application data, `HortonSSH` folder (*Tools → Data folder*) |

| File | Content |
| --- | --- |
| `sessions.json` | Sessions (no passwords – those are in the system password store) |
| `commands.json` | Pinned commands |
| `known_hosts.json` | Accepted host keys |
| `settings.json` | Settings |
| `Backups` | Automatic backups (unless another folder is set) |
| `vnc-debug.log` | Only when the VNC debug log is on |

The program creates these files so that only your own user can read them.

**Logs** (*Log to file*) are in a separate folder, by default inside Documents: `HortonSSH\Logs`. Open it with *Tools → Open log folder*.

## Backup

*Tools → Backup…*

- **Frequency:** after every change (changes within a minute merged), or at most once an hour, day or week.
- **Copies kept:** 7 by default.
- **Folder:** inside the data folder by default; better put it elsewhere (e.g. a cloud-synced folder) so it survives a computer change.
- **Restore:** one click from the list. Before restoring, the program checks the backup and, if it finds risky content (e.g. commands run after login), shows it and asks.

Backups do **not** contain passwords, only sessions, commands, host keys and settings.

## Moving to another computer

1. On the old computer: *Connection → Export…* – to take the passwords too, give the export file a password (encrypted with AES-256).
2. On the new computer: *Connection → Import from file…* – with the file's password.

On the new computer the passwords go into its system password store as well. Without exported passwords, they are asked at the first login.
