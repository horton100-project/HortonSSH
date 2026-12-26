# Horton SSH

<img src="docs/HortonSSH-1024.png" width="128" align="right" alt="Horton SSH logo">

**[Magyar leírás](README.hu.md)** · **[Manual](docs/manual/en/README.md)** · **[Code signing policy](CODE_SIGNING.md)** · **[Privacy](CODE_SIGNING.md#privacy-policy)**

A free, open-source SSH client for **Windows, Linux and macOS**: saved sessions on the left, tabbed terminals in the middle,
and **your own pinned commands** on the right – the commands you need now and then but keep forgetting.

> Free and open source (MIT License). Developed with the help of AI (Claude by Anthropic).

![Horton SSH: split view with two terminals and the pinned commands panel](docs/screenshot-en.png)

📣 **News and updates on Facebook** (in Hungarian): [Horton 100 Gaming Tech](https://www.facebook.com/profile.php?id=61552259891042)

## Download and start

Download from the [latest release](../../releases/latest). No installation and no .NET runtime needed.

**Windows 10 / 11 (x64)**
1. Download `HortonSSH.exe` and start it.
2. Windows may warn that the program is from an unknown publisher (it is not signed yet): *More info* → *Run anyway*.
3. Needs the Microsoft Edge WebView2 Runtime – included in Windows 11 and in up-to-date Windows 10.

**Linux (x64)** – tested on Ubuntu 24.04
1. Install the web view library once: `sudo apt install libwebkit2gtk-4.1-0`
   (Fedora: `sudo dnf install webkit2gtk4.1`, Arch: `sudo pacman -S webkit2gtk-4.1`)
2. Download `HortonSSH-<version>-linux-x64.tar.gz`, then:
   ```
   mkdir -p ~/HortonSSH
   tar -xzf ~/Downloads/HortonSSH-*-linux-x64.tar.gz -C ~/HortonSSH
   ~/HortonSSH/HortonSSH
   ```
3. Serial consoles: your user must be in the `dialout` group (`sudo usermod -aG dialout $USER`, then log in again).

**macOS** – *not tested yet, feedback is welcome*
1. Download `HortonSSH-<version>-osx-arm64.tar.gz` (Apple Silicon: M1/M2/…) or `…-osx-x64.tar.gz` (Intel).
2. In Terminal:
   ```
   mkdir -p ~/HortonSSH
   tar -xzf ~/Downloads/HortonSSH-*-osx-*.tar.gz -C ~/HortonSSH
   xattr -dr com.apple.quarantine ~/HortonSSH
   ~/HortonSSH/HortonSSH
   ```
   (`xattr` is needed because the program is not signed by Apple.)

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)
– see the [Code signing policy](CODE_SIGNING.md).

The program checks GitHub for new versions only if you allow it on the first start; it sends no telemetry.
Details: [Privacy policy](CODE_SIGNING.md#privacy-policy).

## First steps

**Bring your existing sessions.** On the first start Horton SSH looks for sessions you already have and offers to import them:

- OpenSSH `~/.ssh/config` (all platforms): *Connection → Import from ~/.ssh/config…* – a different config file can be chosen too
- PuTTY (Windows): *Connection → Import from PuTTY*

The imported sessions go into their own folder (“ssh config” / “PuTTY”); the original files are not changed. While the session list is empty, the same buttons are shown right in the list.

**Passwords and key passphrases.** When you connect, tick *Remember* in the password or passphrase prompt. The secret is kept by the operating system's own password store, not in Horton SSH's files:

| System | Password store |
| --- | --- |
| Windows | Windows encryption (DPAPI), for your Windows user only |
| Linux | GNOME Keyring / KWallet (Secret Service) |
| macOS | Keychain |

**SSH agent.** If an ssh-agent is running – the Windows OpenSSH agent, PuTTY Pageant, or the ssh-agent on Linux / macOS (which can take its keys from the Keychain) – and the session has no key file, its keys are tried first, then the usual key files `~/.ssh/id_ed25519`, `id_ecdsa` and `id_rsa` (if they have no passphrase), and the password is asked only if the server still wants it. This is **off by default** (every server would see the public halves of these keys): turn it on in *Tools → Use SSH agent and ~/.ssh keys automatically*; it can then still be turned off per session.

If a Linux desktop has no keyring, nothing is saved and the password is asked at every login. A saved secret can be removed in the session editor (*Forget the saved password / passphrase*).

## Features

**Sessions**
- Saved sessions in folders, filter box, favorites and recently used
- Quick connect: type `user@host:port` and press Enter
- Password, private key (OpenSSH and PuTTY `.ppk`) and keyboard-interactive / 2FA login
- Saved passwords kept by the system password store: Windows DPAPI, GNOME Keyring / KWallet on Linux, Keychain on macOS
- Import from PuTTY on Windows (sessions, serial settings, tunnels, proxy) – PuTTY itself is not changed
- Import from the OpenSSH `~/.ssh/config` (Host, HostName, User, Port, IdentityFile, ProxyJump, forwards)
- Export / import sessions and commands; passwords can be moved to another PC protected by your own password (AES-256)
- Automatic backups with adjustable frequency, number of copies and folder; one-click restore

**Connections**
- Jump hosts (like OpenSSH ProxyJump), also chained
- Tunnels: local (-L), remote (-R) and dynamic SOCKS (-D)
- SOCKS / HTTP proxy for the first hop
- Keep-alive and automatic reconnect when the network drops
- Startup command after login, logging to a file
- Serial console (COM / ttyUSB) with Break
- Host key check on first connection and warning when a server key changes; known hosts manager
- SFTP file panel: upload and download files and whole folders

**Terminal**
- Tabs: rename, color, reorder, duplicate; split view (two terminals side by side)
- Typing into several tabs at once (broadcast)
- xterm.js terminal with search, 11 color schemes, font and cursor settings
- PuTTY-like clipboard: select = copy, right click = paste (also Ctrl+Shift+C / Ctrl+Shift+V)
- Keyboard shortcuts with Ctrl+Shift, so Ctrl+W, Ctrl+T etc. still reach the shell

**Pinned commands**
- Click = type into the active terminal (you press Enter); right click = run / copy / edit
- Variables such as `{host}`, `{user}` or a value asked when the command is used
- Commands can be shown only for chosen sessions or folders

**AI assistant (optional, off by default)**
- Panel next to the terminal (Ctrl+Shift+A): explain the selected output, explain a command, suggest a command, free questions
- Claude (Anthropic API) or any OpenAI-compatible service (OpenAI, Ollama, LM Studio, local models); your own API key, kept in the system password store
- Nothing is ever run: a suggestion can be typed at the prompt without Enter, you read it and start it
- Only what you select or type is sent – masked first (passwords, keys, tokens; optionally user names, IP addresses, host names) and shown in an editable preview before every send
- Can be blocked per connection; conversations can be saved encrypted with a password, for documenting your work
- Turning it on needs accepting a short notice: you use it at your own responsibility and within your company's policies

**VNC remote desktop (new in 0.5)**
- VNC connections in their own tab, no separate viewer to install (built on noVNC); works with TightVNC, UltraVNC, TigerVNC, RealVNC (with *Encryption: Prefer on/off*) and others
- Directly, or through a saved SSH connection as an encrypted tunnel (jump hosts included)
- Toolbar: Ctrl+Alt+Del, scaling, remote resolution, picture quality (LAN / balanced / slow link / custom), view only, clipboard, screenshot, full screen of the remote desktop only
- Files: drag files and folders onto the picture – they go to the remote desktop; file panel for browsing, upload and download
  - TightVNC 2.x and UltraVNC (Windows): over the VNC server's own file transfer, no SSH needed
  - any server (Linux too) with an SSH connection set: over SFTP
- Without SSH a VNC connection is not encrypted (this is how the VNC protocol works): you are told once per connection; use the SSH tunnel or a VPN where it matters

**Look**
- Four layouts (Fluent, Cards, Compact, Classic); dialogs follow the chosen one
- Light and dark mode (or follow the system), English and Hungarian interface
- Configurable keyboard shortcuts (*Help → Keyboard shortcuts*)

**Updates**
- Optional update check (asked on the first start); on Windows one-click update with SHA256 check, on Linux and macOS it opens the download page

## Data

Everything is stored as readable JSON (`sessions.json`, `commands.json`, `known_hosts.json`, `settings.json`), backups in its `Backups` folder:

| | Data | Session logs |
| --- | --- | --- |
| Windows | `%APPDATA%\HortonSSH` | `Documents\HortonSSH\Logs` |
| Linux | `~/.config/HortonSSH` | `~/Documents/HortonSSH/Logs` (or the localized Documents folder) |
| macOS | `~/.config/HortonSSH` | `~/Documents/HortonSSH/Logs` |

To move your sessions to another computer, use *Connection → Export* and *Import from file*.

The program was called **SshDeck** before. On Windows, the first start of Horton SSH copies the data from `%APPDATA%\SshDeck`
(the old folder stays as a safety copy). Export files and backups made with SshDeck can still be imported and restored.

## Build

Requires the .NET 10 SDK (Windows: `winget install Microsoft.DotNet.SDK.10`, Ubuntu: `sudo apt install dotnet-sdk-10.0`).

Run from source:
```
dotnet run --project src/HortonSSH
```

Single-file build (replace `win-x64` with `linux-x64`, `osx-arm64` or `osx-x64`):
```
dotnet publish src/HortonSSH/HortonSSH.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

After updating xterm.js in `src/HortonSSH/Web/vendor`, regenerate the terminal page with `python tools/build_terminal_html.py`.

Releases are built by GitHub Actions from a version tag (`git tag v0.3.1` and `git push origin v0.3.1`).

## Translations

Copy `src/HortonSSH/Lang/en.xml`, translate the texts and send a pull request.

## License and third-party components

Horton SSH is released under the [MIT License](LICENSE).

- [SSH.NET](https://github.com/sshnet/SSH.NET) – MIT
- [xterm.js](https://github.com/xtermjs/xterm.js) – MIT
- [Avalonia UI](https://avaloniaui.net/) – MIT
- [noVNC](https://github.com/novnc/noVNC) 1.7.0 (VNC tabs) – MPL-2.0; bundled with one small change (a time limit on a browser check), see `src/HortonSSH/Web/vendor` (license, patch)
- The file transfer of TightVNC 2.x and UltraVNC servers is Horton SSH's own code, written for compatibility from the protocol as described in those projects' (GPL) sources; no code was taken over from them.
- System web view: Microsoft Edge WebView2 (Windows), WebKitGTK (Linux), WebKit (macOS)
