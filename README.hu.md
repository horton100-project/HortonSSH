# Horton SSH

<img src="docs/HortonSSH-1024.png" width="128" align="right" alt="Horton SSH logó">

**[English description](README.md)** · **[Code signing policy](CODE_SIGNING.md)** · **[Adatvédelem](CODE_SIGNING.md#privacy-policy)**

Ingyenes, nyílt forráskódú SSH-kliens Windowsra: balra a mentett kapcsolatok, középen a fülekre bontott terminálok,
jobbra pedig **a saját kitűzött parancsaid** – azok, amikre időnként szükség van, de mindig elfelejtődnek.

> Ingyenes és nyílt forráskódú (MIT licenc). Mesterséges intelligencia (Claude, Anthropic) segítségével készült.

![Horton SSH: osztott nézet két terminállal és a kitűzött parancsok panelje](docs/screenshot-hu.png)

## Letöltés

A `HortonSSH.exe` a [Kiadások (Releases)](../../releases/latest) oldalon tölthető le. Egyetlen önálló fájl:
nem kell telepíteni, és .NET sem kell hozzá. Windows 10/11 x64 és a Microsoft Edge WebView2 Runtime szükséges
(a Windows 11-ben és a frissített Windows 10-ben benne van).

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)
– lásd a kódaláírási szabályzatot: [Code signing policy](CODE_SIGNING.md).

A program csak akkor keres frissítést a GitHubon, ha első indításkor engedélyezed; telemetriát nem küld.
Részletek: [Adatvédelem](CODE_SIGNING.md#privacy-policy).

## Funkciók

**Kapcsolatok kezelése**
- Mentett kapcsolatok mappákban, szűrőmező, kedvencek és legutóbb használtak
- Gyors csatlakozás: `felhasználó@gép:port`, majd Enter
- Belépés jelszóval, privát kulccsal (OpenSSH és PuTTY `.ppk`), kétlépcsős (2FA) kérdésekkel is
- A mentett jelszavak Windows DPAPI-val titkosítva (csak a te Windows-felhasználód olvashatja)
- Átvétel PuTTY-ból (kapcsolatok, soros beállítások, tunnelek, proxy) – magát a PuTTY-t nem módosítja
- Kapcsolatok és parancsok exportja / importja; a jelszavak saját jelszóval védve (AES-256) vihetők át másik gépre
- Automatikus biztonsági mentés állítható gyakorisággal, példányszámmal és mappával; visszaállítás egy kattintással

**Kapcsolódás**
- Ugrógép (jump host, mint az OpenSSH ProxyJump), láncolva is
- Tunnelek: helyi (-L), távoli (-R) és dinamikus SOCKS (-D)
- SOCKS / HTTP proxy az első lépéshez
- Életben tartás és automatikus újracsatlakozás, ha megszakad a hálózat
- Belépés utáni indító parancs, naplózás fájlba
- Soros (COM) konzol Break küldéssel
- Szerverkulcs-ellenőrzés első csatlakozáskor, figyelmeztetés ha megváltozik; ismert szerverek kezelése
- SFTP fájlpanel: fájlok és teljes mappák fel- és letöltése

**Terminál**
- Fülek: átnevezés, szín, sorrend, másolat; osztott nézet (két terminál egymás mellett)
- Gépelés egyszerre több fülre (broadcast)
- xterm.js terminál kereséssel, 11 színsémával, betű- és kurzorbeállításokkal
- PuTTY-szerű vágólap: kijelölés = másolás, jobb klikk = beillesztés (Ctrl+Shift+C / Ctrl+Shift+V is)
- Gyorsbillentyűk Ctrl+Shift-tel, így a Ctrl+W, Ctrl+T stb. továbbra is a shellhez jut

**Kitűzött parancsok**
- Kattintás = beírja az aktív terminálba (az Entert te nyomod); jobb klikk = futtatás / másolás / szerkesztés
- Változók, például `{host}`, `{user}`, vagy használatkor bekért érték
- A parancsok csak kiválasztott kapcsolatoknál vagy mappáknál is megjeleníthetők

**Megjelenés**
- Világos és sötét mód (vagy a Windows szerint), magyar és angol felület

**Frissítés**
- Választható frissítéskeresés (első indításkor rákérdez); frissítés egy kattintással, SHA256-ellenőrzéssel

## Adatok

Minden olvasható JSON-fájlban van a `%APPDATA%\HortonSSH` mappában
(`sessions.json`, `commands.json`, `known_hosts.json`, `settings.json`), a mentések a `Backups` almappában,
a naplók a `Dokumentumok\HortonSSH\Logs` mappában.

A program korábbi neve **SshDeck** volt. Első indításkor a Horton SSH átmásolja az adatokat a `%APPDATA%\SshDeck`
mappából (a régi mappa biztonsági másolatként megmarad), a naplókat pedig átviszi a `Dokumentumok\SshDeck` mappából.
Az SshDeck-kel készült exportfájlok és mentések továbbra is beolvashatók és visszaállíthatók.

## Fordítás forrásból

A .NET 10 SDK kell hozzá (`winget install Microsoft.DotNet.SDK.10`).

```
dotnet publish src/SshDeck/SshDeck.csproj -c Release -o publish
```

Az eredmény a `publish\HortonSSH.exe`. Ha frissíted az xterm.js-t a `src/SshDeck/Web/vendor` mappában,
a terminál oldalát a `python tools/build_terminal_html.py` paranccsal kell újragenerálni.

A kiadásokat a GitHub Actions fordítja egy verziócímkéből (`git tag v0.2.0`, majd `git push origin v0.2.0`).

## Fordítás más nyelvre

Másold le a `src/SshDeck/Lang/en.xaml` fájlt, fordítsd le a szövegeket, és küldd be pull requestként.

## Licenc és külső komponensek

A Horton SSH az [MIT licenc](LICENSE) alatt érhető el.

- [SSH.NET](https://github.com/sshnet/SSH.NET) – MIT
- [xterm.js](https://github.com/xtermjs/xterm.js) – MIT
- Microsoft Edge WebView2 SDK – Microsoft licenc
