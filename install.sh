#!/bin/sh
# Installs Sinew on macOS and Linux, or updates an existing install to the latest release.
#
#   curl -fsSL https://github.com/BarPos/Sinew/releases/latest/download/install.sh | sh
#
# It asks whether to install for you alone (~/.local/bin) or for everyone on this computer
# (/usr/local/bin, with sudo). When Sinew is already installed, running it again updates that copy.
#
# Options (or the environment variables next to them):
#   --user              install for you alone                      SINEW_INSTALL_SCOPE=user
#   --system            install for everyone on this computer      SINEW_INSTALL_SCOPE=system
#   --version <version> install this version, e.g. 2026.12.20.5.a1b2c3d   SINEW_VERSION
#   --no-modify-path    never offer to add ~/.local/bin to your PATH
#   -h, --help          print this help

set -eu

REPO="BarPos/Sinew"
API="${SINEW_RELEASES_API:-https://api.github.com/repos/$REPO/releases}"
DOWNLOADS="${SINEW_RELEASES_DOWNLOAD:-https://github.com/$REPO/releases/download}"
USER_BIN="${XDG_BIN_HOME:-$HOME/.local/bin}"
SYSTEM_BIN="/usr/local/bin"

scope="${SINEW_INSTALL_SCOPE:-}"
version="${SINEW_VERSION:-}"
modify_path=1

say() { printf '%s\n' "$*"; }
fail() { printf 'sinew install: %s\n' "$*" >&2; exit 1; }

while [ $# -gt 0 ]; do
    case "$1" in
        --user) scope=user ;;
        --system) scope=system ;;
        --version)
            [ $# -ge 2 ] || fail "--version needs a value"
            version="$2"
            shift
            ;;
        --version=*) version="${1#--version=}" ;;
        --no-modify-path) modify_path=0 ;;
        -h | --help)
            cat <<'USAGE'
Installs Sinew, or updates an existing install to the latest release.

Usage: install.sh [--user | --system] [--version <version>] [--no-modify-path]

  --user              install for you alone, in ~/.local/bin
  --system            install for everyone on this computer, in /usr/local/bin (uses sudo)
  --version <version> install this version instead of the latest, e.g. 2026.12.20.5.a1b2c3d
  --no-modify-path    never offer to add ~/.local/bin to your PATH
USAGE
            exit 0
            ;;
        *) fail "unknown option '$1' (try --help)" ;;
    esac
    shift
done

case "$scope" in
    "" | user | system) ;;
    *) fail "SINEW_INSTALL_SCOPE must be 'user' or 'system', not '$scope'" ;;
esac

# A terminal to ask questions on, even when this script arrives through a pipe.
tty_ok=0
if [ -t 1 ] && (exec </dev/tty) 2>/dev/null; then
    tty_ok=1
fi

ask() {
    # ask "question" default -> answer on stdout
    printf '%s' "$1" >/dev/tty
    answer=""
    read -r answer </dev/tty || answer=""
    printf '%s' "${answer:-$2}"
}

# --- Platform -------------------------------------------------------------------------------

os=$(uname -s)
arch=$(uname -m)
case "$os" in
    Linux) os=linux ;;
    Darwin) os=osx ;;
    *) fail "Sinew has no build for $os; on Windows use install.ps1" ;;
esac
case "$arch" in
    x86_64 | amd64) arch=x64 ;;
    aarch64 | arm64) arch=arm64 ;;
    *) fail "Sinew has no build for $arch processors" ;;
esac
if [ "$os" = osx ] && [ "$arch" = x64 ] && [ "$(sysctl -n sysctl.proc_translated 2>/dev/null || echo 0)" = 1 ]; then
    # A shell running under Rosetta on Apple silicon reports x86_64; the Apple silicon build is the one to use.
    arch=arm64
fi
rid="$os-$arch"

# --- Tools ----------------------------------------------------------------------------------

if command -v curl >/dev/null 2>&1; then
    fetch() { curl -fsSL --retry 3 -H "User-Agent: sinew-install" "$1"; }
    fetch_to() { curl -fSL --retry 3 --progress-bar -H "User-Agent: sinew-install" -o "$2" "$1"; }
elif command -v wget >/dev/null 2>&1; then
    fetch() { wget -qO- --header="User-Agent: sinew-install" "$1"; }
    fetch_to() { wget -q --show-progress --header="User-Agent: sinew-install" -O "$2" "$1"; }
else
    fail "this script needs curl or wget"
fi

command -v unzip >/dev/null 2>&1 || fail "this script needs unzip (for example: sudo apt install unzip)"

if command -v sha256sum >/dev/null 2>&1; then
    sha256() { sha256sum "$1" | cut -d' ' -f1; }
elif command -v shasum >/dev/null 2>&1; then
    sha256() { shasum -a 256 "$1" | cut -d' ' -f1; }
else
    fail "this script needs sha256sum or shasum"
fi

# --- Where to install -----------------------------------------------------------------------

installed_in() {
    [ -x "$1/sinew" ] && printf '%s' "$1"
}

existing_user=$(installed_in "$USER_BIN" || true)
existing_system=$(installed_in "$SYSTEM_BIN" || true)

if [ -z "$scope" ]; then
    # Rerunning the script updates the copy you already have; the one first on PATH wins.
    first=$(command -v sinew 2>/dev/null || true)
    if [ -n "$existing_user" ] && [ "$first" = "$USER_BIN/sinew" ]; then
        scope=user
    elif [ -n "$existing_system" ] && [ "$first" = "$SYSTEM_BIN/sinew" ]; then
        scope=system
    elif [ -n "$existing_user" ]; then
        scope=user
    elif [ -n "$existing_system" ]; then
        scope=system
    fi
