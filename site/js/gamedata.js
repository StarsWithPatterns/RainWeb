// Finds Rain World's data inside the folder the player picked and indexes
// regions and rooms. Supports the 1.9+ layout (world/xx, world/xx-rooms),
// the DLC/mod folders under StreamingAssets/mods, and the pre-1.9 layout
// (World/Regions/XX/Rooms).

import { parseWorld, parseMap, parseKeyValues } from './parsers.js';

// Where StreamingAssets may sit relative to the picked folder.
const STREAMING_ASSETS_CANDIDATES = [
  ['RainWorld_Data', 'StreamingAssets'],
  ['StreamingAssets'],
  [],
  ['Contents', 'Resources', 'Data', 'StreamingAssets'],          // macOS .app
  ['Rain World.app', 'Contents', 'Resources', 'Data', 'StreamingAssets'],
  ['Rain World', 'RainWorld_Data', 'StreamingAssets'],             // picked steamapps/common
  ['..'],
];

async function looksLikeStreamingAssets(vfs) {
  return (await vfs.isDir('world')) || (await vfs.isDir('World/Regions'));
}

export async function findStreamingAssets(vfs) {
  for (const cand of STREAMING_ASSETS_CANDIDATES) {
    if (cand[0] === '..') continue;
    const sub = cand.length ? await vfs.sub(cand) : vfs;
    if (sub && await looksLikeStreamingAssets(sub)) {
      return { vfs: sub, path: cand.join('/') || '.' };
    }
  }
  // The player may have picked a single region or the world folder itself.
  if (await vfs.isDir('regions') || (await vfs.list('')).some(n => /-rooms$/i.test(n.name))) {
    return { vfs, path: '.', worldOnly: true };
  }
  return null;
}

function regionName(acronym) { return acronym.toUpperCase(); }

// A "source" is a folder that can hold a world/ tree: the base game, or one
// mod folder (Downpour and The Watcher ship as mods under StreamingAssets/mods).
async function findSources(sa, worldOnly) {
  const sources = [];
  if (worldOnly) {
    sources.push({ id: 'picked', label: 'Picked folder', world: sa, legacy: await sa.sub('regions') ? sa : null });
    return sources;
  }
  sources.push({
    id: 'base', label: 'Base game',
    world: await sa.sub('world'),
    legacy: await sa.sub('World/Regions') ? sa : null,
    root: sa,
  });
  for (const mod of await sa.list('mods')) {
    if (mod.kind !== 'directory') continue;
    const modVfs = await sa.sub(['mods', mod.name]);
    // Mods may keep versioned content in newest/ or similar.
    for (const sub of ['', 'newest']) {
      const base = sub ? await modVfs.sub(sub) : modVfs;
      if (!base) continue;
      const world = await base.sub('world');
      if (world) {
        sources.push({ id: `mod:${mod.name}${sub ? '/' + sub : ''}`, label: `Mod: ${mod.name}`, world, root: base });
      }
    }
  }
  return sources;
}

export class Game {
  constructor(sa, info) {
    this.sa = sa;
    this.info = info;
    this.sources = [];
    this.regions = new Map();   // ACRONYM -> region
    this.roomIndex = new Map(); // ROOM_NAME -> [{ source, dir, file, settings, images }]
    this.palettes = new Map();  // number -> File
    this.warnings = [];
  }

  static async load(vfs, onProgress = () => {}) {
    onProgress('Looking for StreamingAssets…');
    const found = await findStreamingAssets(vfs);
    if (!found) {
      throw new Error('This folder does not look like a Rain World install. Pick the game folder (the one containing RainWorld_Data), or RainWorld_Data/StreamingAssets.');
    }
    const game = new Game(found.vfs, found);
    game.sources = await findSources(found.vfs, found.worldOnly);
    onProgress('Indexing regions…');
    await game.indexRegions();
    onProgress('Indexing rooms…');
    await game.indexRooms(onProgress);
    await game.indexPalettes();
    return game;
  }

  async indexRegions() {
    for (const src of this.sources) {
      // 1.9+: world/<xx>/world_<xx>.txt
      if (src.world) {
        for (const dir of await src.world.list('')) {
          if (dir.kind !== 'directory' || /-rooms$/i.test(dir.name)) continue;
          const acr = dir.name;
          const worldFile = (await src.world.list(acr)).find(f => f.kind === 'file' && f.name.toLowerCase() === `world_${acr.toLowerCase()}.txt`);
          if (!worldFile) continue;
          this.addRegion(acr, src, await src.world.sub(acr), worldFile.name);
        }
      }
      // Pre-1.9: World/Regions/<XX>/world_<XX>.txt
      const legacyRoot = src.legacy ? await src.legacy.sub(src.id === 'picked' ? 'regions' : 'World/Regions') : null;
      if (legacyRoot) {
        for (const dir of await legacyRoot.list('')) {
          if (dir.kind !== 'directory') continue;
          const files = await legacyRoot.list(dir.name);
          const worldFile = files.find(f => f.kind === 'file' && /^world_.*\.txt$/i.test(f.name));
          if (!worldFile) continue;
          this.addRegion(dir.name, src, await legacyRoot.sub(dir.name), worldFile.name, true);
        }
      }
    }
  }

