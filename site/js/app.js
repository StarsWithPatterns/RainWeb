import { VFS } from './vfs.js';
import { Game, findStreamingAssets } from './gamedata.js';
import { parseRoom, parseRoomHeader, parseKeyValues, TILE_PX, CAMERA_W, CAMERA_H, FEATURE } from './parsers.js';
import * as pack from './pack.js';
import { readZip, gameFiles } from './zip.js';
import { remove, get } from './store.js';
import { addedMods, removeMod } from './mods.js';
import { Player, collect, toStore, gameCode } from '../game/play.js';
import { prepared, forget, modNotes } from '../game/prepare.js';
import { drawGeometry, drawCameraFrames, fileToImageData, imageDataToCanvas, decodeLevel } from './render.js';

const $ = id => document.getElementById(id);
const els = {
  status: $('status'), regions: $('regions'),
  filter: $('filter'), title: $('view-title'), sub: $('view-sub'), stage: $('stage'),
  canvas: $('canvas'), hover: $('hover'), info: $('room-info'),
  roomControls: $('room-controls'), mapControls: $('map-controls'),
  artMode: $('art-mode'), paletteNum: $('palette-num'), rain: $('rain'),
  showGeo: $('show-geo'), showCams: $('show-cams'), fit: $('fit'),
  mapMode: $('map-mode'), mapScale: $('map-scale'), mapFit: $('map-fit'),
};

let game = null;
let picked = null; // the folder the player chose, which also holds the game code
const regionCache = new Map(); // acronym -> loaded region
let current = null;            // { kind: 'room' | 'map', ... }

function setStatus(msg, isError = false) {
  els.status.textContent = msg || '';
  els.status.classList.toggle('error', isError);
}

// ---- The loader ------------------------------------------------------------------

const loader = { root: $('loader'), name: $('folder-name'), start: $('start'), forget: $('forget'), status: $('loader-status'), viewer: $('viewer') };
let copying = null; // the copy into the browser's storage, while it runs

function tell(msg, isError = false) {
  loader.status.hidden = !msg; loader.status.textContent = msg || ''; loader.status.classList.toggle('error', isError);
}
function show(name, size) {
  loader.name.textContent = name ? `${name}${size ? ` (${pack.readable(size)})` : ''}` : 'none chosen'; loader.start.disabled = !name; loader.forget.hidden = !name;
}
// Finds StreamingAssets inside the chosen folder.
async function ready() {
  if (!picked) throw new Error('Choose your game files first.');
  const found = await findStreamingAssets(picked);
  if (!found || found.worldOnly) throw new Error('This does not look like Rain World. Choose the whole Rain World folder, or a zip of it.');
  return found;
}
// Gets the slow part of starting the game out of the way before Play is pressed. Problems are shown by Play itself.
async function warm() {
  try { const found = await ready(), dlls = await gameCode(picked, found.path); if (dlls.length) await prepared(dlls); } catch (err) { console.warn('not prepared ahead of time', err); }
}
// Uses a newly chosen folder right away, and copies what the game needs into the browser in the meantime.
async function choose(vfs, name) {
  copying?.cancel(); copying = null; picked = null; game = null; if (player.open) player.close(); player.stop(); show(null); tell('Looking through the folder…');
  try {
    picked = vfs; const found = await ready(), got = await collect(vfs, found.vfs, found.path, n => tell(`Looking through the folder… ${n} files`));
    show(name); warm(); if (!pack.supported()) { tell('This browser cannot save the files, so you will need to choose them each time.'); return; }
    const files = toStore(got), size = files.reduce((n, f) => n + f[1].size, 0); show(name, size);
    navigator.storage.persist?.().catch(() => {}); // asks the browser not to clear them when space runs low
    const job = copying = pack.save(name, files, p => { if (copying === job) tell(`Saving the game files in this browser… ${Math.round(p * 100)}%. You can play while this runs.`); });
    tell('Saving the game files in this browser…'); await job.done;
    if (copying !== job) return; copying = null; tell('Saved. Next time you can press Play straight away.');
  } catch (err) {
    if (err.name === 'AbortError') return; console.error(err);
    if (copying) { copying = null; tell(`Could not save the game files: ${err.message}. You can still play now, but you will need to choose them again next time.`, true); }
    else { picked = null; show(null); tell(err.message, true); }
  }
}
// A zip has to be unpacked into the browser before the game can read it, so this one has to finish before Play works.
async function chooseZip(file) {
  copying?.cancel(); copying = null; picked = null; game = null; if (player.open) player.close(); player.stop(); show(null); tell('Looking through the zip…');
  try {
    if (!pack.supported() || typeof DecompressionStream === 'undefined') throw new Error('This browser cannot unpack the zip. Unpack it yourself and choose the folder.');
    const name = file.name.replace(/\.zip$/i, ''), vfs = VFS.fromFileList(gameFiles(await readZip(file), name)), found = await findStreamingAssets(vfs);
    if (!found || found.worldOnly) throw new Error('There is no Rain World in this zip. It needs to hold the whole Rain World folder, with RainWorld_Data in it.');
    const files = toStore(await collect(vfs, found.vfs, found.path)), size = files.reduce((n, f) => n + f[1].size, 0);
    const job = copying = pack.save(name, files, p => { if (copying === job) tell(`Unpacking the zip into this browser… ${Math.round(p * 100)}% of ${pack.readable(size)}. You can play when it is done.`); }, file);
    tell('Unpacking the zip into this browser…'); await job.done; if (copying !== job) return;
    const saved = await pack.load(); if (!saved) throw new Error('the unpacked files could not be read back');
    copying = null; picked = VFS.fromFileList(saved.files); show(saved.name, saved.size); warm(); tell('Ready. Next time you can press Play straight away, without the zip.');
  } catch (err) {
    if (err.name === 'AbortError') return; console.error(err); const was = copying; copying = null; picked = null; show(null); tell(was ? `Could not unpack the zip: ${err.message}.` : err.message, true);
  }
}
addEventListener('beforeunload', e => { if (copying) e.preventDefault(); }); // closing now would lose the copy

