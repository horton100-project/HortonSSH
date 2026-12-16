# 11. Server setup tips

Short recipes for the most common servers. They need administrator rights; on production systems try them in a test environment first.

## OpenSSH (Ubuntu / Debian)

Install and start:
```
sudo apt install -y openssh-server
sudo systemctl enable --now ssh
sudo ufw allow 22/tcp
```

A simple, clear `/etc/ssh/sshd_config` (save the original first: `sudo cp /etc/ssh/sshd_config /etc/ssh/sshd_config.default`):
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
Check and restart:
```
sudo mkdir -p /run/sshd
sudo sshd -t && sudo systemctl restart ssh
```

- `AllowTcpForwarding yes` is needed for tunnels and the VNC tunnel, `Subsystem sftp` for the file panel.
- root cannot log in directly: log in with your own user, then `sudo -i`.
- Once you use key login, `PasswordAuthentication no` is safer.
- If login fails: `sudo journalctl -u ssh -n 20 --no-pager`.

## TightVNC (Windows)

- Set the **password** when installing (only the first 8 characters count).
- File transfer can be allowed in the server's settings; it is on by default.
- Default port: 5900. It must be allowed in the Windows firewall (the installer usually does it).
- Black picture: someone is logged in on the computer **over RDP**, or the laptop's lid is closed. After RDP the session can be given back to the console (administrator command prompt; `query session` shows the number):
  ```
  tscon <session number> /dest:console
  ```

## UltraVNC (Windows)

Settings: right click on the tray icon → **Admin Properties** (or *UltraVNC Server Settings* in the Start menu, as administrator):

- **VNC Password:** set it (at most 8 characters); the *View-Only Password* should be different.
- **Require MS Logon:** switch it off – the built-in viewer and the file transfer use the VNC password.
- **Ports:** if TightVNC runs too, give UltraVNC another port (e.g. 5901) instead of *Auto*.
- **File Transfer → Enable:** ticked.
- Running as a service, restart it after changes: `Restart-Service uvnc_service`.
- UltraVNC allows file transfer only while a user is **logged in and the screen is not locked**.
- Faster picture: *Max CPU* 100, *Poll Full Screen* and (if available) Desktop Duplication on, *Capture Alpha-Blending* off.

## TigerVNC (Linux)

With the XFCE desktop (light, works well over VNC):
```
sudo apt install -y tigervnc-standalone-server xfce4
vncpasswd
vncserver -localhost yes -xstartup startxfce4 :2
```

- Display `:2` is port **5902**.
- `-localhost yes`: only the computer itself can reach it – in Horton SSH set the SSH connection, tick the tunnel, address `localhost`, port 5902. This is the safe and recommended way.
- `-localhost no`: reachable from the network, but unencrypted.
- Stop: `vncserver -kill :2`.
- TigerVNC has no file transfer of its own: files need the SSH connection (SFTP).

## RealVNC Server

The built-in viewer does not know RealVNC's own encryption. On the server (*Options → Security*):
- **Encryption:** *Prefer on* or *Prefer off* (not *Always on* / *Always maximum*);
- **Authentication:** *VNC password*.

The login is then encrypted, the picture is not – so on an open network use it through an SSH tunnel.

## Windows firewall (any VNC server)

If the port cannot be reached (administrator PowerShell, adjust the port):
```
New-NetFirewallRule -DisplayName "VNC 5900" -Direction Inbound -Protocol TCP -LocalPort 5900 -Action Allow
```
To check that the server listens: `netstat -ano | findstr LISTENING | findstr ":59"`
