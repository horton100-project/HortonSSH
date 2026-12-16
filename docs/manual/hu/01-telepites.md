# 1. Telepítés, első indítás, frissítés

## Letöltés

A program a GitHub [kiadások oldaláról](https://github.com/horton100-project/HortonSSH/releases/latest) tölthető le. Telepíteni nem kell, és .NET sem kell hozzá: egyetlen program, illetve egy kicsomagolható mappa.

| Rendszer | Fájl | Megjegyzés |
| --- | --- | --- |
| Windows 10 / 11 (x64) | `HortonSSH.exe` | A Microsoft Edge WebView2 kell hozzá (Windows 11-ben és frissített Windows 10-ben benne van). |
| Linux (x64) | `HortonSSH-<verzió>-linux-x64.tar.gz` | Egyszer kell: `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`, Arch: `webkit2gtk-4.1`). |
| macOS Apple Silicon | `HortonSSH-<verzió>-osx-arm64.tar.gz` | M1, M2 … |
| macOS Intel | `HortonSSH-<verzió>-osx-x64.tar.gz` | |

**Windows:** indítsd el a `HortonSSH.exe`-t. Ha a Windows ismeretlen kiadóra figyelmeztet: *További információ → Futtatás mindenképp*.

**Linux:**
```
mkdir -p ~/HortonSSH
tar -xzf ~/Letöltések/HortonSSH-*-linux-x64.tar.gz -C ~/HortonSSH
~/HortonSSH/HortonSSH
```
Soros konzolhoz a felhasználónak a `dialout` csoportban kell lennie: `sudo usermod -aG dialout $USER`, utána ki- és bejelentkezés.

**macOS:**
```
mkdir -p ~/HortonSSH
tar -xzf ~/Downloads/HortonSSH-*-osx-*.tar.gz -C ~/HortonSSH
xattr -dr com.apple.quarantine ~/HortonSSH
~/HortonSSH/HortonSSH
```
Az `xattr` azért kell, mert a programot az Apple még nem írta alá.

## A letöltött fájl ellenőrzése

Minden kiadott fájl mellett van egy `.sig` aláírás, amely a fejlesztő saját gépén, a GitHubtól független kulccsal készül. A beépített frissítő ezt magától ellenőrzi. Kézzel a GitHub-eredet így ellenőrizhető (GitHub CLI kell hozzá):
```
gh attestation verify HortonSSH.exe -R horton100-project/HortonSSH
```

## Első indítás

Az első indításkor a program:
- megkérdezi, kereshet-e frissítést a GitHubon (ez az egyetlen dolog, amiért magától a netre megy; telemetriát nem küld);
- felajánlja az **elrendezés** kiválasztását (Fluent, Kártyás, Kompakt vagy Klasszikus) – később a *Nézet → Elrendezés* menüben módosítható, újraindítás után érvényes;
- megkeresi a gépen meglévő kapcsolatokat (OpenSSH `~/.ssh/config`, Windowson PuTTY), és felajánlja az átvételüket. Részletek: [Kapcsolatok kezelése](02-kapcsolatok.md#importálás).

## Frissítés

- **Windows:** ha engedélyezted, a program jelzi az új verziót; egy kattintással letölti, ellenőrzi (SHA-256 és a kiadási aláírás), lecseréli magát és újraindul. Kézzel: *Súgó → Frissítések keresése…*
- **Linux, macOS:** a program jelzi az új verziót és megnyitja a letöltési oldalt; az új csomagot ugyanoda kell kicsomagolni.
- Az automatikus keresés a *Súgó → Frissítések automatikus keresése* ponttal kapcsolható ki és be.

A beállítások, kapcsolatok és parancsok frissítéskor megmaradnak, mert nem a program mellett, hanem az [adatmappában](09-adatok.md#adatmappa) vannak.

## Eltávolítás

A program semmit nem módosít a rendszerben. Elég törölni:
- a `HortonSSH.exe`-t (Windows), illetve a kicsomagolt mappát (Linux, macOS);
- ha az adataidat sem tartod meg: az adatmappát (*Eszközök → Adatmappa* mutatja) és a naplómappát (*Eszközök → Naplómappa megnyitása*);
- Linuxon és macOS-en a mentett jelszavakat a rendszer jelszótárolójából („Horton SSH” néven).
