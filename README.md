# CHAGEAR Toolbox

Small Windows utilities for IT technicians who prepare office computers and hand them out to staff,
plus two standalone programs for everyday users. The windowed programs are C# / WPF on .NET Framework 4.8, which is part
of Windows, without third-party packages. They need no installation and run from a folder or a USB flash drive.

| Program | What it does | Download |
|---|---|---|
| **CHAGEAR Toolbox** (`comp-info.exe` and the PowerShell console version) | Collects a computer's inventory (hardware, serial numbers, network adapters), sets up the network, computer name and domain membership, searches documents, shows the device database and synchronizes it with the team's cloud database | [chagear.top/toolbox](https://chagear.top/toolbox/) |
| **SUSpector** (`SUSpector.exe`) | Checks a user's computer before a security inspection: domain membership, antivirus, VPN, WinRAR, OneDrive sync, local administrators, expired passwords, and documents marked "for official use" that must not be stored on the computer. The user can then turn off OneDrive sync or delete the files that were found | [chagear.top/suspector](https://chagear.top/suspector/) |
| **youSBee** (`youSBee.exe`) | Shows the serial numbers of connected USB flash drives and disks and copies them with one click. Needs no administrator rights | [chagear.top/yousbee](https://chagear.top/yousbee/) |

The programs are available in Ukrainian, English and Russian.

## Building

```bat
tools\build.BAT                  rem all three programs, then the checks in app\tests
tools\build.BAT suspector        rem or: toolbox, suspector, yousbee
```

Building needs the .NET SDK (found in PATH, Program Files or `%LOCALAPPDATA%\Microsoft\dotnet`); the checks in
`app\tests` are built with `csc.exe` of .NET Framework 4.x, which is part of Windows. Each program is one exe file in `bin\` (not in Git).
The PowerShell tests are in `tests\*.tests.ps1`; the cloud part (`cloud\`, a Cloudflare Worker) has its own
`pnpm test`.

## Releases

Each program has its own version (`YYYY.MM.DD.N`). Pushing a tag builds and publishes a release with
[GitHub Actions](.github/workflows/release.yml): `v<version>` for the toolbox, `suspector-v<version>` for SUSpector.
The workflow runs the tests, builds the programs from this repository and uploads the package to the cloud,
which the programs' built-in updaters download from. `yousbee-v<version>` and `flashstashbee-v<version>` build
youSBee and FlashStashBee and publish them as GitHub Releases
([release-yousbee.yml](.github/workflows/release-yousbee.yml),
[release-flashstashbee.yml](.github/workflows/release-flashstashbee.yml)), which chagear.top serves.
Every push to `main` and every pull request runs the same checks ([ci.yml](.github/workflows/ci.yml)).

## Repository layout

| Path | Contents |
|---|---|
| `app/src` | C# source of `comp-info.exe`, `SUSpector.exe` and `youSBee.exe` (they share most of the code) |
| `console/` | the console version of the toolbox: `comp-info-menu.BAT` (the entry point) and the PowerShell scripts |
| `cloud/` | the cloud database: Cloudflare Worker, D1 and the web interface |
| `tools/` | build and release scripts |
| `tests/`, `app/tests` | tests |

Detailed documentation (in Russian) lives in the Markdown files in the repository root, starting with
[PROJECT_CONTEXT.md](PROJECT_CONTEXT.md).

## License

[GNU General Public License v3.0 or later](LICENSE). Copyright (c) 2026 bobanko.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/).

Only the programs built from this repository by its GitHub Actions workflow are signed.
Every release is approved manually before it is signed.

Team roles:

- Committers and reviewers: [bobanko](https://github.com/bobanko)
- Approvers: [bobanko](https://github.com/bobanko)

## Privacy policy

youSBee, SUSpector and FlashStashBee automatically request public release information. Other network transfers require
a request from the user or the person installing or operating the program.

In detail:

- **youSBee** checks its public GitHub releases after startup and downloads updates on request. Drive information stays on the computer.
- **FlashStashBee** checks its own GitHub releases after startup and downloads updates on request. Copied files and drive serials stay on the computer.
- **SUSpector** checks the public release version on `chagear.top` after startup or on request. It downloads
  an update on confirmation and fetches trigger words for the document scan. Scan results stay on the computer.
- **CHAGEAR Toolbox** keeps the collected inventory in its local `data` folder. It sends records to the cloud
  database (the address in `cloud-config.json`) only when the user runs a synchronization or an update check
  with their personal access key.
- **Crash reports.** After an unexpected error the programs save a text report on the computer (the toolbox in its
  `diagnostics` folder, SUSpector and youSBee in `%LOCALAPPDATA%\CHAGEAR\crash-reports`). It holds the program
  version, the Windows and .NET versions and the error with its stack trace; the user and computer names are
  replaced. The report is never sent: the user may copy it and email it to the developer.
