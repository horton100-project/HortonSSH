# 3. Connecting

## Login

The program tries in order: private key (if set), SSH agent (if switched on), then password or keyboard-interactive / 2FA questions. After a wrong password it asks again at the next connection, even if a password was saved.

**SSH agent and `~/.ssh` keys.** If an ssh-agent is running (Windows OpenSSH agent, PuTTY Pageant, Linux / macOS ssh-agent) and the session has no key file, the program first tries the agent's keys and the usual `~/.ssh/id_ed25519`, `id_ecdsa`, `id_rsa` files. This is **off by default**, because every server would see the public part of these keys; switch it on in *Tools → Use SSH agent and ~/.ssh keys automatically*. Then it can also be switched off per session.

## Host keys

On the first connection the program shows the server key's fingerprint and connects only after you accept it. If the key later **changes**, it warns you: this may be a reinstalled server, but it may also be an interception attempt – ask the server's owner.

- Accepted keys: *Tools → 🔑 Host keys* (view, delete).
- The existing OpenSSH list can be taken over: *Tools → Import known hosts from ~/.ssh/known_hosts…*

## Jump host

In the session editor the **Jump host** is another saved session the program goes through to reach the target (like OpenSSH ProxyJump). A jump host can have its own jump host, so chains are possible. Each hop uses its own login.

## Tunnels (port forwarding)

The **Tunnels** button sets up port forwarding; tunnels start after the terminal has logged in.

| Type | What for | Example |
| --- | --- | --- |
| Fixed target (-L) | A port opens on this computer and always leads to the same place. The target is given **as seen from the server**; "localhost" means the SSH server itself. | Browser → `https://localhost:8443` → the web UI on the server (443) |
| SOCKS (-D) | A proxy into the server's network. | In the browser: SOCKS 5 proxy `localhost` and the local port |
| Remote (-R) | The other way round: a port opens on the server and leads to this computer or one reachable from here. | |

The **+ VNC**, **+ RDP**, **+ Web**, **+ SOCKS** buttons add a ready row. Local ports are reachable only on this computer (127.0.0.1).

## Proxy

A SOCKS or HTTP proxy can be set for the first hop (e.g. out of a company network).

## Keeping the connection alive, reconnecting

- **Keepalive:** every this many seconds the program signals the server so that firewalls do not drop an idle connection (0 = off).
- **Reconnect automatically:** if the network drops (not a logout and not a wrong password), the program tries again, waiting longer each time (5, 10, 20, 40, 60 seconds…), at most ten times. While waiting, **Enter** tries at once and **Esc** stops.
- By hand: *Terminal → Reconnect* (Ctrl+Shift+R), or Enter in the disconnected tab.

## Command after login, logging

- **After login:** these commands (one per line) are typed in after login, e.g. `sudo -i` or `cd /var/log`. Do not put passwords here: this is saved unencrypted.
- **Log to file:** everything the tab shows goes into a text file (also *Terminal → Log to file* while connected). Log location: *Tools → Open log folder*. The log holds everything that was on the screen – think about it on sensitive servers.

## Old devices

Old switches and routers only know weak algorithms (`diffie-hellman-group1-sha1`, `3des-cbc`). The program does not offer these by default; tick **Old device** in the session to allow them, only where really needed.

## Serial console

For a serial session set the port (a COM port on Windows, `/dev/ttyUSB…` on Linux), the speed, data bits, parity, stop bits and flow control. If you just plugged in the cable, the port list can be rescanned. Typical values: MikroTik 115200 8N1, Cisco and most switches 9600 8N1. After opening, if there is no prompt, press Enter. A **Break** can be sent from the tab's right-click menu. On Linux your user must be in the `dialout` group.
