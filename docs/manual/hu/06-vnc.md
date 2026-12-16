# 6. VNC távoli asztal

A Horton SSH beépített VNC-nézővel rendelkezik: a távoli asztal saját fülön nyílik, külön program telepítése nélkül. Működik TightVNC, UltraVNC, TigerVNC, RealVNC és más VNC-szerverekkel (a képet a nyílt forráskódú noVNC rajzolja).

## Új VNC-kapcsolat

*+ Új kapcsolat* → típus: **VNC**.

| Mező | Jelentés |
| --- | --- |
| Cím, port | A VNC-szerver; alapból 5900 (TigerVNC-nél a `:2` kijelző = 5902). |
| Felhasználó | Csak ha a szerver kéri (RealVNC rendszer-bejelentkezés, Mac). |
| Jelszó | A VNC-jelszó; elmenthető, a rendszer jelszótárolójába kerül. |
| SSH-kapcsolat | Egy mentett SSH-kapcsolat **ugyanarra a gépre**: ezen át megy a fájlpanel, és ha bepipálod, maga a VNC is. |
| A VNC ezen az SSH-kapcsolaton át menjen | Titkosított alagút. Ilyenkor a címben a gépet **az SSH-szerver felől** kell megadni – ha a VNC-szerver ugyanazon a gépen fut, `localhost`. |
| Célmappa | Ide kerülnek a képre húzott fájlok (például `/C:/Users/név/Desktop`). Üresen a program maga keresi meg a távoli Asztalt. |
| Képminőség | Helyi hálózat (legjobb kép), Kiegyensúlyozott, Lassú kapcsolat (VPN, mobilnet), Egyéni (JPEG-minőség és tömörítés csúszkával). |
| Csak nézés (indításkor) | Csatlakozáskor ne lehessen kattintani és gépelni. |
| Távoli felbontás a fülhöz | A szerver (ha tudja) a fül méretére állítja a felbontást. |
| Vágólap tiltása | Egyik irányba sem megy át a vágólap. |
| Megosztott munkamenet | A már csatlakozott nézők kapcsolatban maradnak. |

## Az eszköztár

A fül tetején ikonos gombok; ha a fül keskeny, csak az ikonok látszanak (a súgó mindig kiírja a nevüket):

| Gomb | Mire jó |
| --- | --- |
| Ctrl+Alt+Del | Elküldi a távoli gépnek (például bejelentkezéshez). |
| Méretezés | A kép a fülhöz igazodik, vagy eredeti méretben görgethető. |
| Felbontás | Távoli felbontás a fül méretéhez (ha a szerver tudja). |
| Képminőség | Menü a négy beállítással; a választást a kapcsolathoz megjegyzi. |
| Csak nézés | Menet közben ki- és bekapcsolható. |
| Fájlok | A fájlpanel (lásd lent). |
| Vágólap küldése | A saját vágólapod szövegét elküldi a távoli gépre. |
| Képernyőkép | PNG-be menti a távoli képet. |
| Teljes képernyő | Csak a távoli asztal tölti ki a képernyőt; újra megnyomva vissza. |

**Vágólap:** amit a távoli gépen kimásolsz, a saját vágólapodra kerül – de csak akkor, ha a VNC-fül van elöl és a programablak aktív, hogy a távoli gép ne írhassa át észrevétlenül, amit máshová illesztesz be.

## Fájlok

Két úton megy fájl a távoli gépre és vissza:

| Szerver | Hogyan | Kell hozzá |
| --- | --- | --- |
| TightVNC 2.x (Windows) | A VNC-szerver saját fájlátvitelén | Csak a VNC-port; a szerver beállításaiban engedélyezett fájlátvitel |
| UltraVNC (Windows) | A VNC-szerver saját fájlátvitelén | Csak a VNC-port; engedélyezett fájlátvitel, bejelentkezett, nem zárolt felhasználó |
| Bármi (Linux is) | SFTP-n | A kapcsolatnál megadott SSH-kapcsolat |

A program magától felismeri, melyik fut a túloldalon. Ha van megadva SSH-kapcsolat, mindig az SFTP-t használja.

- **Fogd és vidd:** fájlokat és mappákat a fájlkezelőből a VNC-képre húzva a távoli **Asztalra** kerülnek. Kék keret jelzi, hogy elengedheted; a fájlpanel kinyílik, és ott látszik a folyamat (megszakítható).
- Melyik Asztal: ha egy valódi felhasználó van a gépen, az övé (a OneDrive-ba áthelyezett Asztalt is felismeri; UltraVNC-nél a szerver maga mondja meg). Ha nem egyértelmű, egyszer megkérdezi, és a kapcsolathoz megjegyzi (a *Célmappa* mezőben módosítható).
- **Fájlpanel:** böngészés, feltöltés, letöltés, új mappa, átnevezés, törlés – ugyanúgy, mint SFTP-nél ([Fájlok](05-fajlok.md)).

## Titkosítás

A VNC-protokoll **alapból nem titkosít**: SSH-alagút nélkül a kép, minden leütés (a távoli gépen beírt jelszavak is) és az átvitt fájlok titkosítatlanul mennek a hálózaton, a VNC-jelszó pedig egy lehallgatott bejelentkezésből kitalálható. Ez minden VNC-programra igaz, nem a Horton SSH sajátja.

- A program kapcsolatonként **egyszer figyelmeztet** (ha a cím változik, újra), a fájlpanel tetején pedig narancssárga sor jelzi a titkosítatlan fájlátvitelt.
- Biztonságos megoldás: SSH-kapcsolat + alagút, vagy megbízható hálózat / VPN.
- A saját gépre (`localhost`) nem figyelmeztet.

## Újracsatlakozás, hibakeresés

- Ha a kapcsolat megszakad, a program magától újrapróbálkozik (ha a kapcsolatnál be van kapcsolva az automatikus újracsatlakozás), akkor is, ha a szerver épp újraindul. Az **Újracsatlakozás** gomb azonnal próbál.
- Hibakereséshez: *Eszközök → VNC hibanapló (vnc-debug.log)*. Bekapcsolva a `vnc-debug.log` fájlba írja, mi történik csatlakozáskor (jelszó és képtartalom nélkül); minden indításkor új napló kezdődik.

Szerveroldali beállítások: [Szerverbeállítási tippek](11-szerverek.md). Gyakori hibák: [Hibaelhárítás](12-hibaelharitas.md#vnc).
