# Code signing policy

Windows releases of Horton SSH are signed (starting with the first release after the project was accepted by SignPath Foundation).

**Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).**

## What is signed

Only `HortonSSH.exe` published on the [Releases](https://github.com/horton100-project/HortonSSH/releases) page of this repository.
It is built by GitHub Actions ([release workflow](.github/workflows/release.yml)) from the tagged source code of this
repository and nothing else. Binaries built elsewhere (for example by yourself from source) are not signed.

Every signing request is approved by hand by an approver listed below.

### Release signatures and build provenance (all platforms, already in use)

Independently of the Windows code signing certificate:

- **Release signature:** every release file has a `.sig` file next to it, an ECDSA P-256 signature over the file's
  name, version and SHA-256. It is made on the maintainer's own computer with a key that never leaves it
  ([tools/ReleaseSign](tools/ReleaseSign), [tools/release-sign.ps1](tools/release-sign.ps1)). The program's built-in
  updater installs an update **only** if this signature is valid for the public key built into the program – so
  access to the GitHub account or the CI alone is not enough to ship an update.
- **Build provenance:** the release workflow attests every file (Sigstore). Check with
  `gh attestation verify <file> -R horton100-project/HortonSSH`.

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
- When you click *Update*, the new version is downloaded from GitHub (and installed only with a valid release signature).
- **SSH keys:** only the key file you set for a session is offered to its server. The option
  *Tools → Use SSH agent and ~/.ssh keys automatically* (off by default) also offers the keys of a running SSH agent
  and `~/.ssh/id_*` – then every server you connect to sees their public halves, like with the `ssh` command.
- No telemetry, no crash reports, no accounts. Your data stays on your computer (`%APPDATA%\HortonSSH` on Windows, `~/.config/HortonSSH` on Linux and macOS).

## Uninstall

Horton SSH is portable and changes nothing in the system: delete `HortonSSH.exe` (Windows) or the folder you
unpacked it to (Linux, macOS), and if you want, the data folder (`%APPDATA%\HortonSSH` or `~/.config/HortonSSH`)
and the log folder (`Documents/HortonSSH`). Saved passwords on Linux / macOS are in the system password store under "Horton SSH".