fi

if [ -z "$scope" ]; then
    if [ "$tty_ok" = 1 ]; then
        say "Install Sinew for:"
        say "  1) just you                    ($USER_BIN)"
        say "  2) everyone on this computer   ($SYSTEM_BIN, needs sudo)"
        while :; do
            choice=$(ask "Choose 1 or 2 [1]: " 1)
            case "$choice" in
                1) scope=user; break ;;
                2) scope=system; break ;;
                *) say "Please type 1 or 2." ;;
            esac
        done
    else
        scope=user
        say "No terminal to ask on, so installing for you alone. Use --system to install for everyone."
    fi
fi

if [ "$scope" = user ]; then
    bin="$USER_BIN"
else
    bin="$SYSTEM_BIN"
fi

sudo=""
if [ "$scope" = system ] && [ "$(id -u)" != 0 ]; then
    if [ -d "$bin" ] && [ -w "$bin" ] && { [ ! -e "$bin/sinew" ] || [ -w "$bin/sinew" ]; }; then
        sudo=""
    elif command -v sudo >/dev/null 2>&1; then
        sudo="sudo"
    else
        fail "installing to $bin needs root, and sudo is not available; run this script as root or use --user"
    fi
fi

current=""
if [ -x "$bin/sinew" ]; then
    current=$(SINEW_NO_UPDATE_CHECK=1 "$bin/sinew" --version 2>/dev/null || true)
fi

# --- Which release --------------------------------------------------------------------------

if [ -n "$version" ]; then
    version="${version#v}"
else
    json=$(fetch "$API/latest") || fail "could not read the latest release from GitHub; is there a published release yet?"
    tag=$(printf '%s' "$json" | tr ',' '\n' | sed -n 's/^[[:space:]]*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n 1)
    [ -n "$tag" ] || fail "could not find the latest version in GitHub's answer"
    version="${tag#v}"
fi
tag="v$version"

if [ -n "$current" ] && [ "$current" = "$version" ]; then
    say "Sinew $version is already installed in $bin and up to date."
    exit 0
fi

# --- Download, check and install ------------------------------------------------------------

asset="sinew-$version-$rid.zip"
work=$(mktemp -d 2>/dev/null || mktemp -d -t sinew)
trap 'rm -rf "$work"' EXIT INT TERM

fetch "$DOWNLOADS/$tag/SHA256SUMS" >"$work/SHA256SUMS" || fail "could not download SHA256SUMS for $version; check that version $version exists"
expected=$(sed -n "s/^\([0-9a-fA-F]\{64\}\)[[:space:]]\{1,\}\*\{0,1\}$asset\$/\1/p" "$work/SHA256SUMS" | head -n 1)
# Releases made before the Intel Mac build existed have no osx-x64 zip.
[ -n "$expected" ] || fail "Sinew $version has no build for $rid; install a newer version, or build it from source (see the README)"

say "Downloading Sinew $version for $rid..."
fetch_to "$DOWNLOADS/$tag/$asset" "$work/$asset" || fail "could not download $asset"

actual=$(sha256 "$work/$asset")
[ "$actual" = "$expected" ] || fail "the download of $asset is damaged (SHA-256 $actual, expected $expected); nothing was changed"

unzip -q "$work/$asset" -d "$work/unpacked"
[ -f "$work/unpacked/sinew" ] || fail "$asset has no sinew inside"
chmod 755 "$work/unpacked/sinew"

$sudo mkdir -p "$bin"
# Copy next to the target and rename over it, so a running sinew is never left half written.
$sudo cp "$work/unpacked/sinew" "$bin/.sinew.new"
$sudo chmod 755 "$bin/.sinew.new"
$sudo mv -f "$bin/.sinew.new" "$bin/sinew"

if [ -n "$current" ]; then
    say "Updated Sinew $current to $version in $bin."
else
    if [ "$scope" = user ]; then
        say "Installed Sinew $version for you in $bin."
    else
        say "Installed Sinew $version for everyone in $bin."
    fi
fi

# --- PATH -----------------------------------------------------------------------------------

case ":$PATH:" in
    *":$bin:"*) on_path=1 ;;
    *) on_path=0 ;;
esac

if [ "$on_path" = 0 ]; then
    shell_name=$(basename "${SHELL:-sh}")
    case "$shell_name" in
        zsh) profile="${ZDOTDIR:-$HOME}/.zshrc"; line="export PATH=\"$bin:\$PATH\"" ;;
        bash)
            if [ "$os" = osx ]; then profile="$HOME/.bash_profile"; else profile="$HOME/.bashrc"; fi
            line="export PATH=\"$bin:\$PATH\""
            ;;
        fish) profile="${XDG_CONFIG_HOME:-$HOME/.config}/fish/config.fish"; line="fish_add_path \"$bin\"" ;;
        *) profile="$HOME/.profile"; line="export PATH=\"$bin:\$PATH\"" ;;
    esac

    added=0
    if [ "$modify_path" = 1 ] && [ "$tty_ok" = 1 ] && ! grep -qsF "$line" "$profile"; then
        reply=$(ask "$bin is not on your PATH. Add it to $profile? [Y/n] " y)
        case "$reply" in
            [Yy]*)
                mkdir -p "$(dirname "$profile")"
                printf '\n# Added by the Sinew installer\n%s\n' "$line" >>"$profile"
                say "Added. Open a new terminal, or run: $line"
                added=1
                ;;
        esac
    fi
    if [ "$added" = 0 ]; then
        say "$bin is not on your PATH. Add this line to $profile:"
        say "  $line"
    fi
fi

say "Run 'sinew --help' to get started, and 'sinew update' (or this script again) to update."
