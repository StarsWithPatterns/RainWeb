// Parsers for Rain World's plain-text world and room files.
// Pure functions with no DOM access, so they can be unit tested in Node.

function lines(text) {
  return String(text).replace(/^\uFEFF/, '').split(/\r?\n/);
}

function stripComment(line) {
  const i = line.indexOf('//');
  return (i >= 0 ? line.slice(0, i) : line).trim();
}

// world_xx.txt
//   ROOMS
//   SU_A01 : SU_A02, SU_C01, DISCONNECTED
//   SU_S01 : SU_A02 : SHELTER
//   END ROOMS
// Other sections (CONDITIONAL LINKS, CREATURES, BAT MIGRATION BLOCKAGES)
// are kept as raw lines.
export function parseWorld(text) {
  const rooms = [];
  const sections = {};
  let section = null;
  for (const raw of lines(text)) {
    const line = stripComment(raw);
    if (!line) continue;
    if (/^END\s+/i.test(line)) { section = null; continue; }
    if (section === null) {
      section = line.toUpperCase();
      sections[section] = [];
      continue;
    }
    sections[section].push(line);
    if (section !== 'ROOMS') continue;
    const parts = line.split(':').map(s => s.trim());
    const name = parts[0];
    if (!name) continue;
    const connections = parts[1]
      ? parts[1].split(',').map(s => s.trim()).filter(Boolean)
      : [];
    const tags = parts.slice(2).map(s => s.toUpperCase()).filter(Boolean);
    rooms.push({ name, connections, tags });
  }
  return { rooms, sections };
}

// map_xx.txt (written by the in-game dev tools map page)
//   SU_A01: 1234.5><678.9><12.3><45.6><0><Outskirts
//   Connection: SU_A01,SU_A02,10,20,30,40,1,3
// The first pair is the map canvas position and the second the dev map
// position; layer and subregion follow. Unknown fields are ignored.
export function parseMap(text) {
  const rooms = new Map();
  const connections = [];
  for (const raw of lines(text)) {
    const line = raw.trim();
    if (!line) continue;
    const colon = line.indexOf(':');
    if (colon < 0) continue;
    const key = line.slice(0, colon).trim();
    const value = line.slice(colon + 1).trim();
    if (key.toLowerCase() === 'connection') {
      const p = value.split(',').map(s => s.trim());
      if (p.length >= 6) {
        connections.push({
          a: p[0], b: p[1],
          ax: +p[2], ay: +p[3], bx: +p[4], by: +p[5],
          adir: p[6] !== undefined ? +p[6] : null,
          bdir: p[7] !== undefined ? +p[7] : null,
        });
      }
      continue;
    }
    const f = value.split('><');
    if (f.length < 2) continue;
    const num = i => (f[i] !== undefined && f[i] !== '' && !isNaN(+f[i]) ? +f[i] : null);
    rooms.set(key.toUpperCase(), {
      name: key,
      canvasX: num(0), canvasY: num(1),
      devX: num(2), devY: num(3),
      layer: num(4) ?? 0,
      subregion: f[5] ?? '',
    });
  }
  return { rooms, connections };
}

// Key: value files such as properties.txt and <room>_settings.txt.
export function parseKeyValues(text) {
  const out = {};
  for (const raw of lines(text)) {
    const line = stripComment(raw);
    const i = line.indexOf(':');
    if (i <= 0) continue;
    const k = line.slice(0, i).trim();
    if (!(k in out)) out[k] = line.slice(i + 1).trim();
  }
  return out;
}

export const TILE = { AIR: 0, SOLID: 1, SLOPE: 2, FLOOR: 3, SHORTCUT_ENTRANCE: 4 };

// Feature codes found after the tile type in the geometry line.
export const FEATURE = {
  1: 'vertical beam',
  2: 'horizontal beam',
  3: 'shortcut',
  4: 'room exit',
  5: 'creature den',
  6: 'wall behind',
  7: 'hive',
  8: 'waterfall',
  9: 'scavenger den',
  10: 'garbage hole',
  11: 'worm grass',
  12: 'NPC transport',
};

// Room geometry file <room>.txt, as written by the level editor:
//   line 0: room name
//   line 1: W*H|waterLevel|waterInFront
//   line 2: light angle
//   line 3: camera positions "x,y|x,y" (pixels, measured from the room's top)
//   line 4: border type
//   ...
//   geometry line: W*H cells "type,feature,feature|", column by column,
//   each column running top to bottom.
export function parseRoom(text) {
  const ls = lines(text);
  const name = (ls[0] || '').trim();
  const dims = (ls[1] || '').split('|');
  const wh = (dims[0] || '').split('*').map(n => parseInt(n, 10));
  const width = wh[0] | 0;
  const height = wh[1] | 0;
  if (!(width > 0 && height > 0)) throw new Error(`Not a room file: bad size line "${ls[1] || ''}"`);
  const waterLevel = dims[1] !== undefined ? parseInt(dims[1], 10) : -1;

  const cameras = (ls[3] || '')
    .split('|')
    .map(s => s.split(',').map(Number))
    .filter(p => p.length >= 2 && p.every(n => !isNaN(n)))
    .map(([x, y]) => ({ x, y }));

  const border = (ls[4] || '').replace(/^Border:\s*/i, '').trim();

  // Find the geometry line by its cell count rather than a fixed index,
  // because older and newer editors put different lines before it.
  const n = width * height;
  let geoLine = null;
  for (let i = 5; i < ls.length; i++) {
    const cells = ls[i].split('|');
    if (cells.length >= n && /^\d/.test(cells[0])) { geoLine = cells; break; }
  }

  const types = new Uint8Array(n);
  const features = new Uint16Array(n); // bit (code) set for each feature
  if (geoLine) {
    for (let i = 0; i < n; i++) {
      const parts = geoLine[i].split(',');
      // File order is column-major: x = i / height, y = i % height.
      const x = Math.floor(i / height);
      const y = i % height;
      const idx = y * width + x;
      types[idx] = parseInt(parts[0], 10) || 0;
      let f = 0;
      for (let j = 1; j < parts.length; j++) {
        const code = parseInt(parts[j], 10);
        if (code > 0 && code < 16) f |= 1 << code;
      }
      features[idx] = f;
    }
  }

  return {
    name, width, height, waterLevel, cameras, border,
    hasGeometry: !!geoLine,
    types, features,
    tile(x, y) { return types[y * width + x]; },
    has(x, y, code) { return (features[y * width + x] & (1 << code)) !== 0; },
  };
}

// Only the header lines, for cheap region map sizing.
export function parseRoomHeader(text) {
  const ls = lines(String(text).slice(0, 4096));
  const wh = (ls[1] || '').split('|')[0].split('*').map(n => parseInt(n, 10));
  return { width: wh[0] | 0, height: wh[1] | 0 };
}

// Camera image placement in room pixels, measured from the room's top-left.
// The game reads cameras as (x, -(800 - H*20 + y)) in bottom-up coordinates,
// which puts the top of each 1400x800 image at y pixels below the room top.
export const CAMERA_W = 1400;
export const CAMERA_H = 800;
export const TILE_PX = 20;
export function cameraRect(room, cam) {
  return { x: cam.x, y: cam.y, w: CAMERA_W, h: CAMERA_H };
}
