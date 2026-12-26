# Horton SSH

<img src="docs/HortonSSH-1024.png" width="128" align="right" alt="Horton SSH logó">

**[English description](README.md)** · **[Kézikönyv](docs/manual/hu/README.md)** · **[Code signing policy](CODE_SIGNING.md)** · **[Adatvédelem](CODE_SIGNING.md#privacy-policy)**

Ingyenes, nyílt forráskódú SSH-kliens **Windowsra, Linuxra és macOS-re**: balra a mentett kapcsolatok, középen a fülekre bontott terminálok,
jobbra pedig **a saját kitűzött parancsaid** – azok, amikre időnként szükség van, de mindig elfelejtődnek.

> Ingyenes és nyílt forráskódú (MIT licenc). Mesterséges intelligencia (Claude, Anthropic) segítségével készült.

![Horton SSH: osztott nézet két terminállal és a kitűzött parancsok panelje](docs/screenshot-hu.png)

📣 **Hírek és új verziók a Facebookon:** [Horton 100 Gaming Tech](https://www.facebook.com/profile.php?id=61552259891042)

## Letöltés és indítás

A [legutóbbi kiadás](../../releases/latest) oldaláról tölthető le. Nem kell telepíteni, és .NET sem kell hozzá.

**Windows 10 / 11 (x64)**
1. Töltsd le a `HortonSSH.exe` fájlt, és indítsd el.
2. A Windows figyelmeztethet, hogy ismeretlen a kiadó (a program még nincs aláírva): *További információ* → *Futtatás mindenképp*.
3. A Microsoft Edge WebView2 Runtime kell hozzá – a Windows 11-ben és a frissített Windows 10-ben benne van.

**Linux (x64)** – Ubuntu 24.04-en kipróbálva
1. Egyszer telepítsd a böngészőmotort: `sudo apt install libwebkit2gtk-4.1-0`
   (Fedora: `sudo dnf install webkit2gtk4.1`, Arch: `sudo pacman -S webkit2gtk-4.1`)
2. Töltsd le a `HortonSSH-<verzió>-linux-x64.tar.gz` fájlt, majd:
   ```
   mkdir -p ~/HortonSSH
   tar -xzf ~/Letöltések/HortonSSH-*-linux-x64.tar.gz -C ~/HortonSSH
   ~/HortonSSH/HortonSSH
   ```
   (Angol nyelvű rendszeren a mappa `~/Downloads`.)
3. Soros konzolhoz a felhasználónak a `dialout` csoportban kell lennie (`sudo usermod -aG dialout $USER`, utána ki- és bejelentkezés).

**macOS** – *még nincs kipróbálva, visszajelzést szívesen fogadunk*
1. Töltsd le a `HortonSSH-<verzió>-osx-arm64.tar.gz` (Apple Silicon: M1/M2/…) vagy a `…-osx-x64.tar.gz` (Intel) fájlt.
2. A Terminálban:
   ```
   mkdir -p ~/HortonSSH
   tar -xzf ~/Downloads/HortonSSH-*-osx-*.tar.gz -C ~/HortonSSH
   xattr -dr com.apple.quarantine ~/HortonSSH
   ~/HortonSSH/HortonSSH
   ```
   (Az `xattr` azért kell, mert a programot az Apple még nem írta alá.)

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)
– lásd a kódaláírási szabályzatot: [Code signing policy](CODE_SIGNING.md).

A program csak akkor keres frissítést a GitHubon, ha első indításkor engedélyezed; telemetriát nem küld.
Részletek: [Adatvédelem](CODE_SIGNING.md#privacy-policy).

## Első lépések

**Hozd át a meglévő kapcsolataidat.** Az első indításkor a Horton SSH megkeresi a gépen már meglévő kapcsolatokat, és felajánlja az átvételüket:

- OpenSSH `~/.ssh/config` (minden rendszeren): *Kapcsolat → Importálás ~/.ssh/config fájlból…* – másik config fájl is kiválasztható
- PuTTY (Windows): *Kapcsolat → Importálás PuTTY-ból*

Az átvett kapcsolatok saját mappába kerülnek („ssh config” / „PuTTY”), az eredeti fájlok nem változnak. Amíg a kapcsolatlista üres, ugyanezek a gombok magában a listában is megjelennek.

**Jelszavak és kulcs-jelmondatok.** Kapcsolódáskor a jelszó- vagy jelmondatkérő ablakban pipáld be a *Megjegyzés* négyzetet. A titkot az operációs rendszer saját jelszótárolója őrzi, nem a Horton SSH fájljai:

| Rendszer | Jelszótároló |
| --- | --- |
| Windows | Windows titkosítás (DPAPI), csak a saját Windows-felhasználódnak |
| Linux | GNOME Kulcstartó / KWallet (Secret Service) |
| macOS | Kulcskarika (Keychain) |

**SSH agent.** Ha fut ssh-agent – a Windows OpenSSH agent, a PuTTY Pageant, vagy Linuxon / macOS-en az ssh-agent (macOS-en a kulcsokat a Kulcskarikából is veheti) –, és a kapcsolathoz nincs kulcsfájl megadva, a program először az agent kulcsaival próbál belépni, utána a szokásos `~/.ssh/id_ed25519`, `id_ecdsa` és `id_rsa` kulcsfájlokkal (ha nincs rajtuk jelmondat), és a jelszót csak akkor kérdezi meg, ha a szerver még kéri. Ez **alapból ki van kapcsolva** (minden szerver látná ezeknek a kulcsoknak a nyilvános részét): az *Eszközök → SSH agent és ~/.ssh kulcsok automatikus használata* menüben kapcsolható be, utána kapcsolatonként is kikapcsolható.

Ha egy Linuxos asztalon nincs kulcstartó, a program nem ment semmit, és minden belépéskor megkérdezi a jelszót. A mentett titok a kapcsolat szerkesztőjében törölhető (*Mentett jelszó / jelmondat törlése*).

## Funkciók

**Kapcsolatok kezelése**
- Mentett kapcsolatok mappákban, szűrőmező, kedvencek és legutóbb használtak
- Gyors csatlakozás: `felhasználó@gép:port`, majd Enter
- Belépés jelszóval, privát kulccsal (OpenSSH és PuTTY `.ppk`), kétlépcsős (2FA) kérdésekkel is
- A mentett jelszavakat a rendszer jelszótárolója őrzi: Windows DPAPI, Linuxon GNOME Kulcstartó / KWallet, macOS-en Kulcskarika
- Átvétel PuTTY-ból Windowson (kapcsolatok, soros beállítások, tunnelek, proxy) – magát a PuTTY-t nem módosítja
- Átvétel az OpenSSH `~/.ssh/config` fájlból (Host, HostName, User, Port, IdentityFile, ProxyJump, tunnelek)
- Kapcsolatok és parancsok exportja / importja; a jelszavak saját jelszóval védve (AES-256) vihetők át másik gépre
- Automatikus biztonsági mentés állítható gyakorisággal, példányszámmal és mappával; visszaállítás egy kattintással

**Kapcsolódás**
- Ugrógép (jump host, mint az OpenSSH ProxyJump), láncolva is
- Tunnelek: helyi (-L), távoli (-R) és dinamikus SOCKS (-D)
- SOCKS / HTTP proxy az első lépéshez
- Életben tartás és automatikus újracsatlakozás, ha megszakad a hálózat
- Belépés utáni indító parancs, naplózás fájlba
- Soros konzol (COM / ttyUSB) Break küldéssel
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

**AI-segéd (választható, alapból kikapcsolva)**
- Panel a terminál mellett (Ctrl+Shift+A): kijelölt kimenet magyarázata, parancs magyarázata, parancsjavaslat, szabad kérdés
- Claude (Anthropic API) vagy bármilyen OpenAI-kompatibilis szolgáltatás (OpenAI, Ollama, LM Studio, helyi modellek); saját API-kulcs, a rendszer jelszótárolójában
- Soha nem futtat semmit: a javaslat Enter nélkül kerül a promptba, te olvasod el és te indítod
- Csak az megy ki, amit kijelölsz vagy beírsz – előbb maszkolva (jelszavak, kulcsok, tokenek; választhatóan felhasználónevek, IP-címek, gépnevek), és minden küldés előtt szerkeszthető előnézetben megmutatva
- Kapcsolatonként tiltható; a beszélgetés jelszóval titkosítva menthető, a munka dokumentálásához
- Bekapcsoláskor egy rövid nyilatkozatot kell elfogadni: saját felelősségre és a céged szabályzata szerint használod

**VNC távoli asztal (újdonság a 0.5-ben)**
- VNC-kapcsolatok saját fülön, külön néző telepítése nélkül (noVNC alapon); működik TightVNC, UltraVNC, TigerVNC, RealVNC (*Encryption: Prefer on/off* beállítással) és más szerverekkel
- Közvetlenül, vagy egy mentett SSH-kapcsolaton át titkosított alagútban (ugróhostokkal is)
- Eszköztár: Ctrl+Alt+Del, méretezés, távoli felbontás, képminőség (helyi hálózat / kiegyensúlyozott / lassú kapcsolat / egyéni), csak nézés, vágólap, képernyőkép, teljes képernyő csak a távoli asztallal
- Fájlok: húzd a fájlokat és mappákat a képre – a távoli Asztalra kerülnek; fájlpanel böngészéshez, fel- és letöltéshez
  - TightVNC 2.x és UltraVNC (Windows): a VNC-szerver saját fájlátvitelén, SSH nélkül
  - bármilyen szerver (Linux is), ha meg van adva SSH-kapcsolat: SFTP-n
- SSH nélkül a VNC-kapcsolat nem titkosított (ilyen maga a VNC-protokoll): kapcsolatonként egyszer szól; ahol számít, használd az SSH-alagutat vagy VPN-t

**Megjelenés**
- Négy elrendezés (Fluent, Kártyás, Kompakt, Klasszikus); a felugró ablakok is a választottat követik
- Világos és sötét mód (vagy a rendszer szerint), magyar és angol felület
- Állítható gyorsbillentyűk (*Súgó → Gyorsbillentyűk*)

**Frissítés**
- Választható frissítéskeresés (első indításkor rákérdez); Windowson frissítés egy kattintással, SHA256-ellenőrzéssel, Linuxon és macOS-en a letöltési oldalt nyitja meg

## Adatok

Minden olvasható JSON-fájlban van (`sessions.json`, `commands.json`, `known_hosts.json`, `settings.json`), a mentések a `Backups` almappában:

| | Adatok | Naplók |
| --- | --- | --- |
| Windows | `%APPDATA%\HortonSSH` | `Dokumentumok\HortonSSH\Logs` |
| Linux | `~/.config/HortonSSH` | `~/Dokumentumok/HortonSSH/Logs` |
| macOS | `~/.config/HortonSSH` | `~/Documents/HortonSSH/Logs` |

A kapcsolatok másik gépre a *Kapcsolat → Exportálás* és *Importálás fájlból* menüponttal vihetők át.

A program korábbi neve **SshDeck** volt. Windowson első indításkor a Horton SSH átmásolja az adatokat a `%APPDATA%\SshDeck`
mappából (a régi mappa biztonsági másolatként megmarad). Az SshDeck-kel készült exportfájlok és mentések továbbra is beolvashatók.

## Fordítás forrásból

A .NET 10 SDK kell hozzá (Windows: `winget install Microsoft.DotNet.SDK.10`, Ubuntu: `sudo apt install dotnet-sdk-10.0`).

Indítás forrásból:
```
dotnet run --project src/HortonSSH
```

Egyetlen fájlos változat (a `win-x64` helyett `linux-x64`, `osx-arm64` vagy `osx-x64` is lehet):
```
dotnet publish src/HortonSSH/HortonSSH.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

Ha frissíted az xterm.js-t a `src/HortonSSH/Web/vendor` mappában, a terminál oldalát a `python tools/build_terminal_html.py` paranccsal kell újragenerálni.

A kiadásokat a GitHub Actions fordítja egy verziócímkéből (`git tag v0.3.1`, majd `git push origin v0.3.1`).

## Fordítás más nyelvre

Másold le a `src/HortonSSH/Lang/en.xml` fájlt, fordítsd le a szövegeket, és küldd be pull requestként.

## Licenc és külső komponensek

A Horton SSH az [MIT licenc](LICENSE) alatt érhető el.

- [SSH.NET](https://github.com/sshnet/SSH.NET) – MIT
- [xterm.js](https://github.com/xtermjs/xterm.js) – MIT
- [Avalonia UI](https://avaloniaui.net/) – MIT
- [noVNC](https://github.com/novnc/noVNC) 1.7.0 (VNC-fülek) – MPL-2.0; egy apró módosítással beépítve (időkorlát egy böngészőellenőrzésen), lásd `src/HortonSSH/Web/vendor` (licenc, javítás)
- A TightVNC 2.x és UltraVNC szerverek fájlátvitele a Horton SSH saját kódja: a kompatibilitás kedvéért, a két projekt (GPL-es) forrásában leírt protokoll alapján készült, kódot nem vettünk át belőlük.
- A rendszer böngészőmotorja: Microsoft Edge WebView2 (Windows), WebKitGTK (Linux), WebKit (macOS)
