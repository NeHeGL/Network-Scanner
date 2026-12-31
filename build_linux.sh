#!/bin/sh
# build_linux.sh - builds Network Scanner as one program on Linux (and macOS): ./network-scanner
# Needs the .NET 10 SDK. On Ubuntu and Debian anything missing is installed for you.
# Tested on Ubuntu only; the Windows build is build_windows.bat.
cd "$(dirname "$0")" || exit 1
export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1

if command -v apt-get >/dev/null 2>&1; then
    need=""
    # iputils-ping: .NET uses the ping program when it is not run as root
    for p in libfontconfig1 libice6 libsm6 libx11-6 iputils-ping; do
        dpkg -s "$p" >/dev/null 2>&1 || need="$need $p"
    done
    if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
        need="$need dotnet-sdk-10.0"
    fi
    if [ -n "$need" ]; then
        echo "Installing:$need"
        sudo apt-get install -y $need || echo "Could not install. Run: sudo apt update && sudo apt install$need"
    fi
fi
if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    echo "The .NET 10 SDK is needed: https://dotnet.microsoft.com/download/dotnet/10.0 (Fedora: sudo dnf install dotnet-sdk-10.0)"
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
