# Horton SSH

<img src="docs/HortonSSH-1024.png" width="128" align="right" alt="Horton SSH logo">

**[Magyar leírás](README.hu.md)** · **[Code signing policy](CODE_SIGNING.md)** · **[Privacy](CODE_SIGNING.md#privacy-policy)**

A free, open-source SSH client for Windows: saved sessions on the left, tabbed terminals in the middle,
and **your own pinned commands** on the right – the commands you need now and then but keep forgetting.

> Free and open source (MIT License). Developed with the help of AI (Claude by Anthropic).

![Horton SSH: split view with two terminals and the pinned commands panel](docs/screenshot-en.png)

## Download

Get `HortonSSH.exe` from the [Releases](../../releases/latest) page. It is a single, self-contained file:
no installation and no .NET runtime needed. Requires Windows 10/11 x64 and the Microsoft Edge WebView2 Runtime
(included in Windows 11 and in up-to-date Windows 10).

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)
– see the [Code signing policy](CODE_SIGNING.md).

The program checks GitHub for new versions only if you allow it on the first start; it sends no telemetry.
Details: [Privacy policy](CODE_SIGNING.md#privacy-policy).

## Features

**Sessions**
- Saved sessions in folders, filter box, favorites and recently used
- Quick connect: type `user@host:port` and press Enter
- Password, private key (OpenSSH and PuTTY `.ppk`) and keyboard-interactive / 2FA login
- Saved passwords encrypted with Windows DPAPI (only your Windows user can read them)
- Import from PuTTY (sessions, serial settings, tunnels, proxy) – PuTTY itself is not changed
- Export / import sessions and commands; passwords can be moved to another PC protected by your own password (AES-256)
- Automatic backups with adjustable frequency, number of copies and folder; one-click restore

**Connections**
- Jump hosts (like OpenSSH ProxyJump), also chained
- Tunnels: local (-L), remote (-R) and dynamic SOCKS (-D)
- SOCKS / HTTP proxy for the first hop
- Keep-alive and automatic reconnect when the network drops
- Startup command after login, logging to a file
- Serial (COM) console with Break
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

**Look**
- Light and dark mode (or follow Windows), English and Hungarian interface

**Updates**
- Optional update check (asked on the first start); one-click update with SHA256 check

## Data

Everything is stored as readable JSON in `%APPDATA%\HortonSSH`
(`sessions.json`, `commands.json`, `known_hosts.json`, `settings.json`), backups in its `Backups` folder,
session logs in `Documents\HortonSSH\Logs`.

The program was called **SshDeck** before. On the first start Horton SSH copies the data from `%APPDATA%\SshDeck`
(the old folder stays as a safety copy) and moves the logs from `Documents\SshDeck`.
Export files and backups made with SshDeck can still be imported and restored.

## Build

Requires the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`).

```
dotnet publish src/SshDeck/SshDeck.csproj -c Release -o publish
```

The result is `publish\HortonSSH.exe`. After updating xterm.js in `src/SshDeck/Web/vendor`,
regenerate the terminal page with `python tools/build_terminal_html.py`.

Releases are built by GitHub Actions from a version tag (`git tag v0.2.0` and `git push origin v0.2.0`).

## Translations

Copy `src/SshDeck/Lang/en.xaml`, translate the texts and send a pull request.

## License and third-party components

Horton SSH is released under the [MIT License](LICENSE).

- [SSH.NET](https://github.com/sshnet/SSH.NET) – MIT
- [xterm.js](https://github.com/xtermjs/xterm.js) – MIT
- Microsoft Edge WebView2 SDK – Microsoft license
