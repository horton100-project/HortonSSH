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

### Másik hely

*Eszközök → Adatmappa helye…*: az adatmappa bármilyen mappába tehető, például szinkronizált (OneDrive) vagy hálózati mappába.

- Az áthelyezés a **következő indításkor** történik (a program ehhez újraindul): az adatok átmásolódnak, a régi helyen biztonsági másolatként megmaradnak.
- Ha az új helyen már vannak Horton SSH-adatok (például egy másik gépről), választhatsz: azokat használja, vagy felülírja őket a mostaniakkal.
- Ugyanitt lehet visszaállni az alapértelmezett helyre.
- Ha a beállított mappa egyszer nem érhető el (például nincs csatlakoztatva a hálózati meghajtó), a program indításkor szól, és addig az alapértelmezett helyet használja.
- A jelszavak nem költöznek: azok a gép jelszótárolójában maradnak.

### Hordozható mód

Ha a program mellett van egy **`HortonSSH-data`** nevű mappa, a program azt használja adatmappának – így például pendrive-ról, saját adatokkal futtatható. Ilyenkor az *Adatmappa helye* nem állítható. A mentett jelszavak ilyenkor is a használt gép jelszótárolójába kerülnek, ezért másik gépen újra kéri őket.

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
