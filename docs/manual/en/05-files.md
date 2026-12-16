# 5. Files (SFTP)

The **Files** panel opens next to the terminal: *Terminal → 📁 Files (SFTP)*, from the tab's menu, or Ctrl+Shift+E. It opens its own SFTP connection over the same route (jump hosts too), with the terminal's login; with two-factor login the code is asked again. In VNC tabs the file panel works differently, see [VNC](06-vnc.md#files).

## Browsing

- At the top: ⬆ one level up, 🏠 start folder, ⟳ refresh, and the path box (type, Enter).
- **A** button: automatic refresh – the program reads the folder again by itself (every 5 seconds over SFTP, every 15 over VNC) and rebuilds the list only if something changed.
- Double click: open a folder, download a file.

## Upload

- **⬆ Upload files…** and **⬆ Upload folder…** buttons, or **drag** files / folders from the file manager **onto the panel**.
- Folders go with all their content (links and junctions are skipped, so there is no endless loop).
- If something with the same name exists, it asks once: overwrite, skip, or cancel.

## Download

- One file: a save dialog, any name.
- Several items or folders: asks for a target folder, and asks once about overwriting there.
- A file is first written as `.part` and gets its name only at the end – after a cancel no half file is left under the real name.
- Remote names become safe local names (forbidden characters, Windows reserved names, invisible direction characters).
- Folder downloads go at most 40 levels deep and 200 000 entries; links are skipped.

## Other actions

**＋ New folder…**, **Rename…** (F2), **Delete** (Del), also with right click. Folders are deleted only when empty – no recursive delete, on purpose.

## Permissions (chmod)

The **🔒 Permissions…** button or a right click sets read, write and execute rights of the selected files and folders – for the owner, the group and others, with tick boxes or the usual number (e.g. `755`). No separate `chmod` command in the terminal needed.

- **For folders** you can tick *Also everything inside the folders* – then every subfolder and file gets it too. Folders and files get separate settings (typically folders `755`, files `644`, so the files are not executable).
- Links are skipped, because chmod would change the file they point to.
- The special bits (setuid, setgid, sticky) are kept.
- You can only change your own files (or any as root) – that is the server's rule.
- Not available over a VNC server's own file transfer (TightVNC, UltraVNC); the button is hidden there.

## Cancel

The **Cancel** button stops a long job. If the server does not stop within 5 seconds, the program closes the file connection; **Reconnect** opens it again.
