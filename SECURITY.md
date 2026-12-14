# Security

## Reporting a problem

Please do not open a public issue for a security problem. Report it privately with GitHub's
[private vulnerability reporting](https://github.com/furkanisikay/BudsSwitch/security/advisories/new);
only the maintainer sees it. Say what you found and how to see it happen. You will get an answer there.

Fixes go into the next release. Only the latest release is supported.

## What the program can reach

- **No network.** The program has no network code. It talks to the system and, over Bluetooth, to earbuds
  that are already paired with the computer.
- **What it sends to the earbuds** is listed in [README.md](README.md#what-it-sends-to-your-earbuds) and in
  [docs/PROTOCOL.md](docs/PROTOCOL.md). It never sends a factory reset, a restart, pairing mode, a firmware
  update or a debug command.
- **What it keeps** is in the README under [Privacy](README.md#privacy): a local log and two small files.

## Checking a download

Every release is built by GitHub Actions from the source in this repository, in the run that also tests it.
Each file of a release has a build attestation and is listed in `SHA256SUMS.txt`:

    gh attestation verify BudsSwitch.exe --repo furkanisikay/BudsSwitch

The files are not code-signed.