  addRegion(acr, source, dirVfs, worldFileName, legacy = false) {
    const key = regionName(acr);
    let region = this.regions.get(key);
    if (!region) {
      region = { acronym: key, displayName: null, variants: [] };
      this.regions.set(key, region);
    }
    region.variants.push({ source, dir: dirVfs, worldFileName, legacy });
  }

  // Every folder that holds room files: world/*-rooms, world/gates,
  // and legacy World/Regions/*/Rooms and World/Gates.
  async roomDirs() {
    const dirs = [];
    for (const src of this.sources) {
      if (src.world) {
        for (const d of await src.world.list('')) {
          if (d.kind === 'directory' && (/-rooms$/i.test(d.name) || /^gates$/i.test(d.name) || /^shelters$/i.test(d.name))) {
            dirs.push({ source: src, vfs: await src.world.sub(d.name), label: `${src.label} / world/${d.name}` });
          }
        }
      }
      if (src.legacy) {
        const regionsPath = src.id === 'picked' ? 'regions' : 'World/Regions';
        for (const d of await src.legacy.list(regionsPath)) {
          if (d.kind !== 'directory') continue;
          const rooms = await src.legacy.sub([...regionsPath.split('/'), d.name, 'Rooms']);
          if (rooms) dirs.push({ source: src, vfs: rooms, label: `${src.label} / ${regionsPath}/${d.name}/Rooms` });
        }
        const gates = await src.legacy.sub(src.id === 'picked' ? 'gates' : 'World/Gates');
        if (gates) dirs.push({ source: src, vfs: gates, label: `${src.label} / World/Gates` });
      }
    }
    return dirs;
  }

  async indexRooms(onProgress) {
    const dirs = await this.roomDirs();
    let i = 0;
    for (const d of dirs) {
      onProgress(`Indexing rooms… ${++i}/${dirs.length}`);
      const entries = await d.vfs.list('');
      const byLower = new Map(entries.map(e => [e.name.toLowerCase(), e]));
      for (const e of entries) {
        if (e.kind !== 'file') continue;
        const m = /^(.+)\.txt$/i.exec(e.name);
        if (!m || /_settings(-[a-z0-9]+)?$/i.test(m[1])) continue;
        const name = m[1];
        const lower = name.toLowerCase();
        const images = [];
        for (let k = 1; byLower.has(`${lower}_${k}.png`); k++) images.push(byLower.get(`${lower}_${k}.png`).name);
        const entry = {
          name,
          source: d.source,
          dir: d.vfs,
          dirLabel: d.label,
          file: e.name,
          settings: byLower.has(`${lower}_settings.txt`) ? byLower.get(`${lower}_settings.txt`).name : null,
          images,
        };
        const key = name.toUpperCase();
        if (!this.roomIndex.has(key)) this.roomIndex.set(key, []);
        this.roomIndex.get(key).push(entry);
      }
    }
  }

  async indexPalettes() {
    // Base game first so it wins when a mod ships a palette with the same number.
    const roots = [this.sa, ...this.sources.filter(s => s.root && s.root !== this.sa).map(s => s.root)];
    for (const root of roots) {
      for (const f of await root.list('palettes')) {
        const m = /^palette(-?\d+)\.png$/i.exec(f.name);
        if (m && !this.palettes.has(+m[1])) this.palettes.set(+m[1], f);
      }
    }
  }

  // Room files for a name; base game copies come first.
  roomEntries(name) {
    return this.roomIndex.get(String(name).toUpperCase()) || [];
  }

  async loadRegion(acr, variantIndex = 0) {
    const region = this.regions.get(acr);
    const v = region.variants[variantIndex];
    const worldText = await v.dir.readText(v.worldFileName);
    const world = parseWorld(worldText);
    const files = await v.dir.list('');
    const mapFile = files.find(f => /^map_[^.]*\.txt$/i.test(f.name) && f.name.toLowerCase().replace(/^map_|\.txt$/g, '') === acr.toLowerCase())
      || files.find(f => /^map_.*\.txt$/i.test(f.name));
    const map = mapFile ? parseMap(await (await mapFile.getFile()).text()) : null;
    const propsFile = files.find(f => f.name.toLowerCase() === 'properties.txt');
    const properties = propsFile ? parseKeyValues(await (await propsFile.getFile()).text()) : {};
    const nameFile = files.find(f => f.name.toLowerCase() === 'displayname.txt');
    const displayName = nameFile ? (await (await nameFile.getFile()).text()).trim() : null;
    if (displayName) region.displayName = displayName;
    return { acronym: acr, variant: v, world, map, properties, displayName };
  }

  async loadPalette(n) {
    const node = this.palettes.get(n) ?? this.palettes.get(0);
    return node ? node.getFile() : null;
  }
}
