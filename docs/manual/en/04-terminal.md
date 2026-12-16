# 4. The terminal

## Tabs

Every session opens in its own tab. The tab's right-click menu: reconnect, duplicate (another tab to the same machine), rename, color, files, AI assistant, search, split view, close other tabs or all tabs.

- Tabs can be reordered by **dragging**, or with Ctrl+Shift+PageUp / PageDown.
- Switching: Ctrl+Tab, Ctrl+Shift+Tab.
- When closing several tabs and some are connected, the program asks once.

## Split view

*Terminal → Split right / Split down* (Ctrl+Shift+S): two terminals side by side or one above the other in one tab. If you open the same machine, the second terminal shares the connection (no new login, a second shell). Another saved session can be chosen too. Side by side, opening the file panel of the right terminal takes its room from both terminals in proportion.

## Typing into several tabs

*Terminal → Type into several tabs* (Ctrl+Shift+B): every key goes to all marked tabs – e.g. the same command on several servers. While it is on, pasting always asks first, because it may run in every marked tab.

## Clipboard

PuTTY-like:
- **select = copy**;
- **right click = paste**;
- with keys: Ctrl+Shift+C and Ctrl+Shift+V (so Ctrl+C stays with the shell).

**Safety checks when pasting:**
- Hidden control characters (e.g. ESC) are removed and you are told, because they could make an innocent-looking paste run a command.
- Before pasting **several lines** the program asks, because most shells run the lines at once. The *Don't ask again for this connection* tick box at the bottom switches this off; to switch it back on, use the session settings (*Ask before pasting several lines*). For all sessions: *Tools → Ask before pasting several lines*.
- With typing into several tabs and with removed control characters the question always comes.

## Links

If the server prints a clickable link, the program does not open it by itself: it asks, and opens only `http` / `https` addresses, in the system browser.

## Search

*Terminal → Search in terminal* (Ctrl+Shift+F). Enter: next, Shift+Enter: previous, Esc: close. Selected text (one line) goes into the search box.

## Look

- *View → 🎨 Appearance*: font, size, cursor shape and blinking, color scheme (11, or one following light / dark mode).
- Font size while working: *Terminal → Larger font / Smaller font*.
- *View → Theme*: light, dark or following the system.
- *View → Layout*: Fluent, Cards, Compact, Classic (applied after a restart).
- *View → Language*: English or Hungarian.

## Keyboard shortcuts

Shortcuts use Ctrl+Shift, so Ctrl+W, Ctrl+T and the like still reach the shell. All can be changed: *Help → Keyboard shortcuts* (click, press the new combination; clashes are shown).

| Action | Default |
| --- | --- |
| New session | Ctrl+Shift+N |
| Quick connect | Ctrl+Shift+T |
| Duplicate tab | Ctrl+Shift+D |
| Close tab | Ctrl+Shift+W |
| Reconnect | Ctrl+Shift+R |
| Next / previous tab | Ctrl+Tab / Ctrl+Shift+Tab |
| Move tab left / right | Ctrl+Shift+PageUp / PageDown |
| Split view | Ctrl+Shift+S |
| Files | Ctrl+Shift+E |
| AI assistant | Ctrl+Shift+A |
| Search | Ctrl+Shift+F |
| Type into several tabs | Ctrl+Shift+B |
| Copy / paste | Ctrl+Shift+C / Ctrl+Shift+V |
