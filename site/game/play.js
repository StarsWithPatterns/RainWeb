// Collects the files the game needs from the player's folder, hands them to the worker that runs the game,
// and passes keys, mouse and sound between the two.
import { Mixer } from './mixer.js';
import { BUNDLES } from './sounds.js';
import { get, getAll, put } from '../js/store.js';
import { prepared, forget, withMods, modNotes } from './prepare.js';
import { addZip, addedMods, modFiles, modCode, news } from '../js/mods.js';
import { Touch, taps } from './touch.js';

const WIDTH = 1366, HEIGHT = 768;
const DATA = ['globalgamemanagers', 'resources.assets', 'resources.assets.resS', 'sharedassets0.assets'];
// Parts of StreamingAssets that are not read as loose files. Of the mods, only those the makers ship with the game are used.
const LEAVE = new Set(['mergedmods', 'assetbundles', 'aa', 'eos']);
const MODS = new Set(['devtools', 'expedition', 'jollycoop', 'moreslugcats', 'rwremix', 'versioning']);
// Every key can be given a job in the game, except those the browser or the computer needs.
const GAME_KEYS = /^(?!F\d|Meta|OS|ContextMenu|PrintScreen|ScrollLock|NumLock|Pause|Audio|Media|Browser|Launch)\w/;
const WITH_CTRL = /^(Arrow|Space|Control|Shift|Alt)/;

// Splits where StreamingAssets was found into the folder above it, which holds the game code.
export function dataFolder(path) {
  const parts = path === '.' ? [] : path.split('/');
  return parts.length ? parts.slice(0, -1).join('/') : null;
}

async function walk(vfs, dir, out, tick) {
  const jobs = [];
  for (const n of await vfs.list(dir)) {
    const path = dir ? `${dir}/${n.name}` : n.name;
    if (n.kind === 'directory') { const l = n.name.toLowerCase(); if (dir ? dir.toLowerCase() !== 'mods' || MODS.has(l) : !LEAVE.has(l)) jobs.push(walk(vfs, path, out, tick)); }
    else jobs.push(n.getFile().then(f => { out.push([path.toLowerCase(), f]); if (out.length % 250 === 0) tick(out.length); }));
  }
  await Promise.all(jobs);
}

// The game's DLLs as [name, File].
export async function gameCode(root, saPath) {
  const base = dataFolder(saPath); if (base === null) return [];
  return Promise.all((await root.list(base ? `${base}/Managed` : 'Managed')).filter(n => /\.dll$/i.test(n.name)).map(async n => [n.name.replace(/\.dll$/i, ''), await n.getFile()]));
}

// root: the folder the player picked. sa: StreamingAssets inside it. saPath: how to get from one to the other.
export async function collect(root, sa, saPath, tick = () => {}) {
  const base = dataFolder(saPath);
  const at = p => base ? `${base}/${p}` : p;
  const dlls = await gameCode(root, saPath);
  if (!dlls.length) throw new Error('This folder has no game code in it. Choose the whole Rain World folder, the one that contains RainWorld_Data.');
  if (!dlls.some(([n]) => n.toLowerCase() === 'mono.cecil')) throw new Error('Mono.Cecil.dll is missing from RainWorld_Data/Managed. The site needs version 1.9 or later of the game.');
  const files = []; await walk(sa, '', files, tick);
  files.sort((a, b) => a[0] < b[0] ? -1 : 1); // the same order every time
  const data = [], bundles = [];
  for (const n of DATA) { const f = await root.getFile(at(n)); if (f) data.push([n, f]); }
  for (const n of BUNDLES) { const f = await sa.getFile(`AssetBundles/${n}`); if (f) bundles.push([n, f]); }
  const above = base ? dataFolder(base) : null;
  const player = above === null ? null : await root.getFile(above ? `${above}/UnityPlayer.dll` : 'UnityPlayer.dll');
  return { dlls, files, data, bundles, player };
}

// The same files as paths inside the game folder, ready to be stored in the browser.
export function toStore({ dlls, files, data, bundles, player }) {
  const d = 'RainWorld_Data/', sa = d + 'StreamingAssets/';
  return [...(player ? [['UnityPlayer.dll', player]] : []), ...dlls.map(([n, f]) => [`${d}Managed/${n}.dll`, f]), ...data.map(([n, f]) => [d + n, f]), ...bundles.map(([n, f]) => [`${sa}AssetBundles/${n}`, f]), ...files.map(([p, f]) => [sa + p, f])];
}

