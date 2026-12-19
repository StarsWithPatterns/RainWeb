# RainWeb

A browser-based viewer for the regions and rooms of **your own** Rain World install. It runs as a static site on GitHub Pages and reads the game files straight from your computer. Nothing is uploaded, and this repository contains no Rain World files.

## Using it

1. Open the site.
2. Click **Choose game folder** and pick your Rain World folder (the one that contains `RainWorld_Data`). Picking `RainWorld_Data/StreamingAssets` directly is fastest.
3. Pick a region to see its map, then click a room.

The **Choose game folder** button uses the File System Access API (Chrome, Edge, Opera). In other browsers it falls back to the folder upload dialog, which lists every file first but still never sends anything anywhere. Dropping the folder onto the page also works.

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

It also looks in `StreamingAssets/mods/*/world` (Downpour and other DLC ship there) and supports the pre-1.9 `World/Regions/<XX>/Rooms` layout.

## Known limits

- Level art colours are an approximation of the game's shader. Shadows, grime, decals and effect colours are not reproduced. Switch the **Art** menu to **Depth** or **Raw data** to see the underlying image data.
- Region map layout uses the dev-tools positions from `map_<xx>.txt`. Use the **Room scale** slider if rooms overlap or sit far apart.
- It does not merge mod `modify/` patches into world files. When a room exists in both the base game and a mod, the room info bar lets you switch between versions.
- Workshop mods outside `StreamingAssets/mods` are not scanned.

## Development

No build step. Serve the `site/` folder with any static server, for example `python3 -m http.server -d site`.

Tests use synthetic, hand-made files and run with Node 20 or later:

```
node --test tests/*.test.mjs
```

## Deployment

`.github/workflows/pages.yml` runs the tests and publishes `site/` to GitHub Pages on every push to `main` or `master`. In the repository settings, set **Pages → Build and deployment → Source** to **GitHub Actions** once.

## Please do not commit game files

Rain World is by Videocult. Its files belong to its owners and must stay on each player's machine. `.gitignore` and a CI check block common game file paths.
