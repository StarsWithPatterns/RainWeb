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

function run(dlls, part, workers) {
  return new Promise((yes, no) => {
    const w = new Worker(new URL('./prepare-worker.js', import.meta.url), { type: 'module' }); workers.push(w);
    w.onmessage = ({ data: m }) => { w.terminate(); if (m.error) no(new Error(m.error)); else yes(m); };
    w.onerror = e => { w.terminate(); no(new Error(e.message ?? 'the game code could not be prepared')); };
    w.postMessage({ dlls, part });
  });
}
async function make(files, workers) {
  const dlls = await Promise.all(files.map(async ([n, f]) => [n, new Uint8Array(await f.arrayBuffer())])), [key, site] = await Promise.all([keyOf(dlls), runner()]);
  const kept = await get('prepared').catch(() => null); if (kept?.key === key && (!site || kept.site === site)) return { ...kept, kept: true };
  const parts = navigator.hardwareConcurrency >= 4 ? [LARGEST, `!${LARGEST}`] : [''];
  const done = await Promise.all(parts.map(p => run(dlls, p, workers)));
  const code = { key, site, version: done[0].version, dlls: done.flatMap(d => d.dlls) };
  await put('prepared', code).catch(e => console.warn('could not keep the prepared game code', e)); return code;
}
// files: [name, File] for every DLL. Gives { version, dlls: [[name, bytes]] }. Asking again for the same files joins the work in progress.
export function prepared(files) {
  const from = files.map(([n, f]) => `${n}:${f.size}`).join();
  if (now?.from !== from) { cancel(); const workers = [], mine = now = { from, workers, promise: make(files, workers).finally(() => { if (now === mine) now = null; }) }; }
  return now.promise;
}
export function cancel() { for (const w of now?.workers ?? []) w.terminate(); now = null; }
export async function forget() { cancel(); await remove('prepared').catch(() => {}); }
