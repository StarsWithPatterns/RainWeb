# Speed test

Runs Rain World's own simulation code in .NET, on the desktop and in a browser, with no graphics, and times the 40 Hz game tick. Results are in [`docs/speed-test.md`](../docs/speed-test.md).

**This folder holds no game files and no game code.** You need your own copy of the game. Everything made from it (`patched/`, data packs, browser builds) contains game code, so keep it on your machine. `.gitignore` blocks it.

## Parts

| Path | What it is |
| --- | --- |
| `Patcher/` | Reads the game's DLLs and writes patched copies elsewhere: native Unity calls get empty bodies, some methods forward to the shim, and worker threads become cooperative |
| `Shim/` | Stand-ins for Unity's native side (random numbers, objects, time, vector maths) and for the game's fonts, sprites, input and Steam |
| `Bench/` | Starts a story session in a chosen room, adds creatures, and times each tick |
| `Desktop/`, `Web/` | The same benchmark as a desktop program and as a WebAssembly page |
| `pack.py` | Bundles loose text files (rooms, world data) into one file the page can fetch |
| `desktop-run.mjs`, `bench-server.mjs` | Run every entry in `scenarios.json` |

## Running it

Needs the .NET 10 SDK, Node and Python. The browser builds also need `dotnet workload install wasm-tools`. The steps below are for a Bash shell, from this folder.

```sh
export RW_MANAGED="<game>/RainWorld_Data/Managed"

dotnet build Shim -c Release
dotnet build Patcher -c Release
dotnet Patcher/bin/Release/net10.0/Patcher.dll "$RW_MANAGED" Shim/bin/Release/net10.0/Shim.dll patched
```

Copy the loose `.txt` and `.json` files from `StreamingAssets` into a folder per region: `rootsu`, `rootsl` and `rootlf`. Each needs `text`, `soundeffects`, the files directly in `world`, `world/gates`, `world/gate shelters`, `world/indexmaps`, `world/<region>` and `world/<region>-rooms`. Work on a copy, because the game code can write to this folder.

```sh
# desktop
dotnet build Desktop -c Release
node desktop-run.mjs Desktop/bin/Release/net10.0/Desktop.exe <folder with root* folders> save 3

# browser: Mode is interp, mixed or aot
mkdir packs && python pack.py rootsu packs/pack-su.bin   # and sl, lf
dotnet publish Web/Web.csproj -c Release -p:Mode=interp -o out/interp
node bench-server.mjs interp out/interp/wwwroot packs <browser.exe> <empty profile folder> 3
```

The server listens on this computer only.
