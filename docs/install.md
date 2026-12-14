---
title: Install and update
nav_order: 2
---

# Install and update
{: .no_toc }

`sinew` is one native program with nothing else to install: no .NET, no Python, no Excel.

1. TOC
{:toc}

## Install

On macOS or Linux:

```sh
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
```

On Windows, in PowerShell:

```powershell
irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

The script finds the build for your computer, downloads it from the [releases page](https://github.com/BarPos/Sinew/releases), checks its SHA-256 against the release's `SHA256SUMS`, and asks whether to install Sinew for you alone or for everyone on the computer:

| | Just you | Everyone on the computer |
| --- | --- | --- |
| macOS, Linux | `~/.local/bin` | `/usr/local/bin` (uses `sudo`) |
| Windows | `%LOCALAPPDATA%\Programs\Sinew` | `%ProgramFiles%\Sinew` (asks for administrator) |

When the folder is not on your `PATH`, the macOS and Linux script offers to add it to your shell's profile, and the Windows script adds it. Open a new terminal, then check it:

```sh
sinew --version
```

### Options

| `install.sh` | `install.ps1` | Environment variable | Does |
| --- | --- | --- | --- |
| `--user` | `-Scope User` | `SINEW_INSTALL_SCOPE=user` | installs for you alone, without asking |
| `--system` | `-Scope Machine` | `SINEW_INSTALL_SCOPE=system` | installs for everyone, without asking |
| `--version 2026.12.13.4.02da81d` | `-Version 2026.12.13.4.02da81d` | `SINEW_VERSION` | installs that release instead of the latest |
| `--no-modify-path` | | | never offers to change your shell's profile |

When the script is piped into the shell, pass options after `sh -s --`:

```sh
curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh -s -- --user
```

In PowerShell, set the environment variable first, or download the script and run it:

```powershell
$env:SINEW_INSTALL_SCOPE = 'User'; irm https://github.com/BarPos/Sinew/releases/latest/download/install.ps1 | iex
```

Without a terminal to ask on, as in CI, the script installs for you alone.

### Platforms

| System | Processors | Release file |
| --- | --- | --- |
| Windows 10 and 11 | x64 (Intel and AMD) | `sinew-<version>-win-x64.zip` |
| Windows 11 | Arm64 | `sinew-<version>-win-arm64.zip` |
| Linux (glibc) | x64 | `sinew-<version>-linux-x64.zip` |
| Linux (glibc) | Arm64 | `sinew-<version>-linux-arm64.zip` |
| macOS | Apple silicon | `sinew-<version>-osx-arm64.zip` |
| macOS | Intel | `sinew-<version>-osx-x64.zip` |

The scripts and `sinew update` pick the file by the computer's processor, not the shell's: a terminal running under Rosetta on Apple silicon still gets the Apple silicon build, and x64 PowerShell on a Windows Arm computer gets the Arm64 build. For an older release that has no Windows Arm64 file, they install the x64 build, which Windows runs under emulation.

### By hand

Download the zip for your platform from the [releases page](https://github.com/BarPos/Sinew/releases), unpack it, and put `sinew` (`sinew.exe` on Windows) in a folder on your `PATH`. On macOS, a file downloaded with a browser may be held back by Gatekeeper the first time; installing with the script avoids that.

## Update

```sh
sinew update            # install the latest release in place of this one
sinew update --check    # only say whether a newer release exists
```

`sinew update` downloads the build for your computer, checks its SHA-256 and replaces the running program. Running the install script again does the same. When Sinew is installed for everyone, update it with `sudo sinew update`, or from a terminal opened as administrator on Windows. A development build, made from source, does not update itself.

Once a day, `sinew` asks GitHub whether a newer release exists. If one does, every run starts with a one-line notice until you update. The notice goes to standard error and only appears at a terminal, never in CI (`CI` is set) or when output is redirected. Set `SINEW_NO_UPDATE_CHECK=1` to turn the check off.

Release versions are dates: `2026.12.13.4.02da81d` is the fourth build of 13 December 2026, from commit `02da81d`.

## Uninstall

Delete the `sinew` program from the folder it was installed in (see the table above), and remove that folder from your `PATH` if the installer added it. Packages live inside each project's `.sinew/` folder, and the update check keeps a small file in your user data folder; neither needs Sinew to be installed.

## Build from source

You need the .NET 10 SDK, version 10.0.405 or later (the version is set in `global.json`).

```sh
git clone https://github.com/BarPos/Sinew
cd Sinew
dotnet build
dotnet test
dotnet run --project src/Sinew.Cli -- run examples/hello.snw
```

To build the single native program, as the releases do, publish with Native AOT for your platform:

```sh
dotnet publish src/Sinew.Cli -c Release -r osx-arm64
```

See [CONTRIBUTING.md](https://github.com/BarPos/Sinew/blob/main/CONTRIBUTING.md) before opening a pull request.
