# 11. Szerverbeállítási tippek

Rövid receptek a leggyakoribb szerverekhez. Rendszergazdai jog kell hozzájuk; éles rendszeren előbb tesztkörnyezetben próbáld ki.

## OpenSSH (Ubuntu / Debian)

Telepítés és indítás:
```
sudo apt install -y openssh-server
sudo systemctl enable --now ssh
sudo ufw allow 22/tcp
```

Egyszerű, jól átlátható `/etc/ssh/sshd_config` (az eredetit előtte mentsd el: `sudo cp /etc/ssh/sshd_config /etc/ssh/sshd_config.default`):
```
Port 22
PermitRootLogin no
PasswordAuthentication yes
PubkeyAuthentication yes
KbdInteractiveAuthentication no
UsePAM yes
AllowTcpForwarding yes
X11Forwarding no
PrintMotd no
AcceptEnv LANG LC_*
Subsystem sftp /usr/lib/openssh/sftp-server
```
Ellenőrzés és újraindítás:
```
sudo mkdir -p /run/sshd
sudo sshd -t && sudo systemctl restart ssh
```

- Az `AllowTcpForwarding yes` a tunnelekhez és a VNC-alagúthoz kell, a `Subsystem sftp` a fájlpanelhez.
- A root közvetlenül nem léphet be: saját felhasználóval lépj be, és `sudo -i`.
- Kulcsos belépésre átállva a `PasswordAuthentication no` biztonságosabb.
- Ha nem lehet belépni: `sudo journalctl -u ssh -n 20 --no-pager`.

## TightVNC (Windows)

- Telepítéskor add meg a **jelszót** (legfeljebb 8 karakter számít).
- A fájlátvitel a szerver beállításaiban engedélyezhető; alapból be van kapcsolva.
- Alapport: 5900. A Windows tűzfalán engedélyezni kell (a telepítő általában megteszi).
- Ha a kép fekete: a gépen valaki **RDP-n** van bejelentkezve, vagy a laptop fedele le van csukva. RDP után a munkamenetet vissza lehet adni a konzolnak (rendszergazdai parancssorban; a számot a `query session` mutatja):
  ```
  tscon <munkamenet-szám> /dest:console
  ```

## UltraVNC (Windows)

A beállítások a tálcaikonon jobb klikk → **Admin Properties** (vagy a Start menüben a *UltraVNC Server Settings*, rendszergazdaként):

- **VNC Password:** add meg (legfeljebb 8 karakter); a *View-Only Password* legyen más.
- **Require MS Logon:** kapcsold ki – a beépített néző és a fájlátvitel VNC-jelszóval működik.
- **Ports:** ha mellette TightVNC is fut, adj neki másik portot (például 5901), az *Auto* helyett.
- **File Transfer → Enable:** legyen bepipálva.
- Szolgáltatásként futtatva a beállítás után indítsd újra: `Restart-Service uvnc_service`.
- A fájlátvitelt az UltraVNC csak akkor engedi, ha a gépen **bejelentkezett, nem zárolt** felhasználó van.
- Gyorsabb kép: *Max CPU* 100, *Poll Full Screen* és (ha van) Desktop Duplication be, *Capture Alpha-Blending* ki.

## TigerVNC (Linux)

XFCE-asztallal (könnyű, jól működik VNC-n):
```
sudo apt install -y tigervnc-standalone-server xfce4
vncpasswd
vncserver -localhost yes -xstartup startxfce4 :2
```

- A `:2` kijelző a **5902**-es port.
- `-localhost yes`: csak a gép maga éri el – ilyenkor a Horton SSH-ban add meg az SSH-kapcsolatot, pipáld be az alagutat, címnek `localhost`, port 5902. Ez a biztonságos és ajánlott mód.
- `-localhost no`: a hálózatról is elérhető, de titkosítatlanul.
- Leállítás: `vncserver -kill :2`.
- A TigerVNC-nek nincs saját fájlátvitele: a fájlokhoz az SSH-kapcsolat kell (SFTP).

## RealVNC Server

A beépített néző a RealVNC saját titkosítását nem ismeri. A szerveren (*Options → Security*):
- **Encryption:** *Prefer on* vagy *Prefer off* (ne *Always on* / *Always maximum*);
- **Authentication:** *VNC password*.

Így a bejelentkezés titkosított, a kép nem – ezért nyílt hálózaton SSH-alagúton át használd.

## Windows tűzfal (bármelyik VNC-hez)

Ha a port nem érhető el (rendszergazdai PowerShell, a portot igazítsd):
```
New-NetFirewallRule -DisplayName "VNC 5900" -Direction Inbound -Protocol TCP -LocalPort 5900 -Action Allow
```
Annak ellenőrzése, hogy a szerver figyel-e: `netstat -ano | findstr LISTENING | findstr ":59"`
