#!/usr/bin/env bash
# Rebuilds the game runner that the site loads. Needs the .NET 10 SDK and your own game folder.
#   RW_MANAGED="<game>/RainWorld_Data/Managed" ./build.sh
# The game's DLLs are only compile-time references. The output in site/game/runtime contains none of them.
set -euo pipefail
cd "$(dirname "$0")"
dotnet="${DOTNET:-dotnet}"
"$dotnet" build Patch -c Release -v q
"$dotnet" build PatchCli -c Release -v q
rm -rf patched opened
"$dotnet" PatchCli/bin/Release/net10.0/PatchCli.dll "$RW_MANAGED" open opened
"$dotnet" build Shim -c Release -v q
"$dotnet" PatchCli/bin/Release/net10.0/PatchCli.dll "$RW_MANAGED" Shim/bin/Release/net10.0/Shim.dll patched
"$dotnet" build BepInEx -c Release -v q
"$dotnet" build Runner -c Release -v q
rm -rf out && "$dotnet" publish Host -c Release -v q -o out
rm -rf ../site/game/runtime && mkdir -p ../site/game/runtime
cp out/wwwroot/_framework/* ../site/game/runtime/
cp "$(dirname "$(command -v "$dotnet")")"/{LICENSE,ThirdPartyNotices}.txt ../site/game/runtime/
