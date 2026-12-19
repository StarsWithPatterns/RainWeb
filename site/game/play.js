// The "Play" panel: collects the files the game needs from the player's folder, hands them to the worker,
// and turns key presses into game input.

export const KEYS = {
  ArrowLeft: 0, KeyA: 0, ArrowRight: 1, KeyD: 1, ArrowUp: 2, KeyW: 2, ArrowDown: 3, KeyS: 3,
  KeyZ: 4, Space: 4, KeyX: 5, ShiftLeft: 6, ShiftRight: 6, KeyC: 6,
};

// Folders under StreamingAssets that every room needs, and which files to take from them.
const COMMON = [
  ['text', /\.txt$/i], ['soundeffects', /\.txt$/i], ['palettes', /\.(txt|png)$/i], ['terrainpalettes', /\.(txt|png)$/i],
  ['illustrations', /\.png$/i], ['decals', /\.(txt|png)$/i], ['world/gates', /\.(txt|png)$/i], ['world/gate shelters', /\.(txt|png)$/i], ['world/indexmaps', /\.txt$/i],
];
const DATA = ['globalgamemanagers', 'resources.assets', 'resources.assets.resS', 'sharedassets0.assets'];

// Splits where StreamingAssets was found into the folder above it, which holds the game code.
export function dataFolder(path) {
  const parts = path === '.' ? [] : path.split('/');
  return parts.length ? parts.slice(0, -1).join('/') : null;
}

async function walk(vfs, dir, match, deep, out) {
  const jobs = [];
  for (const n of await vfs.list(dir)) {
    const path = dir ? `${dir}/${n.name}` : n.name;
    if (n.kind === 'directory') { if (deep) jobs.push(walk(vfs, path, match, deep, out)); }
    else if (match.test(n.name)) jobs.push(n.getFile().then(f => out.push([path.toLowerCase(), f])));
  }
  await Promise.all(jobs);
}

// The world files for one region.
async function regionFiles(sa, region) {
  const r = region.toLowerCase(), files = [];
  await Promise.all([`world/${r}`, `world/${r}-rooms`].map(d => walk(sa, d, /\.(txt|png)$/i, true, files)));
  return files;
}

// root: the folder the player picked. sa: StreamingAssets inside it. saPath: how to get from one to the other.
export async function collect(root, sa, saPath, region) {
  const base = dataFolder(saPath);
  const at = p => base ? `${base}/${p}` : p;
  const dlls = base === null ? [] : (await root.list(at('Managed'))).filter(n => /\.dll$/i.test(n.name));
  if (!dlls.length) throw new Error('To play, pick the whole Rain World folder, the one that contains RainWorld_Data. The game code is not inside StreamingAssets.');
  if (!dlls.some(n => n.name.toLowerCase() === 'mono.cecil.dll')) throw new Error('Mono.Cecil.dll is missing from RainWorld_Data/Managed. The site needs version 1.9 or later of the game.');
  const files = await regionFiles(sa, region);
  await walk(sa, '', /^[^/]+\.(txt|json)$/i, false, files);
  await walk(sa, 'world', /\.txt$/i, false, files);
  await Promise.all(COMMON.map(([d, m]) => walk(sa, d, m, true, files)));
  const data = [];
  for (const n of DATA) { const f = await root.getFile(at(n)); if (f) data.push([n, f]); }
  return { dlls: await Promise.all(dlls.map(async n => [n.name.replace(/\.dll$/i, ''), await n.getFile()])), files, data };
}

export class Player {
  constructor(els) {
    this.els = els; this.held = new Set(); this.worker = null; this.ready = false; this.root = null; this.regions = new Set();
    addEventListener('keydown', e => this.key(e, true));
    addEventListener('keyup', e => this.key(e, false));
    addEventListener('blur', () => { this.held.clear(); this.send(); });
    document.addEventListener('visibilitychange', () => { if (this.open) this.worker?.postMessage({ type: document.hidden ? 'pause' : 'resume' }); });
    els.close.addEventListener('click', () => this.close());
    els.restart.addEventListener('click', () => { this.worker?.postMessage({ type: 'restart' }); els.restart.blur(); });
  }
  get open() { return !this.els.panel.hidden; }
  key(e, down) {
    if (!this.open || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.code === 'Escape') { if (down) this.close(); return; }
    if (e.code === 'KeyR' && down && !e.repeat) { this.worker?.postMessage({ type: 'restart' }); return; }
    if (!(e.code in KEYS)) return;
    e.preventDefault();
    if (down) this.held.add(e.code); else this.held.delete(e.code);
    this.send();
  }
  send() { let k = 0; for (const c of this.held) k |= 1 << KEYS[c]; this.worker?.postMessage({ type: 'keys', keys: k }); }
  say(text, error = false) { this.els.message.hidden = !text; this.els.message.textContent = text ?? ''; this.els.message.classList.toggle('error', error); }

  async play(root, sa, saPath, region, room) {
    this.els.panel.hidden = false; this.els.status.textContent = '';
    // Getting the game code ready takes a while, so keep it for the next room and only add what is missing.
    if (this.worker && this.ready && this.root === root) {
      this.say(`Loading ${room}…`);
      const files = this.regions.has(region) ? [] : await regionFiles(sa, region);
      this.regions.add(region); this.worker?.postMessage({ type: 'room', room, files }); return;
    }
    this.stop(); this.say('Finding the game files…');
    const run = this.run = {};
    try {
      const got = await collect(root, sa, saPath, region);
      if (this.run !== run) return;
      const canvas = document.createElement('canvas'); this.els.screen.replaceChildren(canvas);
      if (!canvas.transferControlToOffscreen) throw new Error('This browser cannot run the game. Try a current version of Chrome, Edge or Firefox.');
      const off = canvas.transferControlToOffscreen();
      this.worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' }); this.root = root; this.regions.add(region);
      this.worker.onmessage = ({ data: m }) => this.heard(m);
      this.worker.onerror = e => this.say(`The game could not start: ${e.message ?? 'unknown error'}`, true);
      this.worker.postMessage({ type: 'load', canvas: off, room, ...got }, [off]);
    } catch (e) { console.error(e); this.say(e.message, true); }
  }
  heard(m) {
    if (m.type === 'progress') this.say(m.text);
    else if (m.type === 'playing') { this.ready = true; this.say(''); if (this.open) this.send(); else this.worker.postMessage({ type: 'pause' }); }
    else if (m.type === 'error') { this.say(`The game stopped: ${m.text}`, true); this.worker?.terminate(); this.worker = null; this.ready = false; }
    else if (m.type === 'status') this.els.status.textContent = `${m.room} · ${m.state === 'dead' ? 'slugcat is dead, press R to restart · ' : ''}${Math.round(m.ticks / 40 * 100)}% speed · ${Math.round(m.fps)} fps`;
  }
  stop() { this.run = null; this.worker?.terminate(); this.worker = null; this.ready = false; this.regions.clear(); this.els.screen.replaceChildren(); }
  close() {
    this.held.clear(); this.els.panel.hidden = true;
    if (this.ready) this.worker.postMessage({ type: 'pause' }); else this.stop();
  }
}