export class Player {
  constructor(els) {
    this.els = els; this.worker = null; this.mixer = null; this.ready = false; this.root = null; this.writes = new Set();
    els.mod.addEventListener('change', () => { const f = els.mod.files?.[0]; els.mod.value = ''; if (f) this.addMod(f); });
    this.touch = new Touch(els.panel, (code, down) => this.post({ type: 'key', code, down }));
    this.tap = taps(m => this.post({ type: 'mouse', wheel: 0, ...m }));
    addEventListener('keydown', e => this.key(e, true));
    addEventListener('keyup', e => this.key(e, false));
    addEventListener('blur', () => { this.touch.release(); this.post({ type: 'release' }); });
    document.addEventListener('visibilitychange', () => { if (this.open && this.ready) this.sleep(document.hidden); });
    els.close.addEventListener('click', () => this.close());
    els.full.addEventListener('click', () => { els.full.blur(); if (document.fullscreenElement) document.exitFullscreen(); else els.panel.requestFullscreen().then(() => { screen.orientation?.lock?.('landscape').catch(() => {}); return navigator.keyboard?.lock?.(['Escape']); }).catch(() => {}); });
    for (const t of ['pointermove', 'pointerdown', 'pointerup', 'pointercancel']) els.screen.addEventListener(t, e => this.mouse(e));
    els.screen.addEventListener('wheel', e => { e.preventDefault(); this.mouse(e, -Math.sign(e.deltaY)); }, { passive: false });
    els.screen.addEventListener('contextmenu', e => e.preventDefault());
  }
  get open() { return !this.els.panel.hidden; }
  post(m) { this.worker?.postMessage(m); }
  key(e, down) {
    if (!this.open || !GAME_KEYS.test(e.code)) return;
    if (down && (e.metaKey || (e.ctrlKey || e.altKey) && !WITH_CTRL.test(e.code))) return; // leave shortcuts such as Ctrl+R alone
    e.preventDefault(); if (!e.repeat) this.post({ type: 'key', code: e.code, down });
  }
  mouse(e, wheel = 0) {
    const r = this.els.screen.getBoundingClientRect(), k = Math.min(r.width / WIDTH, r.height / HEIGHT);
    const x = (e.clientX - r.left - (r.width - WIDTH * k) / 2) / k, y = HEIGHT - (e.clientY - r.top - (r.height - HEIGHT * k) / 2) / k;
    if (e.pointerType === 'touch') { this.tap(e.type, x, y); return; }
    this.post({ type: 'mouse', x, y, buttons: e.buttons & 7, wheel });
  }
  say(text, error = false) { this.els.message.hidden = !text; this.els.message.textContent = text ?? ''; this.els.message.classList.toggle('error', error); }
  sleep(yes) { this.post({ type: yes ? 'pause' : 'resume' }); if (yes) this.mixer?.pause(); else this.mixer?.resume(); }

  // { scale, fps, quality, sharp }. Can change while the game runs.
  set(settings) { this.settings = settings; this.els.screen.classList.toggle('sharp', settings.sharp); this.touch.show(settings.touch ?? 'auto'); this.post({ type: 'settings', settings }); }

  // Keeps something in the browser. A restart waits for it, so that nothing is lost.
  keep(key, value, what) { const p = put(key, value).catch(e => console.warn(`could not keep ${what}`, e)).finally(() => this.writes.delete(p)); this.writes.add(p); }
  pickMod() {
    // Browsers only open a file picker right after a click. When that took too long, ask for another one.
    if (!navigator.userActivation || navigator.userActivation.isActive) { this.els.mod.click(); return; }
    const b = document.createElement('button'); b.textContent = 'Choose the zip file'; b.className = 'primary'; b.addEventListener('click', () => { this.say(''); this.els.mod.click(); });
    this.say('Choose the zip of the mod. '); this.els.message.append(b);
  }
  async addMod(file) {
    const last = this.last; this.say('Unpacking the mod…');
    try {
      const added = await addZip(file, p => this.say(`Unpacking the mod… ${Math.round(p * 100)}%`)); this.changed?.();
      if (this.last !== last || !this.open) return; await this.restart('remix', added);
    } catch (e) { console.error(e); this.say(''); this.post({ type: 'news', text: e.message }); }
  }
  // Mods are only read when the game starts.
  async restart(room, added) { const [root, sa, saPath] = this.last; this.stop(); this.say('Starting the game again…'); await Promise.all(this.writes); if (this.open) await this.play(root, sa, saPath, room, { added }); }

