# 2. Sessions

The **Sessions** panel on the left holds your saved sessions. A session can be SSH, serial console or VNC.

## New session

*Connection → + New session* (Ctrl+Shift+N), or right click in the list. The main fields:

| Field | Meaning |
| --- | --- |
| Type | SSH, Serial or VNC |
| Name, icon, folder | How it shows in the list. A folder is just a name; typing a new name makes a new folder. |
| Address, port | Host name or IP address; 22 for SSH and 5900 for VNC by default. |
| User | The login name for SSH. |
| Login | **Password** or **Private key** (OpenSSH format or PuTTY `.ppk`). With keyboard-interactive / two-factor (2FA) login the program asks whatever the server asks. |
| Notes | Free text; shown when the mouse is over the session. |

More options (jump host, tunnels, proxy, keepalive, automatic reconnect, command after login, logging) are in [Connecting](03-connecting.md).

## Quick connect

Type `user@host:port` in the box at the top and press Enter (*Connection → Quick connect*, Ctrl+Shift+T). No saved session is made; the box remembers the last ones.

## Passwords and key passphrases

When connecting, tick **Remember in: …** in the password window to save the password or the key passphrase. It is kept by the system password store, not in the program's files:

| System | Password store |
| --- | --- |
| Windows | DPAPI (readable only by your own Windows user) |
| Linux | GNOME Keyring / KWallet (Secret Service) |
| macOS | Keychain |

If a Linux desktop has no keyring, nothing is saved and the password is asked at every login. A saved secret can be removed in the session editor (*Forget the saved password / passphrase*).

## Using the list

- **Double click** or **Enter**: connect in a new tab.
- **F2**: edit, **Delete**: delete.
- Right click: connect, favorite, edit, duplicate, delete, new session, collapse / expand folders, sort.
- At the top the **⭐ Favorites** and **🕘 Recent** (last 5) groups.
- The **filter box** filters by name, address or COM port; the type buttons show only SSH, serial or VNC sessions.
- The ⊟ / ⊞ buttons collapse or expand all folders at once. The folders' state is remembered.
- In the Cards layout a green dot shows the connected sessions.

## Your own order, dragging into folders

Sessions and folders can be **dragged**:
- a session dragged above or below another goes there (a blue line shows where);
- dragged **onto a folder** it goes into that folder (the folder is highlighted);
- dragged **below the list**, onto the empty part, it leaves every folder and goes to the end;
- folders can be dragged above / below each other.

Dragging is off in the Favorites and Recent groups and while filtering. **Sort by name** in the right-click menu puts everything (sessions and folders) back in name order.

## Importing

- **OpenSSH `~/.ssh/config`:** *Connection → Import from ~/.ssh/config…* (another file can be chosen). Takes over Host, HostName, User, Port, IdentityFile, ProxyJump and the port forwarding lines.
- **PuTTY (Windows):** *Connection → Import from PuTTY* – sessions, serial settings, tunnels, proxy. Nothing changes in PuTTY.
- **Horton SSH export file:** *Connection → Import from file…*

Imported sessions go into their own folder ("ssh config" / "PuTTY"); the original files are not changed.

## Exporting

*Connection → Export…* saves the sessions and pinned commands to a file, e.g. for another computer or a colleague. Passwords go in only if you want, encrypted with a password you give (AES-256). See [Data, backups, moving](09-data.md).
