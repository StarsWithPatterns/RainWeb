# RainWeb

Plays **your own** copy of Rain World in the browser, and includes a viewer for its regions and rooms. It runs as a static site on GitHub Pages and uses the game files from your computer. Nothing is uploaded, and this repository contains no Rain World files.

## Playing

1. Open the site and click **Choose game folder**. Pick the whole Rain World folder, the one that contains `RainWorld_Data`.
2. Click **Play**. The site prepares the game code in your browser's memory, which takes about 30 seconds, then opens the game's own main menu.

The first time, the site also copies the files the game needs (about 3.3 GB) into the browser's private storage, so you only choose the folder once. You can play while it copies. **Remove saved game files** deletes the copy. If the browser has too little free space, the game still plays but the folder must be chosen again next time. Choose the folder again after a game update. Dropping the folder on the page also works.

- **Keys:** arrows or WASD to move, Z or Space to jump and select, X to throw, Shift or C to pick up and eat, M for the map, Esc to pause. The mouse works in menus.
- **Saves** are kept in this browser, separate from your Steam saves. Clearing the site's data deletes them.
- **Tested with** game version 1.11.8 from Steam, in Edge on Windows. Other versions may not start.

What is missing so far:

- Effects that draw into their own hidden picture first are left out, such as snow cover. They are mostly used by the expansions.
- Downpour, The Watcher and mods are off. The Remix menu does nothing useful.
- Changes in the options menu last until you reload the page. Controls cannot be changed, and gamepads are not supported.
- Crowded rooms may run slowly. See the [speed test](docs/speed-test.md).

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
| `runner/Patch` | Prepares the player's DLLs in memory: native Unity calls and file access get stand-ins, and worker threads take turns |
| `runner/Shim` | The stand-ins for Unity, files, sound, fonts, input, saves and Steam |
| `runner/Runner` | Starts the game at its main menu, advances it, and passes sprite batches and sounds to the page |
| `runner/Host` | The program that starts in the browser and loads the rest |

After changing anything in `runner/`, rebuild with the .NET 10 SDK and your own copy of the game, then commit `site/game/runtime`:

```
RW_MANAGED="<game>/RainWorld_Data/Managed" runner/build.sh
```

The build uses the game's DLLs only as compile-time references. Never commit `runner/patched/`, which holds modified game code.

To test one room, add `#room=SU_A22` to the address before pressing Play. `#room=CC_A10@10` also brings the rain in 10 seconds.

## Deployment

`.github/workflows/pages.yml` runs the tests and publishes `site/` to GitHub Pages on every push to `main` or `master`. In the repository settings, set **Pages → Build and deployment → Source** to **GitHub Actions** once.

## Please do not commit game files

Rain World is by Videocult. Its files belong to its owners and must stay on each player's machine. `.gitignore` and a CI check block common game file paths.
