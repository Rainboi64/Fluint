#!/bin/sh
# Builds Fluint as a page and shows it on this computer only: http://127.0.0.1:47400
#   browser/run.sh                    quick to build, slow to run: the code is interpreted
#   browser/run.sh --aot              slow to build, quick to run: the code is compiled to WebAssembly
#   browser/run.sh --port 47401       another port
#   browser/run.sh --build-only       without a server
#
# The browser needs the wasm-tools workload of .NET. So that nothing else is touched, it belongs into a copy of .NET:
#   cp -R ~/.dotnet ~/.dotnet-browser
#   DOTNET_ROOT=~/.dotnet-browser ~/.dotnet-browser/dotnet workload install wasm-tools
# FLUINT_BROWSER_DOTNET names another folder.
set -e
cd "$(dirname "$0")"

port=47400 aot=false serve=true
while [ $# -gt 0 ]; do
    case "$1" in
        --aot) aot=true ;;
        --port) port="$2"; shift ;;
        --build-only) serve=false ;;
        *) echo "Unknown: $1" >&2; exit 2 ;;
    esac
    shift
done

export DOTNET_ROOT="${FLUINT_BROWSER_DOTNET:-$HOME/.dotnet-browser}"
if [ ! -x "$DOTNET_ROOT/dotnet" ]; then
    echo "There is no .NET for the browser in $DOTNET_ROOT. The beginning of this file says how to get it." >&2
    exit 1
fi

out="$PWD/../output/browser/$([ $aot = true ] && echo aot || echo interpreted)"
"$DOTNET_ROOT/dotnet" publish Fluint.Browser -c Release -nologo -v quiet -p:RunAOTCompilation=$aot -o "$out"
echo "Built into $out/wwwroot"
[ $serve = false ] || exec python3 serve.py "$out/wwwroot" "$port"
