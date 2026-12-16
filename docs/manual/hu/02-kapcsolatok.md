# 2. Kapcsolatok kezelése

A bal oldali **Kapcsolatok** panelen vannak a mentett kapcsolatok. Egy kapcsolat lehet SSH, soros konzol vagy VNC.

## Új kapcsolat

*Kapcsolat → + Új kapcsolat* (Ctrl+Shift+N), vagy jobb klikk a listán. A legfontosabb mezők:

| Mező | Jelentés |
| --- | --- |
| Típus | SSH, Soros vagy VNC |
| Név, ikon, mappa | Így jelenik meg a listában. A mappa egyszerűen egy név; új név beírásával új mappa jön létre. |
| Cím, port | A gép neve vagy IP-címe; SSH-nál alapból 22, VNC-nél 5900. |
| Felhasználó | SSH-nál a belépési név. |
| Belépés | **Jelszó** vagy **Privát kulcs** (OpenSSH-formátum vagy PuTTY `.ppk`). Billentyűzetes / kétlépcsős (2FA) belépésnél a program megkérdezi, amit a szerver kér. |
| Jegyzet | Szabad szöveg; a listában az egér alatt megjelenik. |

A további lehetőségek (ugrógép, tunnelek, proxy, keepalive, automatikus újracsatlakozás, belépés utáni parancs, naplózás) a [Csatlakozás](03-csatlakozas.md) fejezetben vannak.

## Gyors csatlakozás

A felső sávban lévő mezőbe írd be: `felhasználó@gép:port` és nyomj Entert (*Kapcsolat → Gyors csatlakozás*, Ctrl+Shift+T). Ilyenkor nem jön létre mentett kapcsolat; a mező megjegyzi a legutóbbiakat.

## Jelszavak és kulcs-jelmondatok

Kapcsolódáskor a jelszókérő ablakban a **Megjegyzés** pipával menthető a jelszó vagy a kulcs jelmondata. A titkot az operációs rendszer jelszótárolója őrzi, nem a program fájljai:

| Rendszer | Jelszótároló |
| --- | --- |
| Windows | DPAPI (csak a saját Windows-felhasználódnak olvasható) |
| Linux | GNOME Kulcstartó / KWallet (Secret Service) |
| macOS | Kulcskarika (Keychain) |

Ha egy Linuxos asztalon nincs kulcstartó, a program nem ment semmit, és minden belépéskor kérdez. A mentett titok a kapcsolat szerkesztőjében törölhető (*Mentett jelszó / jelmondat törlése*).

## A lista használata

- **Dupla kattintás** vagy **Enter**: csatlakozás új fülön.
- **F2**: szerkesztés, **Delete**: törlés.
- Jobb klikk: csatlakozás, kedvenc, szerkesztés, duplikálás, törlés, új kapcsolat, mappák becsukása / kinyitása, rendezés.
- Fent a **⭐ Kedvencek** és a **🕘 Legutóbbiak** (az utolsó 5) gyűjtőmappa.
- A **szűrőmező** név, cím vagy COM-port szerint szűr; a típusgombokkal csak SSH, soros vagy VNC kapcsolatok mutathatók.
- A ⊟ / ⊞ gombbal az összes mappa egyszerre becsukható vagy kinyitható. A mappák állapotát a program megjegyzi.
- A Kártyás elrendezésben a csatlakozott kapcsolatok kártyáján zöld pötty látszik.

## Saját sorrend, mappába húzás

A kapcsolatok és a mappák **húzhatók**:
- egy kapcsolatot másik kapcsolat fölé vagy alá húzva oda kerül (kék vonal mutatja, hova);
- **mappára** húzva bekerül a mappába (a mappa kiszíneződik);
- a **lista alá**, az üres részre húzva kikerül minden mappából, a lista végére;
- a mappák egymás fölé / alá húzhatók.

A Kedvencek és a Legutóbbiak gyűjtőben nem lehet húzni, és szűrés közben sem. A jobb klikkes **Rendezés név szerint** mindent (kapcsolatokat és mappákat) visszarak névsorba.

## Importálás

- **OpenSSH `~/.ssh/config`:** *Kapcsolat → Importálás ~/.ssh/config fájlból…* (másik fájl is választható). Átveszi a Host, HostName, User, Port, IdentityFile, ProxyJump és a porttovábbítás-sorokat.
- **PuTTY (Windows):** *Kapcsolat → Importálás PuTTY-ból* – kapcsolatok, soros beállítások, tunnelek, proxy. A PuTTY-ban semmi nem változik.
- **Horton SSH exportfájl:** *Kapcsolat → Importálás fájlból…*

Az átvett kapcsolatok saját mappába kerülnek („ssh config” / „PuTTY”), az eredeti fájlok nem változnak.

## Exportálás

*Kapcsolat → Exportálás…*: a kapcsolatok és a kitűzött parancsok egy fájlba menthetők, például másik gépre vagy kollégának. A jelszavak csak akkor kerülnek bele, ha kéred, és akkor egy általad megadott jelszóval titkosítva (AES-256). Részletek: [Adatok, mentés, költözés](09-adatok.md).
