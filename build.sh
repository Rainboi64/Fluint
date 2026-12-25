#!/bin/sh
# Builds Fluint and puts the modules in place.
#   ./build.sh           release build, into output/release/AnyCPU
#   ./build.sh debug     debug build, into output/debug/AnyCPU
#   ./build.sh debug optimised     the same place, but as quick as the release build. ./run.sh starts this one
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
if [ "$1 $2" = "debug optimised" ]; then optimised="true"; else optimised="false"; fi

# These configurations leave out the tests and Game; tests/Fluint.Layer.Tests/SolutionTests.cs keeps it that way.
# The static graph finds out what to restore with less work, which matters when nothing changed.
dotnet build Fluint.sln -c "$configuration With Modules Setup" -nologo -v quiet -p:RestoreUseStaticGraphEvaluation=true -p:FluintOptimised=$optimised
echo "Build completed."
