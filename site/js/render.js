// Drawing helpers: room geometry, level art, and an approximate palette
// decode of the level images.

import { TILE, TILE_PX, CAMERA_W, CAMERA_H } from './parsers.js';

const GEO_COLORS = {
  [TILE.SOLID]: 'rgba(40, 44, 52, 0.85)',
  [TILE.SLOPE]: 'rgba(70, 76, 90, 0.85)',
  [TILE.FLOOR]: 'rgba(150, 160, 175, 0.9)',
  [TILE.SHORTCUT_ENTRANCE]: 'rgba(255, 200, 60, 0.95)',
};

export function drawGeometry(ctx, room, opts = {}) {
  const s = TILE_PX;
  const { width: W, height: H } = room;
  for (let y = 0; y < H; y++) {
    for (let x = 0; x < W; x++) {
      const t = room.tile(x, y);
      const px = x * s, py = y * s;
      if (t === TILE.SOLID) {
        ctx.fillStyle = GEO_COLORS[t];
        ctx.fillRect(px, py, s, s);
      } else if (t === TILE.SLOPE) {
        drawSlope(ctx, room, x, y);
      } else if (t === TILE.FLOOR) {
        ctx.fillStyle = GEO_COLORS[t];
        ctx.fillRect(px, py, s, s / 4);
      } else if (t === TILE.SHORTCUT_ENTRANCE) {
        ctx.fillStyle = GEO_COLORS[t];
        ctx.fillRect(px + 2, py + 2, s - 4, s - 4);
      }
      if (opts.features === false) continue;
      if (room.has(x, y, 1)) { ctx.fillStyle = 'rgba(200,180,140,0.9)'; ctx.fillRect(px + s / 2 - 2, py, 4, s); }
      if (room.has(x, y, 2)) { ctx.fillStyle = 'rgba(200,180,140,0.9)'; ctx.fillRect(px, py + s / 2 - 2, s, 4); }
      if (room.has(x, y, 3)) { ctx.fillStyle = 'rgba(255,255,255,0.6)'; ctx.fillRect(px + s / 2 - 3, py + s / 2 - 3, 6, 6); }
      if (room.has(x, y, 4)) marker(ctx, px, py, '#ff5050', 'E');
      if (room.has(x, y, 5)) marker(ctx, px, py, '#c070ff', 'D');
      if (room.has(x, y, 9)) marker(ctx, px, py, '#70d0ff', 'S');
      if (room.has(x, y, 11)) { ctx.fillStyle = 'rgba(255,80,80,0.4)'; ctx.fillRect(px, py, s, s); }
      if (room.has(x, y, 7)) { ctx.fillStyle = 'rgba(255,230,90,0.35)'; ctx.fillRect(px, py, s, s); }
    }
  }
  if (room.waterLevel >= 0) {
    // Water level counts tiles up from the bottom of the room.
    const top = (H - room.waterLevel) * s;
    ctx.fillStyle = 'rgba(60, 120, 220, 0.25)';
    ctx.fillRect(0, top, W * s, H * s - top);
  }
}

function marker(ctx, px, py, color, letter) {
  ctx.fillStyle = color;
  ctx.fillRect(px, py, TILE_PX, TILE_PX);
  ctx.fillStyle = '#000';
  ctx.font = 'bold 14px system-ui, sans-serif';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  ctx.fillText(letter, px + TILE_PX / 2, py + TILE_PX / 2 + 1);
}

// Slopes point toward the open diagonal: fill the triangle whose corner
// touches the two solid neighbours.
function drawSlope(ctx, room, x, y) {
  const s = TILE_PX, px = x * s, py = y * s;
  const solid = (dx, dy) => {
    const nx = x + dx, ny = y + dy;
    if (nx < 0 || ny < 0 || nx >= room.width || ny >= room.height) return true;
    return room.tile(nx, ny) === TILE.SOLID;
  };
  const left = solid(-1, 0), right = solid(1, 0), up = solid(0, -1), down = solid(0, 1);
  ctx.fillStyle = GEO_COLORS[TILE.SLOPE];
  ctx.beginPath();
  if (down && left) { ctx.moveTo(px, py); ctx.lineTo(px, py + s); ctx.lineTo(px + s, py + s); }
  else if (down && right) { ctx.moveTo(px + s, py); ctx.lineTo(px + s, py + s); ctx.lineTo(px, py + s); }
  else if (up && left) { ctx.moveTo(px, py); ctx.lineTo(px + s, py); ctx.lineTo(px, py + s); }
  else { ctx.moveTo(px, py); ctx.lineTo(px + s, py); ctx.lineTo(px + s, py + s); }
  ctx.closePath();
  ctx.fill();
}

