# 5. Fájlok (SFTP)

A **Fájlok** panel a terminál mellett nyílik meg: *Terminál → 📁 Fájlok (SFTP)*, a fül menüjéből, vagy Ctrl+Shift+E. Saját SFTP-kapcsolatot nyit ugyanazon az úton (ugrógépekkel együtt), a terminál belépési adataival; kétlépcsős belépésnél a kódot újra kéri. VNC-füleken a fájlpanel másképp működik, lásd: [VNC](06-vnc.md#fájlok).

## Böngészés

- Fent: ⬆ egy szinttel feljebb, 🏠 kezdőmappa, ⟳ frissítés, és az útvonal mező (írd be, Enter).
- **A** gomb: automatikus frissítés – a mappát a program magától újraolvassa (SFTP-n 5, VNC-n 15 másodpercenként), csak akkor építi újra a listát, ha változott.
- Dupla kattintás: mappába lép, fájlt letölt.

## Feltöltés

- **⬆ Fájlok feltöltése…** és **⬆ Mappa feltöltése…** gomb, vagy fájlokat / mappákat **ráhúzol a panelre** a fájlkezelőből.
- Mappák teljes tartalmukkal mennek (a hivatkozásokat, junctionöket kihagyja, hogy ne kerüljön végtelen körbe).
- Ha már van ilyen nevű elem, egyszer megkérdezi: felülírja, kihagyja, vagy mégse.

## Letöltés

- Egy fájl: mentés-ablak, szabadon választható névvel.
- Több elem vagy mappa: célmappát kérdez, ott ütközés esetén egyszer rákérdez a felülírásra.
- A fájl előbb `.part` néven íródik, és csak a végén kapja meg a nevét – megszakítás után nem marad félkész fájl a valódi néven.
- A távoli neveket a program biztonságos helyi névre alakítja (tiltott karakterek, Windows foglalt nevei, láthatatlan irányváltó karakterek).
- Mappaletöltésnél legfeljebb 40 szint mélységig és 200 000 elemig megy; a hivatkozásokat kihagyja.

## Egyéb műveletek

**＋ Új mappa…**, **Átnevezés…** (F2), **Törlés** (Del), jobb klikkel is. Mappát csak üresen töröl – rekurzív törlést szándékosan nem végez.

## Megszakítás

Hosszú műveletnél a **Megszakítás** gomb leállítja. Ha a szerver 5 másodpercen belül nem áll le, a program bontja a fájlkapcsolatot; az **Újracsatlakozás** gombbal újra megnyitható.
