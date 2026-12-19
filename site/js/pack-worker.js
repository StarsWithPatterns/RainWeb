// Writes the chosen game files into one file in the browser's private storage. See pack.js.
import { unpack } from './zip.js';

const CHUNK = 8 << 20;

onmessage = async ({ data: { name, files, zip } }) => {
  let out;
  try {
    const total = files.reduce((n, [, f]) => n + f.size, 0), room = await navigator.storage.estimate().catch(() => null);
    const dir = await navigator.storage.getDirectory();
    await dir.removeEntry('game.json').catch(() => {}); // the old list goes first, so a half-written copy is never used
    const handle = await dir.getFileHandle('game.pack', { create: true }), old = (await handle.getFile()).size;
    if (room?.quota && room.quota - (room.usage ?? 0) + old < total * 1.02) throw new Error(`there is not enough free space (${(total / 1e9).toFixed(1)} GB needed)`);
    out = await handle.createSyncAccessHandle(); out.truncate(0);
    const list = []; let at = 0, told = 0;
    // Small files are gathered up first, because many tiny writes are slow.
    let held = [], size = 0;
    const flush = async () => { if (!size) return; const b = new Uint8Array(await new Blob(held).arrayBuffer()); out.write(b, { at: at - size }); held = []; size = 0; };
    const step = now => { if (now - told > total / 200) { told = now; postMessage({ part: now / total }); } };
    if (zip) {
      const some = new Uint8Array(CHUNK); let full = 0; const empty = () => { if (full) out.write(some.subarray(0, full), { at: at - full }); full = 0; };
      await unpack(zip, files, (path, bytes) => list.push([path, at, bytes]), b => {
        if (full + b.length > CHUNK) empty();
        if (b.length > CHUNK) out.write(b, { at }); else { some.set(b, full); full += b.length; }
        at += b.length; step(at);
      });
      empty();
    } else for (const [path, file] of files) {
      list.push([path, at, file.size]);
      if (file.size > CHUNK) {
        await flush();
        for (let p = 0; p < file.size; p += CHUNK) { const b = new Uint8Array(await file.slice(p, p + CHUNK).arrayBuffer()); out.write(b, { at: at + p }); step(at + p); }
        at += file.size;
      } else { held.push(file); size += file.size; at += file.size; if (size > CHUNK) await flush(); }
      step(at);
    }
    await flush(); out.flush(); out.close(); out = null;
    const index = await (await dir.getFileHandle('game.json', { create: true })).createSyncAccessHandle();
    index.truncate(0); index.write(new TextEncoder().encode(JSON.stringify({ version: 1, name, size: at, files: list })), { at: 0 }); index.flush(); index.close();
    postMessage({ done: true, size: at });
  } catch (e) { try { out?.close(); } catch { /* already closed */ } postMessage({ error: e.name === 'QuotaExceededError' ? 'the browser ran out of storage space' : e.message }); }
};
