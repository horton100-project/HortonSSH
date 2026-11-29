# Code signing policy

Windows releases of Horton SSH are signed (starting with the first release after the project was accepted by SignPath Foundation).

**Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).**

## What is signed

Only `HortonSSH.exe` published on the [Releases](https://github.com/horton100-project/HortonSSH/releases) page of this repository.
It is built by GitHub Actions ([release workflow](.github/workflows/release.yml)) from the tagged source code of this
repository and nothing else. Binaries built elsewhere (for example by yourself from source) are not signed.

Every signing request is approved by hand by an approver listed below.

## Team roles

| Role | Member |
| --- | --- |
| Committers and reviewers | Szilvási Dávid ([@horton100-project](https://github.com/horton100-project)) |
| Approvers | Szilvási Dávid ([@horton100-project](https://github.com/horton100-project)) |

Changes from other contributors are reviewed by a reviewer before they are merged.
All team members use multi-factor authentication on GitHub and SignPath.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user
or the person installing or operating it.

- Horton SSH only connects to the servers you add or choose (SSH, SFTP, jump hosts, proxies, tunnels, serial ports).
- **Update check:** on the first start the program asks whether it may check for new versions. If you allow it, it
  contacts `api.github.com` at start at most once a day. GitHub sees your IP address and the program version
  (in the User-Agent header); nothing else is sent. GitHub's
  [privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement) applies.
  It can be turned off any time in *Help → Check for updates automatically*.
- When you click *Update*, the new version is downloaded from GitHub.
- No telemetry, no crash reports, no accounts. Your data stays on your computer (`%APPDATA%\HortonSSH` on Windows, `~/.config/HortonSSH` on Linux and macOS).

## Uninstall

Horton SSH is portable and changes nothing in the system: delete `HortonSSH.exe` (Windows) or the folder you
unpacked it to (Linux, macOS), and if you want, the data folder (`%APPDATA%\HortonSSH` or `~/.config/HortonSSH`)
and the log folder (`Documents/HortonSSH`). Saved passwords on Linux / macOS are in the system password store under "Horton SSH".
