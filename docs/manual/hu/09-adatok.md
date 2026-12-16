# 9. Adatok, mentés, költözés

## Adatmappa

A program a beállításait egy mappában tartja; a pontos helyét az *Eszközök → Adatmappa* nyitja meg.

| Rendszer | Hely |
| --- | --- |
| Windows | `%APPDATA%\HortonSSH` |
| Linux | `~/.config/HortonSSH` |
| macOS | a felhasználó alkalmazás-adatai között, `HortonSSH` mappa (*Eszközök → Adatmappa*) |

| Fájl | Tartalom |
| --- | --- |
| `sessions.json` | Kapcsolatok (jelszó nélkül – a jelszavak a rendszer jelszótárolójában vannak) |
| `commands.json` | Kitűzött parancsok |
| `known_hosts.json` | Jóváhagyott szerverkulcsok |
| `settings.json` | Beállítások |
| `Backups` | Automatikus biztonsági mentések (ha nincs más mappa megadva) |
| `vnc-debug.log` | Csak ha be van kapcsolva a VNC hibanapló |

A fájlokat a program úgy hozza létre, hogy csak a saját felhasználód olvashassa őket.

A **naplók** (*Naplózás fájlba*) külön mappában vannak, alapból a Dokumentumok mappán belül: `HortonSSH\Logs`. Megnyitás: *Eszközök → Naplómappa megnyitása*.

## Biztonsági mentés

*Eszközök → Biztonsági mentés…*

- **Gyakoriság:** minden változás után (egy percen belüli változásokat összevonva), óránként, naponta vagy hetente legfeljebb egyszer.
- **Megtartott példányok:** alapból 7.
- **Mappa:** alapból az adatmappán belül; ajánlott egy másik helyre tenni (például felhőben szinkronizált mappába), hogy egy gépcsere után is meglegyen.
- **Visszaállítás:** a listából egy kattintással. Visszaállítás előtt a program ellenőrzi a mentést, és ha kockázatos tartalmat talál (például belépés utáni parancsokat), megmutatja és rákérdez.

A mentés a jelszavakat **nem** tartalmazza, csak a kapcsolatokat, parancsokat, szerverkulcsokat és beállításokat.

## Költözés másik gépre

1. A régi gépen: *Kapcsolat → Exportálás…* – ha a jelszavakat is viszed, adj meg egy jelszót az exportfájlhoz (AES-256-tal titkosítja).
2. Az új gépen: *Kapcsolat → Importálás fájlból…* – a fájl jelszavával.

A jelszavak az új gépen is a rendszer jelszótárolójába kerülnek. Ha nem exportálsz jelszót, az új gépen az első belépéskor kéri őket.
