// The game's code has to be changed a little before it can run in a browser, which takes a while. This does it once
// and keeps the result in this browser (never anywhere else), so later visits can skip it.
import { get, put, remove } from '../js/store.js';

// The largest file takes as long as all the others together, so they are done side by side.
const LARGEST = 'Assembly-CSharp';
const hex = b => [...new Uint8Array(b)].map(x => x.toString(16).padStart(2, '0')).join('');

async function keyOf(dlls) {
  const all = await Promise.all(dlls.map(async ([n, b]) => `${n} ${hex(await crypto.subtle.digest('SHA-256', b))}`));
  return hex(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(all.sort().join('\n'))));
}
// The part of this site that prepares the code. When it changes, the code has to be prepared again.
const runner = () => fetch(new URL('./runtime/Host.wasm', import.meta.url), { cache: 'no-cache' }).then(async r => r.ok ? hex(await crypto.subtle.digest('SHA-256', await r.arrayBuffer())) : null).catch(() => null);
let now = null; // the work that is going on: { from, promise, workers }

function run(job, workers) {
  return new Promise((yes, no) => {
    const w = new Worker(new URL('./prepare-worker.js', import.meta.url), { type: 'module' }); workers.push(w);
    w.onmessage = ({ data: m }) => { w.terminate(); if (m.error) no(new Error(m.error)); else yes(m); };
    w.onerror = e => { w.terminate(); no(new Error(e.message ?? 'the game code could not be prepared')); };
    w.postMessage(job);
  });
}
async function make(files, workers) {
  const dlls = await Promise.all(files.map(async ([n, f]) => [n, new Uint8Array(await f.arrayBuffer())])), [key, site] = await Promise.all([keyOf(dlls), runner()]);
  const kept = await get('prepared').catch(() => null); if (kept?.key === key && (!site || kept.site === site)) return { ...kept, kept: true };
  const parts = navigator.hardwareConcurrency >= 4 ? [LARGEST, `!${LARGEST}`] : [''];
  const done = await Promise.all(parts.map(p => run({ dlls, part: p }, workers)));
  const code = { key, site, version: done[0].version, dlls: done.flatMap(d => d.dlls) };
  await put('prepared', code).catch(e => console.warn('could not keep the prepared game code', e)); return code;
}
// files: [name, File] for every DLL. Gives { version, dlls: [[name, bytes]] }. Asking again for the same files joins the work in progress.
export function prepared(files) {
  const from = files.map(([n, f]) => `${n}:${f.size}`).join();
  if (now?.from !== from) { cancel(); const workers = [], mine = now = { from, workers, promise: make(files, workers).finally(() => { if (now === mine) now = null; }) }; }
  return now.promise;
}
// Adds the code of mods, as ["folder/file.dll", Blob], to the prepared game. Also kept, until the game, the site or the mods change.
// list has a line for each mod: its folder, its assemblies and why its code was left out.
export async function withMods(code, files, mods) {
  if (!mods.length) return { ...code, list: '' };
  const own = await Promise.all(mods.map(async ([n, f]) => [n, new Uint8Array(await f.arrayBuffer())])), key = `${code.key} ${code.version} ${await keyOf(own)}`;
  let made = await get('modded').catch(() => null);
  if (made?.key !== key) {
    const dlls = await Promise.all(files.map(async ([n, f]) => [n, new Uint8Array(await f.arrayBuffer())]));
    const { dlls: changed, list } = await run({ dlls, ready: code.dlls, mods: own }, []); made = { key, dlls: changed, list };
    for (const [mod, why] of modNotes(list)) console.warn(`the code of ${mod} is left out: ${why}`);
    await put('modded', made).catch(e => console.warn('could not keep the prepared mods', e));
  }
  const names = new Set(made.dlls.map(d => d[0])); return { ...code, dlls: [...code.dlls.filter(d => !names.has(d[0])), ...made.dlls], list: made.list };
}
export const modNotes = list => new Map(list.split('\n').map(l => l.split('\t')).filter(l => l[2]).map(l => [l[0], l[2]]));
export function cancel() { for (const w of now?.workers ?? []) w.terminate(); now = null; }
export async function forget() { cancel(); await remove('prepared').catch(() => {}); await remove('modded').catch(() => {}); }
