# 7. Pinned commands

The panel on the right holds your own commands – the ones you need now and then but always forget.

## Use

- **Click:** the command is typed into the active terminal, **without Enter** – you read it and start it.
- **Right click:** *Type into terminal*, *Run (type + Enter)*, copy, edit, delete.
- New command: *Tools → + New command*, or right click in the panel.
- Commands can be put in folders; folders can be collapsed and their state is remembered.
- **Only for the active machine** shows only the commands that belong to the active tab's session.

## Variables

Variables in a command are filled in when you use it:

| Variable | Value |
| --- | --- |
| `{host}` `{port}` `{user}` `{name}` | Address, port, user and name of the active tab's session |
| `{date}` `{time}` | Today's date and the time |
| `{?Question}` | Asked when used (e.g. `{?User name}`) |
| `{?Question=default}` | Asked, with a value filled in |
| `{{host}}` | A literal `{host}` (not filled in) |

Anything else in braces is left alone, so `awk '{print $1}'`, `${HOME}` or `find -exec {} \;` go through as typed.

Example: `journalctl -u {?Service=nginx} --since "{date}"`

## Where a command shows

A command can show everywhere, or only for chosen sessions or folders – so Windows server commands do not mix with Linux ones.
