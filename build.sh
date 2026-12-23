#!/bin/sh
# Builds Fluint and puts the modules in place.
#   ./build.sh           release build, into output/release/AnyCPU
#   ./build.sh debug     debug build, into output/debug/AnyCPU
set -e
cd "$(dirname "$0")"

# The .NET installer for one user does not put dotnet on the PATH.
if ! command -v dotnet >/dev/null 2>&1; then
    if [ -x "$HOME/.dotnet/dotnet" ]; then
        export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
    else
        echo "The .NET SDK was not found. Install it from https://dotnet.microsoft.com/download" >&2
        exit 1
    fi
fi

if [ "$1" = "debug" ]; then configuration="Debug"; else configuration="Release"; fi

dotnet build Fluint.sln -c "$configuration With Modules Setup" -nologo -v quiet
echo "Build completed."