  // room: where to start, "remix" for the Remix menu, or an empty string for the main menu.
  async play(root, sa, saPath, room = '', { again = false, added = null } = {}) {
    this.els.panel.hidden = false;
    // Getting the game code ready takes a while, so a game that is already loaded is kept.
    if (this.worker && this.ready && this.root === root) { this.mixer.resume(); this.post({ type: 'start', room }); return; }
    this.stop(); this.say('Finding the game files…');
    const run = this.run = {}; this.last = [root, sa, saPath, room];
    // Browsers only allow sound that starts from a click, so this comes before anything slow.
    const sound = new AudioContext(); sound.resume();
    try {
      const { player, bundles, dlls, ...got } = await collect(root, sa, saPath, n => this.say(`Finding the game files… ${n}`));
      const slow = setTimeout(() => { if (this.run === run) this.say('Preparing the game code. This is only needed once and takes about 10 seconds…'); }, 700);
      const plain = await prepared(dlls).finally(() => clearTimeout(slow)); if (this.run !== run) return;
      const extra = await addedMods().catch(e => { console.warn('could not read the added mods', e); return []; }), own = extra.flatMap(modCode); got.files.push(...extra.flatMap(modFiles));
      if (own.length) this.say('Preparing the code of your mods…');
      const code = await withMods(plain, dlls, own); if (this.run !== run) return; this.say('Starting .NET…');
      const mods = await get('mods').catch(() => null);
      const saves = (await getAll('save:').catch(() => [])).map(([k, v]) => [k.slice(5), v]);
      if (this.run !== run) return;
      const canvas = document.createElement('canvas'); this.els.screen.replaceChildren(canvas);
      if (!canvas.transferControlToOffscreen) throw new Error('This browser cannot run the game. Try a current version of Edge, Chrome or Firefox.');
      const off = canvas.transferControlToOffscreen();
      this.mixer = new Mixer({ bundles, player }, sound);
      this.worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' }); this.root = root;
      this.worker.onmessage = ({ data: m }) => this.heard(m);
      this.worker.onerror = e => this.say(`The game could not start: ${e.message ?? 'unknown error'}`, true);
      this.worker.postMessage({ type: 'load', canvas: off, room, bundles, saves, mods, settings: this.settings, code, again, news: added ? news(added, extra, modNotes(code.list)) : '', ...got }, [off]);
    } catch (e) { console.error(e); sound.close(); this.say(e.message, true); }
  }
  heard(m) {
    if (m.type === 'progress') this.say(m.text);
    else if (m.type === 'sound') this.mixer?.run(m.text);
    else if (m.type === 'save') this.keep(`save:${m.file}`, m.text, 'the save');
    else if (m.type === 'mods') this.keep('mods', { stamp: m.stamp, pack: m.pack }, 'the combined mods');
    else if (m.type === 'ask') { if (m.what === 'add-mod') this.pickMod(); else if (m.what === 'restart') this.restart(''); }
    else if (m.type === 'playing') { this.ready = true; this.say(''); if (!this.open || document.hidden) this.sleep(true); }
    // The site was updated since the code was prepared, so do that again.
    else if (m.type === 'stale') { const last = this.last; this.stop(); this.say('The site was updated. Preparing the game code again…'); forget().then(() => { if (this.open) this.play(...last, { again: true }); }); }
    else if (m.type === 'quit') this.close();
    else if (m.type === 'error') { if (!this.ready) forget(); // in case what was kept is the problem
      this.say(`The game stopped: ${m.text}`, true); this.mixer?.close(); this.mixer = null; this.worker?.terminate(); this.worker = null; this.ready = false; }
    else if (m.type === 'scene') this.touch.show(undefined, m.playing);
    else if (m.type === 'status') this.els.status.textContent = `${m.room ? `${m.room} · ` : ''}${Math.round(m.fps)} fps`;
  }
  stop() { this.run = null; this.touch.show(undefined, false); this.worker?.terminate(); this.worker = null; this.mixer?.close(); this.mixer = null; this.ready = false; this.els.screen.replaceChildren(); this.els.status.textContent = ''; }
  close() {
    if (document.fullscreenElement) document.exitFullscreen();
    this.touch.release(); this.post({ type: 'release' }); this.els.panel.hidden = true;
    if (this.ready) this.sleep(true); else this.stop();
  }
}
