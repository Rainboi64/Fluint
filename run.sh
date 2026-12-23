#!/bin/sh
dotnet msbuild -property:Configuration="Debug With Modules Setup"
echo -----------------------------------------------
echo                 Build Completed
echo -----------------------------------------------
cd ./output/debug/AnyCPU/
# Arguments go to the editor: ./run.sh --backend Metal
dotnet Fluint.Editor.Runtime.dll --rebuild "$@"
