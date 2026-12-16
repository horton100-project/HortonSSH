# 10. Security

What the program stores where, what is encrypted and what is not, and what to set in a company environment.

## What is stored where

| Data | Where | Protection |
| --- | --- | --- |
| Passwords, key passphrases, proxy password, VNC password, AI API key | The system password store (Windows DPAPI, GNOME Keyring / KWallet, macOS Keychain) | Encrypted by the operating system, tied to your user |
| Sessions, commands, settings, host keys | [Data folder](09-data.md#data-folder) | Readable only by your user; no passwords in them |
| Commands after login | `sessions.json` | **Not encrypted** – no passwords here |
| Terminal logs | Log folder | Not encrypted; everything that was on the screen |
| Export file with passwords | Where you save it | AES-256-GCM, key from your password with PBKDF2-SHA256 (600 000 rounds) |
| Saved AI conversation (`.hortonai`) | Where you save it | Encrypted the same way, with the password you give |
| VNC debug log | Data folder | Only when on; no passwords or screen content |

The program sends **no telemetry**. It goes online by itself only to check for updates (GitHub), and only if you allowed it on the first start.

## What is encrypted on the network

| Connection | Encrypted? |
| --- | --- |
| SSH, SFTP, tunnels | Yes (SSH) |
| VNC through an SSH tunnel | Yes (SSH) |
| VNC without a tunnel | **No** – picture, keys, clipboard; the program warns once per session |
| The VNC server's own file transfer (TightVNC, UltraVNC) | **No** – the file panel says so |
| AI assistant | Depends on the provider's address: `https` yes, `http` no (the key goes over `http` only to internal addresses) |
| Serial console | A cable; no network involved |

## Built-in protection

- **Host keys:** accepted on the first connection, warning when a key changes.
- **Weak algorithms** (`diffie-hellman-group1-sha1`, `3des-cbc`) only when allowed per session.
- **SSH agent / `~/.ssh` keys** used automatically only if switched on (off by default).
- **Pasting:** hidden control characters removed, question before pasting several lines, always a question when typing into several tabs.
- **Links:** only `http` / `https`, after asking, in the system browser.
- **AI assistant:** off by default; only selected text goes out, masked, with a preview; never runs commands; can be blocked per session.
- **VNC:** the remote clipboard comes over only while the tab is in front; size and depth limits against faulty or malicious servers; misleading file names (with invisible direction characters) filtered.
- **Updates:** the built-in updater installs only releases signed with the maintainer's own key – getting into the GitHub account or the build server alone is not enough for a fake update.
- **Restore:** before restoring a backup, risky content (e.g. commands after login) is shown.

## Recommended settings in a company environment

1. **Passwords:** save them only on a computer protected by a screen lock and your own user account. With key login, protect the key with a passphrase.
2. **SSH agent:** switch it on only if you know which servers your keys may go to; switch it off per session where not needed.
3. **Host key change:** never accept it as routine – ask the server's owner.
4. **VNC:** only through an SSH tunnel or a VPN. When you reach it through a tunnel, let the VNC server listen only on its own computer (`localhost`).
5. **AI assistant:** according to your company's rules; block it per session on sensitive servers; keep secret masking on, and if needed user name, IP and host name masking too.
6. **Log to file:** think twice on sensitive servers – the log holds everything shown, unencrypted.
7. **Command after login:** never put a password in it.
8. **Backups:** put them on another drive or a synced folder; backups hold no passwords.
9. **Export file:** if it holds passwords, give it a strong, unique password, and do not send the password through the same channel as the file.
10. **Old device algorithms:** allow them only for the sessions that really need them.
