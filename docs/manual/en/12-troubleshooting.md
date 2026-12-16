# 12. Troubleshooting

## Starting

**Windows: "unknown publisher" warning.** The program is not yet signed with a Windows certificate: *More info → Run anyway*. The download can be checked with the `.sig` signature and the GitHub provenance ([Install](01-install.md#checking-the-downloaded-file)).

**Windows: empty window or error where the terminal should be.** The Microsoft Edge WebView2 Runtime is missing – install it from Microsoft.

**Linux: does not start, WebKit error.** `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`, Arch: `webkit2gtk-4.1`).

**macOS: "damaged" or cannot be opened.** `xattr -dr com.apple.quarantine ~/HortonSSH`

## SSH

**"Permission denied", or the password is not accepted.**
- Many servers do not allow root to log in with a password: log in with your own user, then `sudo -i`.
- Password login may be off on the server (`PasswordAuthentication no`) – see [OpenSSH](11-servers.md#openssh-ubuntu--debian).
- The server's log tells why: `sudo journalctl -u ssh -n 20 --no-pager`.

**Does not connect, timeout.** Firewall, or wrong address / port. On Windows: `Test-NetConnection <address> -Port 22`.

**"The server's key has changed" warning.** If the server was reinstalled, remove the old key in *Tools → 🔑 Host keys*. If you know of nothing like that, do not connect, and ask the server's owner.

**Old switch / router: "no matching key exchange / cipher".** Tick *Old device* in the session.

**After login the terminal does not scroll to the bottom.** Since 0.5.1 the program refits and scrolls down after login; if it still happens, a tab switch or resizing the window fixes it. Please report on which system it happened.

**A saved password no longer works.** If the saved password is outdated, the program asks again at the next connection. The saved secret can be removed in the session editor.

## Tunnels

**The local port is in use.** Another program (or another tunnel) uses it: choose another local port.

**The tunnel does not work but the terminal does.** Port forwarding may be off on the server (`AllowTcpForwarding no`). The target is given **as seen from the server** ("localhost" is the server itself).

## VNC

**"Connecting…" and nothing happens, or "the connection was refused".**
- Check the address and the port (TigerVNC `:2` = 5902). "Refused" means the computer is reachable but nothing listens on that port.
- Is the server running and listening on the network: on Windows `netstat -ano | findstr LISTENING | findstr ":59"`; TigerVNC with `-localhost yes` is reachable only through a tunnel.
- Details: *Tools → VNC debug log (vnc-debug.log)*, then connect again.

**Black picture (Windows).** An RDP session is running on the computer, or the laptop's lid is closed / the display is off. After RDP: `tscon <number> /dest:console` ([TightVNC](11-servers.md#tightvnc-windows)). With the lid closed the VNC server cannot capture a picture.

**Slow, jerky picture (UltraVNC).** With a locked screen or a closed lid UltraVNC switches to a slow method. Otherwise: *Max CPU* 100, *Poll Full Screen* on, *Capture Alpha-Blending* off; in Horton SSH try the *Slow link* picture setting.

**"Wrong password" with UltraVNC, though it is right.** Running as a service it may read another settings file: set it again in Admin Properties, then `Restart-Service uvnc_service`. Only the first 8 characters count. With MS-Logon on, a Windows user is needed.

**RealVNC: "Unsupported security types".** On the server *Encryption: Prefer on* or *Prefer off*, *Authentication: VNC password* ([RealVNC](11-servers.md#realvnc-server)).

**"This VNC server offers no file transfer".** TigerVNC, RealVNC and Linux servers cannot transfer files: set the SSH connection in the session, then files go over SFTP.

**UltraVNC: "does not allow file transfer".** Admin Properties → *File Transfer → Enable*; a user must be logged in and the screen not locked; remote mouse and keyboard must not be disabled.

**A dropped file went to the wrong folder.** Set the *Drop folder* field when editing the session (empty: automatic).

## File panel

**"The file browser uses the terminal's login".** Log in in the terminal first, then press *Reconnect* in the panel.

**A folder is not deleted.** Only empty folders are deleted, on purpose.

**Download stopped: "goes too deep".** The folder probably holds a link (or Windows junction) pointing to itself: choose a smaller folder.

## AI assistant

**The question is not sent to an `http` address.** The API key is sent over plain `http` only to this computer or an internal network address: use `https`.

## Reporting a problem

Problems can be reported on [GitHub Issues](https://github.com/horton100-project/HortonSSH/issues). Useful: the program version (*Help → About*), the operating system, the exact error message, and for VNC the relevant part of `vnc-debug.log`. Do not paste passwords, keys or internal addresses.
