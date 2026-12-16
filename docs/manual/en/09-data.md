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

### Another place

*Tools → Data folder location…*: the data folder can be put in any folder, e.g. a synced (OneDrive) or network folder.

- The move happens at the **next start** (the program restarts for it): the data is copied, and stays in the old place as a safety copy.
- If the new place already holds Horton SSH data (e.g. from another computer), you choose: use that data, or replace it with the current data.
- The same menu goes back to the default place.
- If the chosen folder cannot be reached once (e.g. the network drive is not connected), the program tells you at start and uses the default place until then.
- Passwords do not move: they stay in the computer's password store.

### Portable mode

If there is a folder named **`HortonSSH-data`** next to the program, it is used as the data folder – so the program can run from e.g. a USB stick with its own data. *Data folder location* cannot be changed then. Saved passwords still go into the password store of the computer in use, so on another computer they are asked again.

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
