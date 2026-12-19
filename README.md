# RainWeb

Plays **your own** copy of Rain World in the browser, and includes a viewer for its regions and rooms. It runs as a static site on GitHub Pages and uses the game files from your computer. Nothing is uploaded, and this repository contains no Rain World files.

## Playing

1. Open the site and click **Choose game files**. Pick the whole Rain World folder, the one that contains `RainWorld_Data`, or a zip of it.
2. Click **Play**. The first time, the site prepares the game code in your browser, which takes about 10 seconds. The result is kept in this browser, so later visits open the game's main menu within a few seconds. It is prepared again after a game or site update.

The first time, the site also copies the files the game needs (about 3.3 GB, or 5.6 GB with Downpour) into the browser's private storage, so you only choose them once. You can play while a folder copies. A zip has to finish unpacking first. **Remove saved game files** deletes the copy. If the browser has too little free space, the game still plays but a folder must be chosen again next time. Choose the files again after a game update. Dropping the folder or the zip on the page also works.

- **Downpour, Remix and Dev Tools:** open **Remix** in the main menu, tick what you want and apply. The game combines the files of the chosen mods once, which takes about 15 seconds, and remembers the result. Downpour needs to be part of your own copy. With Dev Tools on, press O in a room to turn it on and H to open it.
- **Mods from Steam:** open **Remix** and press **ADD MOD AS ZIP** at the top left. Choose a zip of the mod's folder, the one with `modinfo.json` in it. Steam keeps them in `steamapps/workshop/content/312520`, in folders named by number. The game starts again by itself, then tick the mod and apply. Mods are kept in this browser and are listed on the page, where they can be removed.
- **Which mods work:** rooms, regions, art, sounds and text, and mods whose code uses plain `On.` hooks. The site says so when the code of a mod cannot run. That goes for mods that use `IL.` hooks, Harmony or their own `Hook` objects, and for packs that need such a mod. Large code mods may still misbehave.
- **Keys:** arrows or WASD to move, Z or Space to jump and select, X to throw, Shift or C to pick up and eat, M for the map, Esc to pause. The mouse works in menus. Change keys under **Options**, then **Input Settings**.
- **Touch screens** get on-screen buttons while slugcat is on screen. Menus are tapped. The page has a setting to turn them on or off.
- **RainWeb** is an extra entry in the Remix menu. It adds a mini map with shelters, gates and where each gate leads (N or a click changes its size), aiming (left click throws towards the mouse in any direction, right click picks up, and on touch screens a tap throws there), and a player for the game's songs and threat music in the main menu under Options.
- **Ctrl+Q** opens a Google Drive folder with notes on how the site works, in a new tab.
- **Saves, options and Remix settings** are kept in this browser, separate from your Steam saves. Clearing the site's data deletes them.
- **Tested with** game version 1.11.8 from Steam, in Edge on Windows. Other versions may not start.

What is missing so far:

- Effects that draw into their own hidden picture first are left out, such as snow cover and blizzards in Downpour.
- The Watcher is not loaded, and not every mod with code works. Gamepads are not supported, so local co-op is not either.
- Changes made to rooms in Dev Tools last until the page is reloaded.
- Crowded rooms may run slowly. Try the **Performance** settings on the page. See also the [speed test](docs/speed-test.md).

## Room viewer

Open the **Room viewer** tab, pick a region to see its map, then click a room. **Play here** starts slugcat in a base game room.

## What it reads

| File | Used for |
| --- | --- |
| `world/<xx>/world_<xx>.txt` | Room list, connections, shelter and gate tags |
| `world/<xx>/map_<xx>.txt` | Room positions on the region map |
| `world/<xx>/displayname.txt`, `properties.txt` | Region name, default palette |
| `world/<xx>-rooms/<room>.txt` | Room size, cameras, water level, tile geometry |
| `world/<xx>-rooms/<room>_<n>.png` | Level art, one image per camera |
| `world/<xx>-rooms/<room>_settings.txt` | Room palette |
| `palettes/palette<n>.png` | Colours for the level art |
| `RainWorld_Data/Managed/*.dll` | Game code, only when playing |
| `globalgamemanagers`, `resources.assets` | Sprite sheets and fonts, only when playing |
| `AssetBundles/loadedsoundeffects*`, `music_*` | Sounds and music, only when playing |
| `UnityPlayer.dll` | Decoder tables needed to unpack the music. It is read, never run |
| `shaders/*.shader`, `*.cginc` | Lighting, water, rain and other effects. Translated for the browser while the game starts |
| `mods/` (only those that come with the game) | Downpour, Remix, Dev Tools, Expedition and Jolly Co-op |
| Other loose files in `StreamingAssets` | Read when the game asks for them |

It also looks in `StreamingAssets/mods/*/world` (Downpour and other DLC ship there) and supports the pre-1.9 `World/Regions/<XX>/Rooms` layout.

## Known limits

- In the room viewer, level art colours are an approximation of the game's shader. Shadows, grime, decals and effect colours are not reproduced. Switch the **Art** menu to **Depth** or **Raw data** to see the underlying image data.
- Region map layout uses the dev-tools positions from `map_<xx>.txt`. Use the **Room scale** slider if rooms overlap or sit far apart.
- It does not merge mod `modify/` patches into world files. When a room exists in both the base game and a mod, the room info bar lets you switch between versions.
- Workshop mods outside `StreamingAssets/mods` are not scanned.

## Development

The viewer has no build step. Serve the `site/` folder with any static server, for example `python3 -m http.server -d site`.

Tests use synthetic, hand-made files and run with Node 20 or later:

```
node --test tests/*.test.mjs
```

### The game runner

| Path | What it is |
| --- | --- |
| `site/game/` | The game screen, the worker that runs the game, the WebGL renderer, the shader translator (`shaderlab.js`, `hlsl.js`), the sound mixer and the readers for Unity's packed files |
| `site/game/runtime/` | Built output: the .NET runtime plus the runner. It contains no game code |
| `runner/Patch` | Prepares the player's DLLs in their browser (see `site/game/prepare.js`): native Unity calls and file access get stand-ins, and worker threads take turns. `ModPatcher.cs` gives the game's methods that added mods want to hook a place for it, and makes the `On.` classes for them |
| `runner/BepInEx` | A small stand-in for the mod loader that mods are written for |
| `runner/Shim` | The stand-ins for Unity, files, sound, fonts, input, saves and Steam |
| `runner/Runner` | Holds the RainWeb Remix entry (`MiniMap.cs`, `Aim.cs`, `Jukebox.cs`, `Threat.cs`), starts the code of added mods (`Plugins.cs`), starts the game at its main menu, advances it, and passes sprite batches and sounds to the page |
| `runner/Host` | The program that starts in the browser and loads the rest |

After changing anything in `runner/`, rebuild with the .NET 10 SDK and your own copy of the game, then commit `site/game/runtime`:

```
RW_MANAGED="<game>/RainWorld_Data/Managed" runner/build.sh
```

The build uses the game's DLLs only as compile-time references. Never commit `runner/patched/` or `runner/opened/`, which hold modified game code.

To test one room, add `#room=SU_A22` to the address before pressing Play. `#room=CC_A10@10` also brings the rain in 10 seconds.

## Deployment

`.github/workflows/pages.yml` runs the tests and publishes `site/` to GitHub Pages on every push to `main` or `master`. In the repository settings, set **Pages → Build and deployment → Source** to **GitHub Actions** once.

## Please do not commit game files

Rain World is by Videocult. Its files belong to its owners and must stay on each player's machine. `.gitignore` and a CI check block common game file paths.
