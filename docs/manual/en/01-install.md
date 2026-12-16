# 1. Install, first start, updates

## Download

Get it from the GitHub [releases page](https://github.com/horton100-project/HortonSSH/releases/latest). Nothing to install and no .NET needed: one program file, or one folder to unpack.

| System | File | Note |
| --- | --- | --- |
| Windows 10 / 11 (x64) | `HortonSSH.exe` | Needs Microsoft Edge WebView2 (included in Windows 11 and updated Windows 10). |
| Linux (x64) | `HortonSSH-<version>-linux-x64.tar.gz` | Once: `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`, Arch: `webkit2gtk-4.1`). |
| macOS Apple Silicon | `HortonSSH-<version>-osx-arm64.tar.gz` | M1, M2 … |
| macOS Intel | `HortonSSH-<version>-osx-x64.tar.gz` | |

**Windows:** start `HortonSSH.exe`. If Windows warns about an unknown publisher: *More info → Run anyway*.

**Linux:**
```
mkdir -p ~/HortonSSH
tar -xzf ~/Downloads/HortonSSH-*-linux-x64.tar.gz -C ~/HortonSSH
~/HortonSSH/HortonSSH
```
For the serial console your user must be in the `dialout` group: `sudo usermod -aG dialout $USER`, then log out and in.

**macOS:**
```
mkdir -p ~/HortonSSH
tar -xzf ~/Downloads/HortonSSH-*-osx-*.tar.gz -C ~/HortonSSH
xattr -dr com.apple.quarantine ~/HortonSSH
~/HortonSSH/HortonSSH
```
`xattr` is needed because the program is not signed by Apple yet.

## Checking the downloaded file

Every release file has a `.sig` signature next to it, made on the maintainer's own computer with a key independent of GitHub. The built-in updater checks it by itself. The GitHub build provenance can be checked by hand (needs the GitHub CLI):
```
gh attestation verify HortonSSH.exe -R horton100-project/HortonSSH
```

## First start

On the first start the program:
- asks whether it may check GitHub for updates (the only thing it goes online for by itself; no telemetry);
- offers a choice of **layout** (Fluent, Cards, Compact or Classic) – changeable later in *View → Layout*, applied after a restart;
- looks for sessions already on the computer (OpenSSH `~/.ssh/config`, PuTTY on Windows) and offers to take them over. See [Sessions](02-sessions.md#importing).

## Updates

- **Windows:** if allowed, the program tells you about a new version; one click downloads it, checks it (SHA-256 and the release signature), replaces itself and restarts. By hand: *Help → Check for updates…*
- **Linux, macOS:** the program tells you about the new version and opens the download page; unpack the new package to the same place.
- Automatic checking can be switched off and on in *Help → Check for updates automatically*.

Settings, sessions and commands stay through updates, because they are in the [data folder](09-data.md#data-folder), not next to the program.

## Uninstall

The program changes nothing in the system. Delete:
- `HortonSSH.exe` (Windows), or the unpacked folder (Linux, macOS);
- if you do not keep your data: the data folder (*Tools → Data folder* shows it) and the log folder (*Tools → Open log folder*);
- on Linux and macOS the saved passwords in the system password store (under "Horton SSH").
