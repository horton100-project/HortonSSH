# 10. Biztonság

Ez a fejezet azt írja le, mit hol tárol a program, mi titkosított és mi nem, és mit érdemes beállítani céges környezetben.

## Mit hol tárol

| Adat | Hol | Védelem |
| --- | --- | --- |
| Jelszavak, kulcs-jelmondatok, proxyjelszó, VNC-jelszó, AI API-kulcs | A rendszer jelszótárolója (Windows DPAPI, GNOME Kulcstartó / KWallet, macOS Kulcskarika) | Az operációs rendszer titkosítja, a saját felhasználódhoz kötve |
| Kapcsolatok, parancsok, beállítások, szerverkulcsok | [Adatmappa](09-adatok.md#adatmappa) | A fájlok csak a saját felhasználódnak olvashatók; jelszót nem tartalmaznak |
| Belépés utáni parancsok | `sessions.json` | **Nem titkosított** – ide ne írj jelszót |
| Terminálnaplók | Naplómappa | Nem titkosított; mindent tartalmaznak, ami a képernyőn megjelent |
| Exportfájl jelszavakkal | Ahova mented | AES-256-GCM, a megadott jelszóból PBKDF2-SHA256 (600 000 kör) |
| Mentett AI-beszélgetés (`.hortonai`) | Ahova mented | Ugyanígy titkosítva, a megadott jelszóval |
| VNC hibanapló | Adatmappa | Csak bekapcsolva; jelszót és képtartalmat nem ír |

A program **telemetriát nem küld**. Magától csak a frissítéskereséshez megy a netre (GitHub), és csak ha első indításkor engedélyezted.

## Mi titkosított a hálózaton

| Kapcsolat | Titkosított? |
| --- | --- |
| SSH, SFTP, tunnelek | Igen (SSH) |
| VNC SSH-alagúton | Igen (SSH) |
| VNC alagút nélkül | **Nem** – kép, leütések, vágólap; a program kapcsolatonként egyszer figyelmeztet |
| VNC-szerver saját fájlátvitele (TightVNC, UltraVNC) | **Nem** – a fájlpanel jelzi |
| AI-segéd | A szolgáltató címétől függ: `https` igen, `http` nem (a kulcsot `http`-n csak belső címre küldi) |
| Soros konzol | Kábel, a hálózatot nem érinti |

## Beépített védelmek

- **Szerverkulcsok:** első kapcsolódáskor jóváhagyás, kulcsváltozáskor figyelmeztetés.
- **Gyenge algoritmusok** (`diffie-hellman-group1-sha1`, `3des-cbc`) csak kapcsolatonkénti engedéllyel.
- **SSH agent / `~/.ssh` kulcsok** automatikus használata alapból ki van kapcsolva.
- **Beillesztés:** rejtett vezérlőkarakterek kiszűrése, többsoros beillesztés előtti kérdés, több fülre gépelésnél mindig kérdés.
- **Linkek:** csak `http` / `https`, rákérdezéssel, a rendszer böngészőjében.
- **AI-segéd:** alapból ki; csak a kijelölt szöveg megy ki, maszkolva, előnézettel; soha nem futtat parancsot; kapcsolatonként tiltható.
- **VNC:** a távoli vágólap csak elöl lévő fülnél jön át; a hibásan vagy rosszindulatúan viselkedő szerverek ellen méret- és mélységkorlátok; a becsapós (láthatatlan irányváltó karakteres) fájlnevek szűrése.
- **Frissítés:** a beépített frissítő csak a fejlesztő saját kulcsával aláírt kiadást telepíti – a GitHub-fiók vagy a fordító szerver megszerzése önmagában nem elég egy hamis frissítéshez.
- **Visszaállítás:** biztonsági mentés visszaállítása előtt a kockázatos tartalmat (például belépés utáni parancsokat) megmutatja.

## Ajánlott beállítások céges környezetben

1. **Jelszavak:** csak ott mentsd, ahol a gép zárolt képernyővel és saját felhasználóval védett. Kulcsos belépésnél a kulcsot jelmondattal védd.
2. **SSH agent:** csak akkor kapcsold be, ha tudod, mely szerverekre mehetnek a kulcsaid; ahol nem kell, kapcsold ki kapcsolatonként.
3. **Szerverkulcs-változás:** soha ne fogadd el rutinból – kérdezd meg a szerver gazdáját.
4. **VNC:** csak SSH-alagúton vagy VPN-en. A VNC-szerver csak a saját gépének (`localhost`) figyeljen, ha alagúton éred el.
5. **AI-segéd:** a céged szabályai szerint; érzékeny szervereken tiltsd le kapcsolatonként; hagyd bekapcsolva a titkok maszkolását, és ha kell, a felhasználónevekét, IP-címekét és gépnevekét is.
6. **Naplózás fájlba:** érzékeny szervereken gondold meg – a napló minden képernyőn megjelent adatot tartalmaz, titkosítás nélkül.
7. **Belépés utáni parancs:** soha ne tegyél bele jelszót.
8. **Biztonsági mentés:** tedd másik meghajtóra vagy szinkronizált mappába; a mentés jelszót nem tartalmaz.
9. **Exportfájl:** ha jelszavakat is tartalmaz, erős, egyedi jelszót adj neki, és ne küldd ugyanazon a csatornán, mint a jelszót.
10. **Régi eszköz algoritmusok:** csak azoknál a kapcsolatoknál engedd, ahol tényleg kell.
