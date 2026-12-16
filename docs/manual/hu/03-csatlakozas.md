# 3. Csatlakozás

## Bejelentkezés

A program sorban próbálkozik: privát kulcs (ha meg van adva), SSH agent (ha be van kapcsolva), majd jelszó vagy billentyűzetes / 2FA kérdések. Hibás jelszó esetén a következő kapcsolódáskor újra kérdez, akkor is, ha volt mentett jelszó.

**SSH agent és `~/.ssh` kulcsok.** Ha fut ssh-agent (Windows OpenSSH agent, PuTTY Pageant, Linux / macOS ssh-agent), és a kapcsolathoz nincs kulcsfájl, a program először az agent kulcsaival és a szokásos `~/.ssh/id_ed25519`, `id_ecdsa`, `id_rsa` fájlokkal próbál belépni. Ez **alapból ki van kapcsolva**, mert minden szerver látná ezeknek a kulcsoknak a nyilvános részét; bekapcsolás: *Eszközök → SSH agent és ~/.ssh kulcsok automatikus használata*. Utána kapcsolatonként is kikapcsolható.

## Szerverkulcsok

Az első kapcsolódáskor a program megmutatja a szerver kulcsának ujjlenyomatát, és csak jóváhagyás után kapcsolódik. Ha később a kulcs **megváltozik**, figyelmeztet: ez lehet szerver-újratelepítés, de lehet lehallgatási kísérlet is – ilyenkor kérdezd meg a szerver gazdáját.

- A jóváhagyott kulcsok: *Eszközök → 🔑 Szerverkulcsok* (megtekintés, törlés).
- Az OpenSSH meglévő listája átvehető: *Eszközök → Ismert gépek importálása ~/.ssh/known_hosts fájlból…*

## Ugrógép (jump host)

A kapcsolat szerkesztőjében az **Ugrógép** egy másik mentett kapcsolat, amelyen keresztül a program a célgépre megy (mint az OpenSSH ProxyJump). Az ugrógépnek is lehet ugrógépe, így lánc is építhető. Minden ugrásnál a saját belépési adatait használja.

## Tunnelek (porttovábbítás)

A **Tunnelek** gombbal porttovábbítás állítható be; a terminál belépése után indulnak el.

| Típus | Mire jó | Példa |
| --- | --- | --- |
| Fix cél (-L) | Ezen a gépen megnyílik egy port, és mindig ugyanoda visz. A célgépet a **szerver felől** kell megadni; a „localhost” magát az SSH-szervert jelenti. | Böngésző → `https://localhost:8443` → a szerveren futó webfelület (443) |
| SOCKS (-D) | Proxy a szerver hálózatába. | Böngészőben SOCKS 5 proxy: `localhost` és a helyi port |
| Távoli (-R) | Fordított irány: a szerveren nyílik port, és erre a gépre vagy innen elérhető gépre visz. | |

A **+ VNC**, **+ RDP**, **+ Web**, **+ SOCKS** gombok kész sort adnak. A helyi portok csak ezen a gépen érhetők el (127.0.0.1).

## Proxy

Az első ugráshoz SOCKS vagy HTTP proxy is megadható (például céges hálózatból kifelé).

## Kapcsolat életben tartása, újracsatlakozás

- **Keepalive:** ennyi másodpercenként a program jelez a szervernek, hogy a tűzfalak ne bontsák a tétlen kapcsolatot (0 = ki).
- **Automatikus újracsatlakozás:** ha a hálózat megszakad (nem kilépés és nem hibás jelszó miatt), a program újra próbálkozik egyre hosszabb várakozással (5, 10, 20, 40, 60 másodperc…), legfeljebb tízszer. Várakozás közben az **Enter** azonnal újrapróbál, az **Esc** leállítja.
- Kézi újracsatlakozás: *Terminál → Újracsatlakozás* (Ctrl+Shift+R), vagy Enter a megszakadt fülön.

## Belépés utáni parancs, naplózás

- **Belépés után:** ezek a parancsok (soronként egy) belépés után automatikusan beíródnak, például `sudo -i` vagy `cd /var/log`. Jelszót ide ne írj: ez titkosítás nélkül mentődik.
- **Naplózás fájlba:** a fül teljes kimenete egy szövegfájlba kerül (*Terminál → Naplózás fájlba* menet közben is). A naplók helye: *Eszközök → Naplómappa megnyitása*. A napló mindent tartalmaz, ami a képernyőn megjelent – érzékeny szerveren gondold meg.

## Régi eszközök

Régi switchek, routerek csak gyenge algoritmusokat ismernek (`diffie-hellman-group1-sha1`, `3des-cbc`). Ezeket a program alapból nem ajánlja fel; a kapcsolatnál a **Régi eszköz** pipával engedhetők, csak ott, ahol tényleg kell.

## Soros konzol

Soros kapcsolatnál megadható a port (Windowson COM-port, Linuxon `/dev/ttyUSB…`), a sebesség, az adatbitek, a paritás, a stopbitek és az átvitelvezérlés. Ha most dugtad be a kábelt, a portlista újraolvasható. Tipikus értékek: MikroTik 115200 8N1, Cisco és a legtöbb switch 9600 8N1. Megnyitás után, ha nincs prompt, nyomj Entert. A **Break** jel a fül jobb klikkes menüjéből küldhető. Linuxon a felhasználónak a `dialout` csoportban kell lennie.