export function drawCameraFrames(ctx, room) {
  ctx.save();
  ctx.lineWidth = 3;
  ctx.font = 'bold 28px system-ui, sans-serif';
  ctx.textAlign = 'left';
  ctx.textBaseline = 'top';
  room.cameras.forEach((c, i) => {
    ctx.strokeStyle = 'rgba(120, 220, 255, 0.8)';
    ctx.setLineDash([16, 10]);
    ctx.strokeRect(c.x, c.y, CAMERA_W, CAMERA_H);
    ctx.setLineDash([]);
    ctx.fillStyle = 'rgba(120, 220, 255, 0.9)';
    ctx.fillText(`cam ${i + 1}`, c.x + 10, c.y + 8);
  });
  ctx.restore();
}

// ---- Level art ----------------------------------------------------------

export async function fileToImageData(file) {
  const bmp = await createImageBitmap(file, { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
  const c = new OffscreenCanvas(bmp.width, bmp.height);
  const g = c.getContext('2d', { willReadFrequently: true });
  g.drawImage(bmp, 0, 0);
  return g.getImageData(0, 0, bmp.width, bmp.height);
}

export function imageDataToCanvas(img) {
  const c = document.createElement('canvas');
  c.width = img.width;
  c.height = img.height;
  c.getContext('2d').putImageData(img, 0, 0);
  return c;
}

// Level images store data, not colours. Red holds lighting and depth:
// above 90 means sunlit (subtract 90), then (red-1)/30 picks one of three
// shading rows and (red-1)%30 is the depth (0-29), which indexes the palette
// column. Pure white is sky. This is an approximation of the game's shader:
// no shadows, grime, decals, or effect colours.
export function decodeLevel(img, palette, opts = {}) {
  const out = new ImageData(img.width, img.height);
  const src = img.data, dst = out.data;
  const mode = opts.mode || 'palette';
  const pal = palette ? palette.data : null;
  const pw = palette ? palette.width : 0;
  const ph = palette ? palette.height : 0;
  const rainOffset = opts.rain && ph >= 16 ? 8 : 0;
  const pget = (x, y) => {
    const i = (Math.min(ph - 1, y) * pw + Math.min(pw - 1, x)) * 4;
    return [pal[i], pal[i + 1], pal[i + 2]];
  };
  const sky = pal ? pget(0, rainOffset) : [40, 40, 50];
  const fog = pal ? pget(1, rainOffset) : [128, 128, 128];
  const fogAmount = opts.fog ?? 0.35;

  for (let i = 0; i < src.length; i += 4) {
    const r = src[i], g = src[i + 1], b = src[i + 2];
    let cr, cg, cb;
    if ((r === 255 && g === 255 && b === 255) || r === 0) {
      [cr, cg, cb] = sky;
    } else {
      let red = r;
      const sun = red > 90;
      if (sun) red -= 90;
      const shade = Math.max(0, Math.min(2, Math.floor((red - 1) / 30)));
      const depth = (red - 1) % 30;
      if (mode === 'depth') {
        const v = Math.round(255 - depth * 7.5);
        const lit = sun ? 1 : 0.75;
        cr = v * lit; cg = v * lit; cb = v * lit * (sun ? 0.95 : 1.1);
      } else if (pal) {
        const row = rainOffset + (sun ? 2 : 5) + shade;
        [cr, cg, cb] = pget(depth, row);
        const f = (depth / 29) * fogAmount;
        cr += (fog[0] - cr) * f; cg += (fog[1] - cg) * f; cb += (fog[2] - cb) * f;
        if (g >= 1 && g <= 3 && b > 0) {
          // Effect colour areas: tint toward a neutral accent so they show up.
          const t = (b / 255) * 0.5;
          const accent = g === 1 ? [200, 90, 140] : g === 2 ? [90, 170, 200] : [240, 240, 240];
          cr += (accent[0] - cr) * t; cg += (accent[1] - cg) * t; cb += (accent[2] - cb) * t;
        }
      } else {
        const v = 255 - depth * 7;
        cr = cg = cb = v;
      }
    }
    dst[i] = cr; dst[i + 1] = cg; dst[i + 2] = cb; dst[i + 3] = 255;
  }
  return out;
}
