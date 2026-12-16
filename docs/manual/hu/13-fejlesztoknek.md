# 13. Fejlesztőknek

## Felépítés

C# / .NET 10 és Avalonia UI 12, egy programból Windowsra, Linuxra és macOS-re. A terminál és a VNC-kép egy beágyazott böngészőmotorban fut (Windowson WebView2, Linuxon WebKitGTK, macOS-en WebKit).

| Mappa | Tartalom |
| --- | --- |
| `src/HortonSSH/Core` | Adatmodell, tárolás, mentés, importálás, titkok, frissítő, AI-kliens |
| `src/HortonSSH/Terminal` | Fülek (`TerminalView`), SSH-útvonal ugrógépekkel (`SshRoute`), VNC-híd, VNC-fájlátvitel |
| `src/HortonSSH/Views` | Ablakok és párbeszédek, elrendezések (`Layouts`), fájlpanel |
| `src/HortonSSH/UI` | Nyelvi rendszer (`Loc`), téma, ikonok |
| `src/HortonSSH/Web` | A terminál (xterm.js) és a VNC (noVNC) oldala; `vendor`: külső könyvtárak és licencük |
| `src/HortonSSH/Lang` | Nyelvi fájlok: `hu.xml`, `en.xml` |
| `tools` | Kiadás, aláírás, VNC-szonda, a weboldalak összeállítása |

Fő függőségek: SSH.NET, Avalonia, xterm.js, noVNC (MPL-2.0). A TightVNC- és UltraVNC-fájlátvitel saját kód, a két projekt forrásában leírt protokoll alapján.

## Fordítás

Kell hozzá a .NET 10 SDK.
```
git clone https://github.com/horton100-project/HortonSSH.git
cd HortonSSH
dotnet run --project src/HortonSSH
```
Csak fordítás: `dotnet build src/HortonSSH`. Futó Horton SSH mellett a fordítás hibát adhat (zárolt fájlok): előbb zárd be.

**Weboldalak.** A `Web/terminal.html` és a `Web/vnc.html` összeállított fájl; a forrásuk a `*.template.html`. Szerkesztés után:
```
python tools/build_terminal_html.py
python tools/build_vnc_html.py
```
A noVNC-csomag frissítésének menete a `tools/build_vnc_html.py` elején van leírva (egy apró javítással: `Web/vendor/novnc-patch.txt`).

## Fordítás más nyelvre

A felület szövegei a `src/HortonSSH/Lang/*.xml` fájlokban vannak, kulcs–szöveg párokként. Új nyelvhez másold le az `en.xml`-t (például `de.xml`), fordítsd le a szövegeket, a kulcsokat hagyd. Minden kulcsnak minden nyelvi fájlban szerepelnie kell, és egy kulcs fájlonként csak egyszer. A `{0}`, `{1}` helyére a program értékeket ír; a `&#x0a;` sortörés.

## VNC-szonda

`tools/VncProbe`: fejlesztői eszköz, amely megmutatja, mit kínál egy VNC-szerver (verzió, biztonsági típusok, TightVNC-képességek, UltraVNC-fájlátvitel). Semmit nem módosít, csak `--upload` esetén tesz egy kis próbafájlt a megadott mappába.
```
dotnet run --project tools/VncProbe -- <cím> [port] [--upload "/C:/Users/név/Desktop"]
```

## Kiadás

A kiadás a karbantartó gépéről, egyetlen szkripttel megy:
```
.\tools\release.ps1 0.5.1
```
Előfeltétel: a `HortonSSH.csproj`-ban a verzió, a `docs/releases/v<verzió>.md` kiadási jegyzet, és a commitüzenet a `.git\RELEASE_MSG.txt` fájlban. A szkript ellenőriz, fordít, commitol, feltölt, címkét tesz, megvárja a GitHub-buildet (Windows, Linux, macOS x64 és arm64), majd aláírja a fájlokat. Ha a macOS-build késik, utólag: `.\tools\release-sign.ps1 v<verzió>`.

**Aláírás:** minden kiadott fájlhoz `.sig` készül (ECDSA P-256 a fájl nevére, verziójára és SHA-256-jára), a karbantartó saját kulcsával, a GitHubon kívül. A program a beépített nyilvános kulccsal ellenőrzi frissítéskor. A GitHub ezen felül Sigstore-eredetigazolást is készít. Részletek: [CODE_SIGNING.md](../../../CODE_SIGNING.md).

**CI:** minden pushnál fordítás mindhárom rendszeren (`.github/workflows/build.yml`); címkére kiadás (`release.yml`). A GitHub Actions lépései SHA-ra rögzítettek.
