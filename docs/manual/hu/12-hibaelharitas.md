# 12. Hibaelhárítás

## Indítás

**Windows: „ismeretlen kiadó” figyelmeztetés.** A program még nincs Windows-tanúsítvánnyal aláírva: *További információ → Futtatás mindenképp*. A letöltés eredetisége a `.sig` aláírással és a GitHub-eredettel ellenőrizhető ([Telepítés](01-telepites.md#a-letöltött-fájl-ellenőrzése)).

**Windows: üres ablak vagy hiba a terminál helyén.** Hiányzik a Microsoft Edge WebView2 Runtime – a Microsoft oldaláról telepíthető.

**Linux: nem indul, WebKit-hiba.** `sudo apt install libwebkit2gtk-4.1-0` (Fedora: `webkit2gtk4.1`, Arch: `webkit2gtk-4.1`).

**macOS: „sérült” vagy nem nyitható meg.** `xattr -dr com.apple.quarantine ~/HortonSSH`

## SSH

**„Permission denied” vagy nem fogadja a jelszót.**
- Rootként sok szerver nem enged jelszóval belépni: saját felhasználóval lépj be, majd `sudo -i`.
- A szerveren a jelszavas belépés ki lehet kapcsolva (`PasswordAuthentication no`) – lásd [OpenSSH](11-szerverek.md#openssh-ubuntu--debian).
- A szerver naplója megmondja az okát: `sudo journalctl -u ssh -n 20 --no-pager`.

**Nem csatlakozik, időtúllépés.** Tűzfal vagy rossz cím/port. Windowson ellenőrizhető: `Test-NetConnection <cím> -Port 22`.

**„A szerver kulcsa megváltozott” figyelmeztetés.** Ha a szervert újratelepítették, a régi kulcs törölhető az *Eszközök → 🔑 Szerverkulcsok* ablakban. Ha nem tudsz ilyesmiről, ne kapcsolódj, és kérdezd meg a szerver gazdáját.

**Régi switch / router: „no matching key exchange / cipher”.** A kapcsolatnál pipáld be a *Régi eszköz* lehetőséget.

**Belépés után a terminál nem az aljára görget.** A 0.5.1 óta a program belépés után újraméretez és legörget; ha mégis előfordul, egy fülváltás vagy az ablak átméretezése rendbe teszi. Jelezd, melyik rendszeren történt.

**A mentett jelszót nem kéri, de nem is jut be.** Ha a mentett jelszó elavult, a program a következő kapcsolódáskor újra kérdez. A mentett titok a kapcsolat szerkesztőjében törölhető.

## Tunnelek

**A helyi port foglalt.** Egy másik program (vagy egy másik tunnel) már használja: válassz másik helyi portot.

**A tunnel nem működik, de a terminál igen.** A szerveren tiltva lehet a porttovábbítás (`AllowTcpForwarding no`). A célgépet a **szerver felől** kell megadni (a „localhost” magát a szervert jelenti).

## VNC

**„Csatlakozás…” és nem történik semmi, vagy „visszautasította a kapcsolatot”.**
- Ellenőrizd a címet és a portot (TigerVNC `:2` = 5902). A „visszautasította” azt jelenti, hogy a gép elérhető, de azon a porton semmi nem figyel.
- Fut-e a szerver, és figyel-e a hálózatra: Windowson `netstat -ano | findstr LISTENING | findstr ":59"`; TigerVNC-nél a `-localhost yes` csak alagúton át érhető el.
- Részletek: *Eszközök → VNC hibanapló (vnc-debug.log)*, majd újra csatlakozás.

**Fekete kép (Windows).** A gépen RDP-munkamenet fut, vagy a laptop fedele le van csukva / a kijelző ki van kapcsolva. RDP után: `tscon <szám> /dest:console` ([TightVNC](11-szerverek.md#tightvnc-windows)). Lecsukott fedélnél a VNC-szerver nem tud képet rögzíteni.

**Lassú, szaggatott kép (UltraVNC).** Zárolt képernyőnél vagy lecsukott fedélnél az UltraVNC lassú módszerre vált. Egyébként: *Max CPU* 100, *Poll Full Screen* be, *Capture Alpha-Blending* ki; a Horton SSH-ban próbáld a *Lassú kapcsolat* képminőséget.

**„Hibás jelszó” UltraVNC-nél, pedig jó.** Szolgáltatásként futva más beállításfájlt olvashat: add meg újra az Admin Properties-ben, majd `Restart-Service uvnc_service`. A jelszóból csak az első 8 karakter számít. MS-Logon bekapcsolva Windows-felhasználó kell.

**RealVNC: „Unsupported security types”.** A szerveren *Encryption: Prefer on* vagy *Prefer off*, *Authentication: VNC password* ([RealVNC](11-szerverek.md#realvnc-server)).

**„Ez a VNC-szerver nem kínál fájlátvitelt”.** TigerVNC, RealVNC és a Linuxos szerverek nem tudnak fájlt átvinni: add meg a kapcsolatnál az SSH-kapcsolatot, akkor SFTP-n megy.

**UltraVNC: „nem engedi a fájlátvitelt”.** Admin Properties → *File Transfer → Enable*; a gépen legyen bejelentkezett, nem zárolt felhasználó; a távoli egér és billentyűzet ne legyen letiltva.

**A képre húzott fájl rossz mappába ment.** A kapcsolat szerkesztésénél a *Célmappa* mezőben állítható (üresen automatikus).

## Fájlpanel

**„A fájlkezelő a terminál belépési adatait használja”.** Előbb lépj be a terminálban, utána nyomd meg az *Újracsatlakozás* gombot a panelen.

**Mappát nem töröl.** Szándékosan csak üres mappát töröl.

**Letöltés megállt: „túl mélyen ágazik”.** A mappában valószínűleg önmagára mutató hivatkozás (link vagy Windows-junction) van: válassz kisebb mappát.

## AI-segéd

**Nem küldi el a kérdést `http` címre.** A program az API-kulcsot titkosítatlan `http`-n csak a saját gépre vagy belső hálózati címre küldi: használj `https`-t.

## Hibajelzés

Hibát a [GitHub Issues](https://github.com/horton100-project/HortonSSH/issues) oldalon lehet jelezni. Hasznos tudni: a program verziója (*Súgó → Névjegy*), az operációs rendszer, a pontos hibaüzenet, és VNC-nél a `vnc-debug.log` vonatkozó része. Jelszót, kulcsot, belső címeket ne másolj be.
