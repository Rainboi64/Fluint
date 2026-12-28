#!/bin/sh
# Builds Fluint as a page and shows it on this computer only: http://127.0.0.1:47400
#   browser/run.sh                    quick to build, slow to run: the code is interpreted
#   browser/run.sh --aot              takes minutes to build, quicker to run: the code is compiled to WebAssembly
#   browser/run.sh --port 47401       another port
#   browser/run.sh --build-only       without a server
#   browser/run.sh --again            keeps what is built already: only after a change of C# or of the page, and not after --aot
#
# The browser needs the wasm-tools workload of .NET, about 400 MB. So that nothing else is touched, it belongs into a copy of .NET:
#   cp -R ~/.dotnet ~/.dotnet-browser
#   DOTNET_ROOT=~/.dotnet-browser ~/.dotnet-browser/dotnet workload install wasm-tools
# FLUINT_BROWSER_DOTNET names another folder.
set -e
cd "$(dirname "$0")"

port=47400 aot=false serve=true again=false
while [ $# -gt 0 ]; do
    case "$1" in
        --aot) aot=true ;;
        --port) port="$2"; shift ;;
        --build-only) serve=false ;;
        --again) again=true ;;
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
# Files have other names in every build. And the SDK neither notices every change to native code nor that a build with --aot has left DLLs
# without their code behind. So both folders begin empty.
rm -rf "$out"
[ $again = true ] || rm -rf Fluint.Browser/obj/Release
"$DOTNET_ROOT/dotnet" publish Fluint.Browser -c Release -nologo -v quiet -p:RunAOTCompilation=$aot -p:PathMap="$(cd .. && pwd -P)=/fluint" -o "$out"
python3 pack.py ../samples "$out/wwwroot/samples"
python3 weigh.py "$out/wwwroot" "$DOTNET_ROOT"
echo "Built into $out/wwwroot"
[ $serve = false ] || exec python3 serve.py "$out/wwwroot" "$port"
