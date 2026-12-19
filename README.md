# RainWeb

A browser-based viewer for the regions and rooms of **your own** Rain World install, with an early way to play them. It runs as a static site on GitHub Pages and reads the game files straight from your computer. Nothing is uploaded, and this repository contains no Rain World files.

## Using it

1. Open the site.
2. Click **Choose game folder** and pick your Rain World folder (the one that contains `RainWorld_Data`). Picking `RainWorld_Data/StreamingAssets` directly is enough for browsing, but not for playing.
3. Pick a region to see its map, then click a room.

The **Choose game folder** button uses the File System Access API (Chrome, Edge, Opera). In other browsers it falls back to the folder upload dialog, which lists every file first but still never sends anything anywhere. Dropping the folder onto the page also works.

## Playing a room (early test)

Open a base game room and click **Play here**. The site loads the game code from your folder, prepares it in your browser's memory and starts slugcat in that room. The first start takes about 20 to 40 seconds. After that, other rooms open in a few seconds until you reload the page.

- **You need the whole Rain World folder**, not just `StreamingAssets`, because the game code is in `RainWorld_Data/Managed`.
- **Keys:** arrows or WASD to move, Z or Space to jump, X to throw, Shift or C to pick up and eat, R to restart, Esc to close.
- **Tested with** game version 1.11.8 from Steam, in Edge on Windows. Other versions may not start.

What is missing so far:

- No sound, menus or saving.
- No rain timer. Creatures are active.
- Lighting, shadows, decals, fog and water are simplified or left out. Distant scenery such as clouds is not drawn.
- You can walk between rooms, but not through gates into another region.
- Base game only: Downpour, The Watcher and mods are off.
- Crowded rooms may run slowly. See the [speed test](docs/speed-test.md).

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
| `RainWorld_Data/Managed/*.dll` | Game code, only when you click **Play here** |
| `globalgamemanagers`, `resources.assets` | Sprite sheets and fonts, only when playing |
| `text`, `soundeffects`, `illustrations`, `decals`, `world/gates` | Game data, only when playing |

It also looks in `StreamingAssets/mods/*/world` (Downpour and other DLC ship there) and supports the pre-1.9 `World/Regions/<XX>/Rooms` layout.

## Known limits

- Level art colours are an approximation of the game's shader. Shadows, grime, decals and effect colours are not reproduced. Switch the **Art** menu to **Depth** or **Raw data** to see the underlying image data.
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
| `site/game/` | The Play panel, the worker that runs the game, the WebGL renderer and the reader for Unity's packed files |
| `site/game/runtime/` | Built output: the .NET runtime plus the runner. It contains no game code |
| `runner/Patch` | Prepares the player's DLLs in memory: native Unity calls get stand-ins and worker threads take turns |
| `runner/Shim` | The stand-ins for Unity, fonts, input and Steam |
| `runner/Runner` | Starts a session, steps it 40 times a second and passes sprite batches to the renderer |
| `runner/Host` | The program that starts in the browser and loads the rest |

After changing anything in `runner/`, rebuild with the .NET 10 SDK and your own copy of the game, then commit `site/game/runtime`:

```
RW_MANAGED="<game>/RainWorld_Data/Managed" runner/build.sh
```

The build uses the game's DLLs only as compile-time references. Never commit `runner/patched/`, which holds modified game code.

## Deployment

`.github/workflows/pages.yml` runs the tests and publishes `site/` to GitHub Pages on every push to `main` or `master`. In the repository settings, set **Pages → Build and deployment → Source** to **GitHub Actions** once.

## Please do not commit game files

Rain World is by Videocult. Its files belong to its owners and must stay on each player's machine. `.gitignore` and a CI check block common game file paths.
