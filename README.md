# Horton SSH

<img src="docs/HortonSSH-1024.png" width="128" alt="Horton SSH">

A small Windows SSH client: saved sessions on the left, tabbed terminals in the middle,
and **your own pinned commands** on the right – the commands you need now and then but keep forgetting.

> Free and open source (MIT). Developed with the help of AI (Claude by Anthropic).

## Features (v0.1)

- Saved SSH sessions in folders, filter box, double-click to connect
- Every connection opens in a **tab** inside the same window
- Pinned commands panel: click = type into the active tab (you press Enter), right click = run / copy / edit
- Import sessions from PuTTY (read-only, PuTTY is not changed; accented names handled)
- Password or private key login (OpenSSH and PuTTY .ppk keys), keyboard-interactive / 2FA prompts
- Optional saved passwords, encrypted with Windows DPAPI (only your Windows user can decrypt)
- Host key check on first connection and warning when a server key changes
- PuTTY-like clipboard: select = copy, right click = paste (also Ctrl+Shift+C / Ctrl+Shift+V)
- English and Hungarian UI – add a language by copying `Lang/en.xaml`

## Requirements

Windows 10/11 x64 with the Microsoft Edge WebView2 Runtime (included in Windows 11 and up-to-date Windows 10).
The published `HortonSSH.exe` is self-contained: no .NET installation needed.

## Data

Everything is stored as JSON in `%APPDATA%\HortonSSH`:
`sessions.json`, `commands.json`, `known_hosts.json`, `settings.json`.

The program was called SshDeck before. On the first start Horton SSH copies the data from `%APPDATA%\SshDeck`
(the old folder stays as a safety copy) and moves the session logs from `Documents\SshDeck` to `Documents\HortonSSH`.
Export files and backups made with SshDeck can still be imported and restored.

## Build

Requires the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`).

```
dotnet publish src/SshDeck/SshDeck.csproj -c Release -o publish
```

After updating xterm.js in `src/SshDeck/Web/vendor`, regenerate the terminal page:
`python tools/build_terminal_html.py`

## Third-party components

- [SSH.NET](https://github.com/sshnet/SSH.NET) – MIT
- [xterm.js](https://github.com/xtermjs/xterm.js) – MIT
- Microsoft Edge WebView2 SDK – Microsoft license
