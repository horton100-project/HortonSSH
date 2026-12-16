# 6. VNC remote desktop

Horton SSH has a built-in VNC viewer: the remote desktop opens in its own tab, nothing else to install. It works with TightVNC, UltraVNC, TigerVNC, RealVNC and other VNC servers (the picture is drawn by the open-source noVNC).

## New VNC session

*+ New session* → type: **VNC**.

| Field | Meaning |
| --- | --- |
| Address, port | The VNC server; 5900 by default (TigerVNC display `:2` = 5902). |
| User | Only if the server asks (RealVNC system login, Mac). |
| Password | The VNC password; can be saved in the system password store. |
| SSH connection | A saved SSH session **to the same computer**: the file panel goes through it, and if ticked, VNC itself too. |
| Send VNC through this SSH connection | Encrypted tunnel. The address is then given **as seen from the SSH server** – if the VNC server runs on the same computer, `localhost`. |
| Drop folder | Files dragged onto the picture go here (e.g. `/C:/Users/name/Desktop`). Empty: the program finds the remote desktop itself. |
| Picture | Local network (best picture), Balanced, Slow link (VPN, mobile), Custom (JPEG quality and compression sliders). |
| View only (when opened) | No clicking or typing when connected. |
| Remote resolution to fit | The server (if it can) sets its resolution to the tab's size. |
| No clipboard | The clipboard goes neither way. |
| Shared session | Viewers already connected stay connected. |

## The toolbar

Icon buttons at the top of the tab; when the tab is narrow only the icons show (the tooltip always names them):

| Button | What for |
| --- | --- |
| Ctrl+Alt+Del | Sends it to the remote computer (e.g. to log in). |
| Scale | The picture fits the tab, or original size with scrolling. |
| Resolution | Remote resolution to fit the tab (if the server can). |
| Picture | A menu with the four settings; the choice is remembered for the session. |
| View only | Can be switched on and off while connected. |
| Files | The file panel (see below). |
| Send clipboard | Sends your clipboard's text to the remote computer. |
| Screenshot | Saves the remote picture as PNG. |
| Full screen | Only the remote desktop fills the screen; press again to go back. |

**Clipboard:** what you copy on the remote computer comes to your clipboard – but only while the VNC tab is in front and the program window is active, so the remote computer cannot quietly change what you paste elsewhere.

## Files

Files go to the remote computer and back in two ways:

| Server | How | Needs |
| --- | --- | --- |
| TightVNC 2.x (Windows) | The VNC server's own file transfer | Only the VNC port; file transfer allowed in the server's settings |
| UltraVNC (Windows) | The VNC server's own file transfer | Only the VNC port; file transfer allowed, a logged-in user, screen not locked |
| Anything (Linux too) | SFTP | The SSH connection set in the session |

The program finds out by itself which one runs on the other side. If an SSH connection is set, SFTP is always used.

- **Drag and drop:** files and folders dragged from the file manager onto the VNC picture go to the remote **desktop**. A blue frame shows you can drop; the file panel opens and shows the progress (can be cancelled).
- Which desktop: if there is one real user on the computer, theirs (a desktop moved into OneDrive is found too; with UltraVNC the server tells it). If it is not clear, the program asks once and remembers it for the session (changeable in the *Drop folder* field).
- **File panel:** browse, upload, download, new folder, rename, delete – like with SFTP ([Files](05-files.md)).

## Encryption

The VNC protocol is **not encrypted by default**: without an SSH tunnel the picture, every key typed (passwords on the remote computer too) and the files sent go over the network unencrypted, and the VNC password can be guessed from a recorded login. This is true for every VNC program, not only Horton SSH.

- The program **warns once per session** (again if the address changes), and an orange line on top of the file panel shows the unencrypted file transfer.
- Safe: SSH connection + tunnel, or a trusted network / VPN.
- No warning for this computer itself (`localhost`).

## Reconnecting, debugging

- If the connection drops, the program tries again by itself (when *Reconnect automatically* is on for the session), also while the server is restarting. The **Reconnect** button tries at once.
- For debugging: *Tools → VNC debug log (vnc-debug.log)*. When on, it writes what happens while connecting to `vnc-debug.log` (no passwords, no screen content); every start begins a new log.

Server side settings: [Server setup tips](11-servers.md). Common problems: [Troubleshooting](12-troubleshooting.md#vnc).
