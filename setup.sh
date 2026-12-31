#!/bin/sh
# Network Scanner: setup for Linux and macOS. "sh setup.sh" for the menu, or name what you want: sh setup.sh app | build | shortcuts
# It prepares what is needed the first time. Tested on Ubuntu; macOS is untested.
cd "$(dirname "$0")" || exit 1
[ -x "$HOME/.dotnet/dotnet" ] && export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"

build() (
set -e
export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1

if command -v apt-get >/dev/null 2>&1; then
    need=""
    # iputils-ping: .NET uses the ping program when it is not run as root
    for p in libfontconfig1 libice6 libsm6 libx11-6 iputils-ping; do
        dpkg -s "$p" >/dev/null 2>&1 || need="$need $p"
    done
    if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.' && apt-cache show dotnet-sdk-10.0 >/dev/null 2>&1; then
        need="$need dotnet-sdk-10.0"
    fi
    if [ -n "$need" ]; then
        echo "Installing:$need"
        sudo apt-get install -y $need || echo "Could not install. Run: sudo apt update && sudo apt install$need"
    fi
fi
if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    # not in this system's packages (or not apt): Microsoft's own installer, into your home folder, no sudo
    echo "Installing the .NET 10 SDK into $HOME/.dotnet ..."
    { curl -fsSL https://dot.net/v1/dotnet-install.sh || wget -qO- https://dot.net/v1/dotnet-install.sh; } | bash -s -- --channel 10.0 --install-dir "$HOME/.dotnet"
    export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi
if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    echo "The .NET 10 SDK could not be installed. Get it from https://dotnet.microsoft.com/download/dotnet/10.0"
    exit 1
fi

case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) rid=osx-arm64 ;;
    Darwin-*)     rid=osx-x64 ;;
    *-aarch64)    rid=linux-arm64 ;;
    *)            rid=linux-x64 ;;
esac
dotnet publish NetworkScanner/NetworkScanner.csproj -c Release -r "$rid" --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none \
    -o "build/$rid" --nologo -v q || exit 1
cp "build/$rid/NetworkScanner" ./network-scanner || exit 1
echo "Built: ./network-scanner"
)

do_app() {
[ -x "network-scanner" ] || build || return 1
"./network-scanner"
}

do_shortcuts() {
[ -x "network-scanner" ] || build || return 1
for dir in "${SETUP_SHORTCUT_DIR:-$HOME/.local/share/applications}" "${SETUP_SHORTCUT_DIR:-$HOME/Desktop}"; do
    mkdir -p "$dir"
    printf '[Desktop Entry]\nType=Application\nName=Network Scanner\nExec="%s"\nPath=%s\nIcon=%s\nTerminal=false\n' \
        "$PWD/network-scanner" "$PWD" "$PWD/icon.png" > "$dir/Network Scanner.desktop"
    chmod 755 "$dir/Network Scanner.desktop"
done
echo "Shortcuts added."
}

DO="$1"
if [ -z "$DO" ]; then
    printf '\n  Network Scanner\n\n'
    echo '    1. Start app'
    echo '    2. Build the program'
    echo '    3. Add to the applications menu and desktop'
    printf '\n  Pick a number, or Enter to quit: '
    read -r n
    case "$n" in
        1) DO=app ;;
        2) DO=build ;;
        3) DO=shortcuts ;;
        *) exit 0 ;;
    esac
fi
case "$DO" in
    app) do_app ;;
    build) build ;;
    shortcuts) do_shortcuts ;;
    *) echo "Use: sh setup.sh app | build | shortcuts"; exit 2 ;;
esac
