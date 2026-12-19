// Keeps the game files in the browser's own private storage, so they only have to be chosen once.
// Everything goes into one big file plus a list of where each piece is. Nothing is uploaded.

const DATA = 'game.pack', LIST = 'game.json';
const root = () => navigator.storage.getDirectory();
export const supported = () => !!navigator.storage?.getDirectory && typeof Worker !== 'undefined';

// Returns { name, size, files: [{ path, file }] } or null when nothing complete is stored.
export async function load() {
  if (!supported()) return null;
  try {
    const dir = await root(), list = JSON.parse(await (await (await dir.getFileHandle(LIST)).getFile()).text()), data = await (await dir.getFileHandle(DATA)).getFile();
    if (list.version !== 1 || data.size < list.size) return null;
    return { name: list.name, size: list.size, files: list.files.map(([path, at, size]) => ({ path: `${list.name}/${path}`, file: data.slice(at, at + size) })) };
  } catch { return null; }
}
export async function remove() { const dir = await root(); for (const n of [LIST, DATA]) await dir.removeEntry(n).catch(() => {}); }

// Copies files in a worker. With a zip, files are its entries from zip.js. progress gets a number from 0 to 1. Returns { done, cancel }.
export function save(name, files, progress, zip = null) {
  const worker = new Worker(new URL('./pack-worker.js', import.meta.url), { type: 'module' }); let stop;
  const done = new Promise((yes, no) => {
    stop = () => { worker.terminate(); no(new DOMException('cancelled', 'AbortError')); };
    worker.onmessage = ({ data: m }) => { if (m.error) { worker.terminate(); no(new Error(m.error)); } else if (m.done) { worker.terminate(); yes(m.size); } else progress(m.part); };
    worker.onerror = e => { worker.terminate(); no(new Error(e.message ?? 'the copy stopped')); };
    worker.postMessage({ name, files, zip });
  });
  return { done, cancel: stop };
}
export const readable = bytes => bytes >= 1e9 ? `${(bytes / 1e9).toFixed(1)} GB` : `${(bytes / 1e6).toFixed(1)} MB`;
