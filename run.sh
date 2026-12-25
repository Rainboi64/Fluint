#!/bin/sh
# Builds Fluint and starts the editor. Arguments go to the editor:
#   ./run.sh --backend Metal --mcp
#   ./run.sh --unoptimised     several times slower, for going through the code step by step with a debugger
set -e
cd "$(dirname "$0")"

optimised="optimised"
for argument in "$@"; do
    shift
    if [ "$argument" = "--unoptimised" ]; then optimised=""; else set -- "$@" "$argument"; fi
done

./build.sh debug $optimised

# The same place build.sh looks.
if ! command -v dotnet >/dev/null 2>&1; then
    export DOTNET_ROOT="$HOME/.dotnet" PATH="$HOME/.dotnet:$PATH"
fi

cd output/debug/AnyCPU
exec dotnet Fluint.Editor.Runtime.dll --rebuild "$@"