const menu = open => { $('pick-menu').hidden = !open; $('pick').setAttribute('aria-expanded', open); };
$('pick').addEventListener('click', () => { menu($('pick-menu').hidden); if (!$('pick-menu').hidden) $('pick-dir').focus(); });
document.addEventListener('click', e => { if (!e.target.closest?.('.pick')) menu(false); });
document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('pick-menu').hidden) { menu(false); $('pick').focus(); } });
$('pick-zip').addEventListener('click', () => { menu(false); $('zip-input').click(); });
$('zip-input').addEventListener('change', e => { const f = e.target.files?.[0]; if (f) chooseZip(f); e.target.value = ''; });
$('pick-dir').addEventListener('click', async () => {
  menu(false);
  if (!window.showDirectoryPicker) { $('pick-input').click(); return; }
  try { const h = await window.showDirectoryPicker({ id: 'rainworld', mode: 'read' }); await choose(VFS.fromHandle(h), h.name); } catch (err) { if (err.name !== 'AbortError') tell(err.message, true); }
});
$('pick-input').addEventListener('change', e => { if (e.target.files?.length) { const vfs = VFS.fromFileList(e.target.files); choose(vfs, vfs.label); e.target.value = ''; } });
loader.start.addEventListener('click', async () => {
  if (!copying) tell(''); loader.start.blur();
  try { const found = await ready(); await player.play(picked, found.vfs, found.path, /[#&]room=([\w@]+)/.exec(location.hash)?.[1] ?? ''); } catch (err) { tell(err.message, true); }
});
loader.forget.addEventListener('click', async () => { copying?.cancel(); copying = null; player.stop(); picked = null; game = null; await pack.remove(); await remove('mods').catch(() => {}); await forget(); show(null); tell(''); });
pack.load().then(p => { if (p && !picked && !copying) { picked = VFS.fromFileList(p.files); show(p.name, p.size); warm(); if (!p.files.some(f => f.path.includes('/StreamingAssets/mods/'))) tell('Choose the game files once more to add Downpour and Dev Tools. The files saved by the older version of this page do not include them.'); } });

// Performance settings, kept in this browser.
const perf = { scale: $('set-scale'), fps: $('set-fps'), quality: $('set-quality'), sharp: $('set-sharp'), touch: $('set-touch') };
try { for (const [k, v] of Object.entries(JSON.parse(localStorage.getItem('performance') ?? '{}'))) if (perf[k]) { if (k === 'sharp') perf[k].checked = v; else if ([...perf[k].options].some(o => o.value === String(v))) perf[k].value = v; } } catch { /* unreadable settings are ignored */ }
const perfNow = () => ({ scale: +perf.scale.value, fps: +perf.fps.value, quality: perf.quality.value, sharp: perf.sharp.checked, touch: perf.touch.value });
const perfChanged = () => { const p = perfNow(); try { localStorage.setItem('performance', JSON.stringify(p)); } catch { /* private window */ } player.set(p); };
for (const el of Object.values(perf)) el.addEventListener('change', perfChanged);

// Ctrl+Q opens the folder with the write-up of how this works, also while the game is running.
const ABOUT = 'https://drive.google.com/drive/folders/1uj4LpxDWzp_PX6aFcRbTeVQPUmHTrXj2?usp=sharing';
document.addEventListener('keydown', e => {
  if (!e.ctrlKey || e.shiftKey || e.altKey || e.metaKey || e.key.toLowerCase() !== 'q') return;
  e.preventDefault(); if (!e.repeat) window.open(ABOUT, '_blank', 'noopener');
});

// Dropping the folder or the zip on the page works too.
document.addEventListener('dragover', e => e.preventDefault());
document.addEventListener('drop', async e => {
  e.preventDefault();
  const item = [...(e.dataTransfer?.items || [])].find(i => i.kind === 'file'); if (!item) return;
  try {
    const file = item.getAsFile(); if (file && /\.zip$/i.test(file.name)) { await chooseZip(file); return; }
    const entry = item.webkitGetAsEntry?.(), h = await item.getAsFileSystemHandle?.();
    if (h?.kind === 'directory') await choose(VFS.fromHandle(h), h.name);
    else if (entry?.isDirectory) await choose(VFS.fromEntry(entry), entry.name);
    else tell('Drop the Rain World folder, or a zip of it.', true);
  } catch (err) { tell(err.message, true); }
});

$('tab-viewer').addEventListener('click', async () => {
  try {
    await ready();
    if (!game) { tell('Reading the rooms…'); game = await Game.load(picked, tell); regionCache.clear(); buildRegionList(); showEmpty(); }
    tell(''); setStatus(`${game.regions.size} regions, ${game.roomIndex.size} rooms`);
    loader.root.hidden = true; loader.viewer.hidden = false; document.querySelector('.credit').hidden = true; resizeCanvas();
  } catch (err) { tell(err.message, true); }
});
$('viewer-back').addEventListener('click', () => { loader.viewer.hidden = true; loader.root.hidden = false; document.querySelector('.credit').hidden = false; });

// ---- Sidebar ---------------------------------------------------------------

function buildRegionList() {
  els.regions.textContent = '';
  const sorted = [...game.regions.values()].sort((a, b) => a.acronym.localeCompare(b.acronym));
  for (const region of sorted) {
    const wrap = document.createElement('div');
    wrap.className = 'region';
    wrap.dataset.acr = region.acronym;
    const btn = document.createElement('button');
    const label = document.createElement('span');
    const acr = document.createElement('span');
    acr.className = 'acr';
    acr.textContent = region.acronym;
    const name = document.createElement('span');
    name.className = 'name';
    name.textContent = region.displayName || '';
    label.append(acr, name);
    const count = document.createElement('span');
    count.className = 'count';
    count.textContent = region.variants.length > 1 ? `${region.variants.length} versions` : '';
    btn.append(label, count);
    btn.addEventListener('click', () => toggleRegion(wrap, region.acronym));
    wrap.append(btn);
    els.regions.append(wrap);
  }
  // Fetch display names in the background.
  (async () => {
    for (const region of sorted) {
      try {
        const loaded = await getRegion(region.acronym);
        const nameEl = els.regions.querySelector(`.region[data-acr="${CSS.escape(region.acronym)}"] .name`);
        if (nameEl && loaded.displayName) nameEl.textContent = loaded.displayName;
      } catch { /* shown when opened */ }
    }
  })();
}

async function getRegion(acr) {
  if (!regionCache.has(acr)) regionCache.set(acr, game.loadRegion(acr));
  return regionCache.get(acr);
}

async function toggleRegion(wrap, acr) {
  const open = wrap.classList.toggle('open');
  wrap.querySelector('.rooms')?.remove();
  if (!open) return;
  let region;
  try {
    region = await getRegion(acr);
  } catch (err) {
    setStatus(`Could not read ${acr}: ${err.message}`, true);
    return;
  }
  const ul = document.createElement('ul');
  ul.className = 'rooms';
  const mapLi = document.createElement('li');
  const mapBtn = document.createElement('button');
  mapBtn.textContent = 'Region map';
  mapBtn.style.color = 'var(--accent-2)';
  mapBtn.addEventListener('click', () => showMap(acr));
  mapLi.append(mapBtn);
  ul.append(mapLi);
  for (const room of [...region.world.rooms].sort((a, b) => a.name.localeCompare(b.name))) {
    const li = document.createElement('li');
    const b = document.createElement('button');
    b.dataset.room = room.name.toUpperCase();
    const n = document.createElement('span');
    n.textContent = room.name;
    b.append(n);
    for (const tag of room.tags) {
      const badge = document.createElement('span');
      badge.className = 'badge';
      badge.textContent = tag.toLowerCase();
      b.append(badge);
    }
    if (!game.roomEntries(room.name).length) b.classList.add('missing');
    b.addEventListener('click', () => showRoom(room.name, acr));
    li.append(b);
    ul.append(li);
  }
  wrap.append(ul);
  applyFilter();
  showMap(acr);
}

els.filter.addEventListener('input', applyFilter);
function applyFilter() {
  const q = els.filter.value.trim().toUpperCase();
  for (const wrap of els.regions.children) {
    const acr = wrap.dataset.acr;
    const name = (wrap.querySelector('.name')?.textContent || '').toUpperCase();
    const regionHit = !q || acr.includes(q) || name.includes(q);
    let roomHit = false;
    for (const b of wrap.querySelectorAll('.rooms button[data-room]')) {
      const hit = !q || regionHit || b.dataset.room.includes(q);
      b.parentElement.hidden = !hit;
      roomHit ||= q && b.dataset.room.includes(q);
    }
    wrap.hidden = !(regionHit || roomHit || (q && game.regions.get(acr) && regionHasRoom(acr, q)));
  }
}
function regionHasRoom(acr, q) {
  const r = regionCache.get(acr);
  return r && r.__rooms ? r.__rooms.some(n => n.includes(q)) : false;
}

function markActiveRoom(name) {
  for (const b of els.regions.querySelectorAll('.rooms button.active')) b.classList.remove('active');
  const b = els.regions.querySelector(`.rooms button[data-room="${CSS.escape(name.toUpperCase())}"]`);
  if (b) { b.classList.add('active'); b.scrollIntoView({ block: 'nearest' }); }
}

// ---- Viewport (pan and zoom) --------------------------------------------------

const view = { x: 0, y: 0, scale: 1 };
const ctx = els.canvas.getContext('2d');

function resizeCanvas() {
  const r = els.stage.getBoundingClientRect();
  const dpr = window.devicePixelRatio || 1;
  els.canvas.width = Math.max(1, Math.round(r.width * dpr));
  els.canvas.height = Math.max(1, Math.round(r.height * dpr));
  redraw();
}
new ResizeObserver(resizeCanvas).observe(els.stage);

function fitTo(w, h, pad = 20) {
  const r = els.stage.getBoundingClientRect();
  const s = Math.min((r.width - pad * 2) / w, (r.height - pad * 2) / h);
  view.scale = s > 0 && isFinite(s) ? s : 1;
  view.x = (r.width - w * view.scale) / 2;
  view.y = (r.height - h * view.scale) / 2;
  redraw();
}

function screenToWorld(sx, sy) {
  return { x: (sx - view.x) / view.scale, y: (sy - view.y) / view.scale };
}

let drag = null;
els.stage.addEventListener('pointerdown', e => {
  drag = { x: e.clientX, y: e.clientY, vx: view.x, vy: view.y, moved: false };
  els.stage.setPointerCapture(e.pointerId);
  els.stage.classList.add('dragging');
});
els.stage.addEventListener('pointermove', e => {
  if (drag) {
    const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
    if (Math.abs(dx) + Math.abs(dy) > 3) drag.moved = true;
    view.x = drag.vx + dx;
    view.y = drag.vy + dy;
    redraw();
  }
  onHover(e);
});
els.stage.addEventListener('pointerup', e => {
  els.stage.classList.remove('dragging');
  const wasClick = drag && !drag.moved;
  drag = null;
  if (wasClick) onClick(e);
});
els.stage.addEventListener('pointerleave', () => { els.hover.hidden = true; });
els.stage.addEventListener('wheel', e => {
  e.preventDefault();
  const r = els.stage.getBoundingClientRect();
  const sx = e.clientX - r.left, sy = e.clientY - r.top;
  const before = screenToWorld(sx, sy);
  const factor = Math.exp(-e.deltaY * 0.0015);
  view.scale = Math.min(40, Math.max(0.01, view.scale * factor));
  view.x = sx - before.x * view.scale;
  view.y = sy - before.y * view.scale;
  redraw();
}, { passive: false });

function redraw() {
  const dpr = window.devicePixelRatio || 1;
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, els.canvas.width, els.canvas.height);
  if (!current) return;
  ctx.setTransform(dpr * view.scale, 0, 0, dpr * view.scale, dpr * view.x, dpr * view.y);
  ctx.imageSmoothingEnabled = view.scale < 1;
  if (current.kind === 'room') drawRoomScene();
  else if (current.kind === 'map') drawMapScene();
}

function showEmpty() {
  current = null;
  els.title.textContent = 'Pick a region';
  els.sub.textContent = 'Choose a region on the left to see its map and rooms.';
  els.roomControls.hidden = true;
  els.mapControls.hidden = true;
  els.info.textContent = '';
  redraw();
}

// ---- Room view -----------------------------------------------------------------

let roomToken = 0;

async function showRoom(name, regionAcr, variantIndex = 0) {
  const token = ++roomToken;
  const entries = game.roomEntries(name);
  markActiveRoom(name);
  $('play').disabled = true; // until this room has loaded, so it can't start the previous one
  els.mapControls.hidden = true;
  els.roomControls.hidden = false;
  els.title.textContent = name;
  if (!entries.length) {
    current = null;
    redraw();
    els.sub.textContent = '';
    els.info.textContent = `No room file named ${name}.txt was found in this install.`;
    return;
  }
  const entry = entries[Math.min(variantIndex, entries.length - 1)];
  els.sub.textContent = `${entry.dirLabel}/${entry.file}`;
  setStatus(`Loading ${name}…`);

  let room;
  try {
    room = parseRoom(await entry.dir.readText(entry.file));
  } catch (err) {
    setStatus(`${name}: ${err.message}`, true);
    return;
  }
  let settings = {};
  if (entry.settings) {
    try { settings = parseKeyValues(await entry.dir.readText(entry.settings)); } catch { /* optional */ }
  }
  const region = regionAcr ? await getRegion(regionAcr).catch(() => null) : null;
  const paletteNum = parseInt(settings.Palette ?? region?.properties?.Palette ?? '0', 10) || 0;

  const images = [];
  for (const imgName of entry.images) {
    try {
      images.push(await fileToImageData(await entry.dir.getFile(imgName)));
    } catch (err) {
      images.push(null);
      console.warn('Could not read', imgName, err);
    }
  }
  if (token !== roomToken) return;

  current = {
    kind: 'room', name, regionAcr, entry, entries, variantIndex, room, settings, images,
    defaultPalette: paletteNum, palette: null, paletteNum: null, art: [], artKey: '',
  };
  els.paletteNum.value = paletteNum;
  await rebuildArt();
  if (token !== roomToken) return;
  fitTo(...roomBounds(room));
  setStatus('');
  renderRoomInfo();
  // The runner only knows the base game so far.
  const base = entry.source.id === 'base' && !!regionAcr;
  $('play').disabled = !base;
  $('play').title = base ? 'Start slugcat in this room' : 'Only base game rooms can be played so far';
}

function roomBounds(room) {
  let minX = 0, minY = 0, maxX = room.width * TILE_PX, maxY = room.height * TILE_PX;
  if (els.artMode.value !== 'none') {
    for (const c of room.cameras) {
      minX = Math.min(minX, c.x); minY = Math.min(minY, c.y);
      maxX = Math.max(maxX, c.x + CAMERA_W); maxY = Math.max(maxY, c.y + CAMERA_H);
    }
  }
  current && (current.bounds = { minX, minY });
  return [maxX - minX, maxY - minY];
}

async function rebuildArt() {
  const c = current;
  if (!c || c.kind !== 'room') return;
  const mode = els.artMode.value;
  const pnum = parseInt(els.paletteNum.value, 10);
  const key = `${mode}|${pnum}|${els.rain.checked}`;
  if (c.artKey === key) return;
  if (mode === 'palette' && c.paletteNum !== pnum) {
    c.paletteNum = pnum;
    const f = await game.loadPalette(pnum).catch(() => null);
    c.palette = f ? await fileToImageData(f).catch(() => null) : null;
  }
  c.art = c.images.map(img => {
    if (!img || mode === 'none') return null;
    if (mode === 'raw') return imageDataToCanvas(img);
    return imageDataToCanvas(decodeLevel(img, c.palette, { mode, rain: els.rain.checked }));
  });
  c.artKey = key;
  c.geoCanvas = null;
}

function drawRoomScene() {
  const c = current;
  const { room } = c;
  const b = c.bounds || { minX: 0, minY: 0 };
  ctx.translate(-b.minX, -b.minY);
  // Background behind the room area
  ctx.fillStyle = '#101318';
  ctx.fillRect(0, 0, room.width * TILE_PX, room.height * TILE_PX);
  if (els.artMode.value !== 'none') {
    room.cameras.forEach((cam, i) => {
      const art = c.art[i];
      if (art) ctx.drawImage(art, cam.x, cam.y, CAMERA_W, CAMERA_H);
    });
  }
  if (els.showGeo.checked) {
    if (!c.geoCanvas) {
      const g = document.createElement('canvas');
      g.width = room.width * TILE_PX;
      g.height = room.height * TILE_PX;
      const gctx = g.getContext('2d');
      drawGeometry(gctx, room);
      c.geoCanvas = g;
    }
    ctx.globalAlpha = els.artMode.value === 'none' ? 1 : 0.75;
    ctx.drawImage(c.geoCanvas, 0, 0);
    ctx.globalAlpha = 1;
  }
  ctx.strokeStyle = 'rgba(232,176,74,0.6)';
  ctx.lineWidth = 2 / view.scale;
  ctx.strokeRect(0, 0, room.width * TILE_PX, room.height * TILE_PX);
  if (els.showCams.checked) drawCameraFrames(ctx, room);
}

function renderRoomInfo() {
  const c = current;
  const { room, entries, regionAcr } = c;
  els.info.textContent = '';
  const parts = [
    `${room.width}×${room.height} tiles`,
    `${room.cameras.length} camera${room.cameras.length === 1 ? '' : 's'}`,
    `${c.images.filter(Boolean).length} image${c.images.length === 1 ? '' : 's'}`,
    room.waterLevel >= 0 ? `water at ${room.waterLevel}` : 'no water',
    `palette ${c.defaultPalette}`,
  ];
  if (!room.hasGeometry) parts.push('geometry line not found');
  els.info.append(parts.join(' · '));

  if (entries.length > 1) {
    els.info.append(' · Versions: ');
    entries.forEach((e, i) => {
      const b = document.createElement('button');
      b.className = 'link';
      b.textContent = i === c.variantIndex ? `[${e.source.label}]` : e.source.label;
      b.addEventListener('click', () => showRoom(c.name, regionAcr, i));
      els.info.append(b, ' ');
    });
  }
  // Connections from the region's world file
  const reg = regionAcr && regionCache.get(regionAcr);
  if (reg) {
    reg.then(r => {
      if (current !== c) return;
      const def = r.world.rooms.find(x => x.name.toUpperCase() === c.name.toUpperCase());
      if (!def) return;
      const links = def.connections.filter(n => n.toUpperCase() !== 'DISCONNECTED');
      if (!links.length) return;
      els.info.append(document.createElement('br'), 'Connects to: ');
      links.forEach(n => {
        const b = document.createElement('button');
        b.className = 'link';
        b.textContent = n;
        b.addEventListener('click', () => showRoom(n, regionForRoom(n) || regionAcr));
        els.info.append(b, ' ');
      });
    });
  }
}

function regionForRoom(name) {
  const prefix = name.split('_')[0].toUpperCase();
  return game.regions.has(prefix) ? prefix : null;
}

for (const el of [els.artMode, els.paletteNum, els.rain]) {
  el.addEventListener('change', async () => { await rebuildArt(); redraw(); });
}
els.showGeo.addEventListener('change', redraw);
els.showCams.addEventListener('change', redraw);
els.fit.addEventListener('click', () => current?.kind === 'room' && fitTo(...roomBounds(current.room)));

// ---- Playing -------------------------------------------------------------------

const player = new Player({
  panel: $('game'), screen: $('game-screen'), message: $('game-message'), status: $('game-status'), mod: $('mod-input'), close: $('game-close'), full: $('game-full'),
});
player.set(perfNow());

// The mods that were added in the Remix menu.
async function showMods() {
  const mods = await addedMods().catch(() => []), notes = modNotes((await get('modded').catch(() => null))?.list ?? ''); $('mods-card').hidden = !mods.length;
  $('mods').replaceChildren(...mods.map(m => {
    const li = document.createElement('li'), text = document.createElement('span'), b = document.createElement('button');
    text.textContent = `${m.name}${m.version ? ` ${m.version}` : ''}${notes.has(m.folder) ? ' (its code cannot run in the browser yet)' : ''}`; b.textContent = 'Remove'; b.setAttribute('aria-label', `Remove ${m.name}`);
    b.addEventListener('click', async () => { b.disabled = true; player.stop(); await removeMod(m.folder); await showMods(); }); li.append(text, b); return li;
  }));
}
player.changed = showMods; $('game-close').addEventListener('click', showMods); showMods();
$('play').addEventListener('click', e => {
  e.currentTarget.blur();
  const c = current;
  if (c?.kind === 'room' && c.regionAcr) player.play(picked, game.sa, game.info.path, c.name.toUpperCase());
});

// ---- Region map ---------------------------------------------------------------

let mapToken = 0;

async function showMap(acr) {
  const token = ++mapToken;
  roomToken++;
  els.roomControls.hidden = true;
  els.mapControls.hidden = false;
  const region = await getRegion(acr);
  els.title.textContent = region.displayName ? `${region.displayName} (${acr})` : acr;
  els.sub.textContent = `${region.world.rooms.length} rooms · ${region.variant.source.label}` + (region.map ? '' : ' · no map file, using a grid');
  els.info.textContent = 'Click a room to open it. Drag to pan, scroll to zoom.';
  if (!region.map) els.mapMode.value = 'grid';

  // Room sizes come from each room file's header.
  if (!region.sizes) {
    region.sizes = new Map();
    const names = region.world.rooms.map(r => r.name);
    let done = 0;
    await Promise.all(names.map(async n => {
      const e = game.roomEntries(n)[0];
      if (e) {
        try {
          const f = await e.dir.getFile(e.file);
          const head = parseRoomHeader(await f.slice(0, 4096).text());
          region.sizes.set(n.toUpperCase(), head);
        } catch { /* leave unsized */ }
      }
      if (++done % 20 === 0 && token === mapToken) setStatus(`Reading room sizes… ${done}/${names.length}`);
    }));
    setStatus('');
  }
  if (token !== mapToken) return;
  current = { kind: 'map', acr, region, boxes: [] };
  layoutMap();
  fitMap();
}

function layoutMap() {
  const c = current;
  if (!c || c.kind !== 'map') return;
  const { region } = c;
  const mode = els.mapMode.value;
  const scale = parseFloat(els.mapScale.value);
  const boxes = [];
  const rooms = region.world.rooms;
  const cols = Math.ceil(Math.sqrt(rooms.length));
  rooms.forEach((r, i) => {
    const key = r.name.toUpperCase();
    const size = region.sizes.get(key) || { width: 48, height: 35 };
    const w = Math.max(4, size.width) * scale;
    const h = Math.max(4, size.height) * scale;
    const m = region.map?.rooms.get(key);
    let cx, cy;
    if (mode !== 'grid' && m && (mode === 'dev' ? m.devX !== null : m.canvasX !== null)) {
      // Map files store positions with y pointing up.
      cx = mode === 'dev' ? m.devX : m.canvasX;
      cy = -(mode === 'dev' ? m.devY : m.canvasY);
      if (mode === 'canvas') { cx /= 3; cy /= 3; }
    } else {
      cx = (i % cols) * 90;
      cy = Math.floor(i / cols) * 70;
    }
    boxes.push({ name: r.name, key, tags: r.tags, x: cx - w / 2, y: cy - h / 2, w, h, missing: !game.roomEntries(r.name).length, sub: m?.subregion || '' });
  });
  c.boxes = boxes;
  c.byKey = new Map(boxes.map(b => [b.key, b]));
  redraw();
}

function fitMap() {
  const c = current;
  if (!c || c.kind !== 'map' || !c.boxes.length) return;
  let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
  for (const b of c.boxes) {
    minX = Math.min(minX, b.x); minY = Math.min(minY, b.y);
    maxX = Math.max(maxX, b.x + b.w); maxY = Math.max(maxY, b.y + b.h);
  }
  c.offset = { x: -minX, y: -minY };
  fitTo(maxX - minX, maxY - minY, 30);
}

function drawMapScene() {
  const c = current;
  const o = c.offset || { x: 0, y: 0 };
  ctx.translate(o.x, o.y);
  // Connections from the world file, centre to centre.
  ctx.strokeStyle = 'rgba(140, 150, 170, 0.45)';
  ctx.lineWidth = 1.5 / view.scale;
  ctx.beginPath();
  for (const r of c.region.world.rooms) {
    const a = c.byKey.get(r.name.toUpperCase());
    if (!a) continue;
    for (const n of r.connections) {
      const b = c.byKey.get(n.toUpperCase());
      if (!b || b.key < a.key) continue;
      ctx.moveTo(a.x + a.w / 2, a.y + a.h / 2);
      ctx.lineTo(b.x + b.w / 2, b.y + b.h / 2);
    }
  }
  ctx.stroke();
  for (const b of c.boxes) {
    const shelter = b.tags.includes('SHELTER');
    const gate = b.key.startsWith('GATE');
    ctx.fillStyle = b.missing ? 'rgba(80,80,80,0.4)' : shelter ? 'rgba(232,176,74,0.85)' : gate ? 'rgba(111,195,216,0.85)' : 'rgba(200,205,215,0.85)';
    if (c.hover === b) ctx.fillStyle = '#fff';
    ctx.fillRect(b.x, b.y, b.w, b.h);
    ctx.strokeStyle = 'rgba(0,0,0,0.6)';
    ctx.lineWidth = 1 / view.scale;
    ctx.strokeRect(b.x, b.y, b.w, b.h);
  }
  if (view.scale > 0.9) {
    ctx.fillStyle = '#e6e9ef';
    ctx.font = `${11 / view.scale}px system-ui, sans-serif`;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    for (const b of c.boxes) ctx.fillText(b.name, b.x + b.w / 2, b.y - 2 / view.scale);
  }
}

function hitBox(e) {
  if (!current || current.kind !== 'map') return null;
  const r = els.stage.getBoundingClientRect();
  const w = screenToWorld(e.clientX - r.left, e.clientY - r.top);
  const o = current.offset || { x: 0, y: 0 };
  const x = w.x - o.x, y = w.y - o.y;
  for (let i = current.boxes.length - 1; i >= 0; i--) {
    const b = current.boxes[i];
    if (x >= b.x && y >= b.y && x <= b.x + b.w && y <= b.y + b.h) return b;
  }
  return null;
}

function onHover(e) {
  const r = els.stage.getBoundingClientRect();
  if (current?.kind === 'map') {
    const b = hitBox(e);
    if (current.hover !== b) { current.hover = b; redraw(); }
    if (b) {
      els.hover.hidden = false;
      els.hover.textContent = [b.name, b.tags.join(', ').toLowerCase(), b.sub, b.missing ? 'file not found' : ''].filter(Boolean).join(' · ');
      els.hover.style.left = `${e.clientX - r.left + 14}px`;
      els.hover.style.top = `${e.clientY - r.top + 14}px`;
    } else els.hover.hidden = true;
  } else if (current?.kind === 'room') {
    const w = screenToWorld(e.clientX - r.left, e.clientY - r.top);
    const bnd = current.bounds || { minX: 0, minY: 0 };
    const tx = Math.floor((w.x + bnd.minX) / TILE_PX), ty = Math.floor((w.y + bnd.minY) / TILE_PX);
    const room = current.room;
    if (tx >= 0 && ty >= 0 && tx < room.width && ty < room.height) {
      const names = ['air', 'solid', 'slope', 'platform', 'shortcut entrance'];
      const t = room.tile(tx, ty);
      const feats = Object.entries(FEATURE).filter(([code]) => room.has(tx, ty, +code)).map(([, n]) => n);
      els.hover.hidden = false;
      // Show y counted from the bottom too, since the game uses bottom-up tiles.
      els.hover.textContent = `(${tx}, ${room.height - 1 - ty}) ${names[t] || `type ${t}`}${feats.length ? ' · ' + feats.join(', ') : ''}`;
      els.hover.style.left = `${e.clientX - r.left + 14}px`;
      els.hover.style.top = `${e.clientY - r.top + 14}px`;
    } else els.hover.hidden = true;
  }
}

function onClick(e) {
  if (current?.kind === 'map') {
    const b = hitBox(e);
    if (b) showRoom(b.name, current.acr);
  }
}

els.mapMode.addEventListener('change', () => { layoutMap(); fitMap(); });
els.mapScale.addEventListener('input', layoutMap);
els.mapFit.addEventListener('click', fitMap);

// Escape goes from a room back to its region map.
document.addEventListener('keydown', e => {
  if (e.key === 'Escape' && !player.open && current?.kind === 'room' && current.regionAcr) showMap(current.regionAcr);
});
