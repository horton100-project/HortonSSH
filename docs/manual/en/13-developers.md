# 13. For developers

## Structure

C# / .NET 10 and Avalonia UI 12, one program for Windows, Linux and macOS. The terminal and the VNC picture run in an embedded browser engine (WebView2 on Windows, WebKitGTK on Linux, WebKit on macOS).

| Folder | Content |
| --- | --- |
| `src/HortonSSH/Core` | Data model, storage, backups, importers, secrets, updater, AI client |
| `src/HortonSSH/Terminal` | Tabs (`TerminalView`), SSH route with jump hosts (`SshRoute`), VNC bridge, VNC file transfer |
| `src/HortonSSH/Views` | Windows and dialogs, layouts (`Layouts`), file panel |
| `src/HortonSSH/UI` | Language system (`Loc`), theme, icons |
| `src/HortonSSH/Web` | The terminal (xterm.js) and VNC (noVNC) pages; `vendor`: third-party libraries and their licenses |
| `src/HortonSSH/Lang` | Language files: `hu.xml`, `en.xml` |
| `tools` | Release, signing, VNC probe, building the web pages |

Main dependencies: SSH.NET, Avalonia, xterm.js, noVNC (MPL-2.0). The TightVNC and UltraVNC file transfer is Horton SSH's own code, written from the protocol as described in those projects' sources.

## Building

Needs the .NET 10 SDK.
```
git clone https://github.com/horton100-project/HortonSSH.git
cd HortonSSH
dotnet run --project src/HortonSSH
```
Build only: `dotnet build src/HortonSSH`. With Horton SSH running the build may fail (locked files): close it first.

**Web pages.** `Web/terminal.html` and `Web/vnc.html` are generated; their sources are the `*.template.html` files. After editing:
```
python tools/build_terminal_html.py
python tools/build_vnc_html.py
```
How to update the noVNC bundle is described at the top of `tools/build_vnc_html.py` (with one small patch: `Web/vendor/novnc-patch.txt`).

## Translating

The interface texts are in `src/HortonSSH/Lang/*.xml`, as key–text pairs. For a new language copy `en.xml` (e.g. `de.xml`), translate the texts and keep the keys. Every key must be in every language file, and each key only once per file. `{0}`, `{1}` are filled in by the program; `&#x0a;` is a line break.

## VNC probe

`tools/VncProbe`: a developer tool that shows what a VNC server offers (version, security types, TightVNC capabilities, UltraVNC file transfer). It changes nothing, except that with `--upload` it puts a small test file into the given folder.
```
dotnet run --project tools/VncProbe -- <address> [port] [--upload "/C:/Users/name/Desktop"]
```

## Releasing

A release is made from the maintainer's computer with one script:
```
.\tools\release.ps1 0.5.1
```
Before it: the version in `HortonSSH.csproj`, release notes in `docs/releases/v<version>.md`, and the commit message in `.git\RELEASE_MSG.txt`. The script checks, builds, commits, pushes, tags, waits for the GitHub build (Windows, Linux, macOS x64 and arm64) and signs the files. If the macOS build is late, sign later: `.\tools\release-sign.ps1 v<version>`.

**Signatures:** every release file gets a `.sig` (ECDSA P-256 over the file's name, version and SHA-256), made with the maintainer's own key, outside GitHub. The program checks it with its built-in public key when updating. GitHub also attests every file (Sigstore). See [CODE_SIGNING.md](../../../CODE_SIGNING.md).

**CI:** every push builds on all three systems (`.github/workflows/build.yml`); a tag makes a release (`release.yml`). The GitHub Actions steps are pinned to commit SHAs.
