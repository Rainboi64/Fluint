#!/bin/sh
# Builds Fluint and starts the editor. Arguments go to the editor:
#   ./run.sh --backend Metal --mcp
set -e
cd "$(dirname "$0")"

./build.sh debug

# The same place build.sh looks.
if ! command -v dotnet >/dev/null 2>&1; then
    export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi

cd output/debug/AnyCPU
exec dotnet Fluint.Editor.Runtime.dll --rebuild "$@"
