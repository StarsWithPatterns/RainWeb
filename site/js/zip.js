// Reads zip files, including ones over 4 GB, without loading them into memory.
// An entry is { size, packed, method, at }: where its piece of the zip starts and how it is stored.

const END = 0x06054b50, END64 = 0x06064b50, LOCATOR = 0x07064b50, ENTRY = 0x02014b50, LOCAL = 0x04034b50;
const view = async (file, from, to) => new DataView(await file.slice(from, to).arrayBuffer());

// Every file in the zip, as [path, entry].
export async function readZip(file) {
  const from = Math.max(0, file.size - 65557), tail = await view(file, from, file.size); let e = tail.byteLength - 22;
  while (e >= 0 && tail.getUint32(e, true) !== END) e--;
  if (e < 0) throw new Error('This is not a zip file, or it is incomplete.');
  let count = tail.getUint16(e + 10, true), size = tail.getUint32(e + 12, true), at = tail.getUint32(e + 16, true);
  if (count === 0xffff || size === 0xffffffff || at === 0xffffffff) {
    const l = await view(file, from + e - 20, from + e); if (l.byteLength < 20 || l.getUint32(0, true) !== LOCATOR) throw new Error('This zip file is damaged.');
    const p = Number(l.getBigUint64(8, true)), z = await view(file, p, p + 56); if (z.byteLength < 56 || z.getUint32(0, true) !== END64) throw new Error('This zip file is damaged.');
    count = Number(z.getBigUint64(32, true)); size = Number(z.getBigUint64(40, true)); at = Number(z.getBigUint64(48, true));
  }
  const d = await view(file, at, at + size), text = new TextDecoder(), out = [];
  for (let p = 0, i = 0; i < count; i++) {
    if (p + 46 > d.byteLength || d.getUint32(p, true) !== ENTRY) throw new Error('This zip file is damaged.');
    const flags = d.getUint16(p + 8, true), method = d.getUint16(p + 10, true), n = d.getUint16(p + 28, true), x = d.getUint16(p + 30, true), c = d.getUint16(p + 32, true);
    const entry = { size: d.getUint32(p + 24, true), packed: d.getUint32(p + 20, true), method, at: d.getUint32(p + 42, true) };
    const name = text.decode(new Uint8Array(d.buffer, p + 46, n)).replace(/\\/g, '/');
    for (let q = p + 46 + n, end = q + x; q + 4 <= end;) { // sizes over 4 GB are kept in an extra field
      const id = d.getUint16(q, true), len = d.getUint16(q + 2, true); let v = q + 4;
      if (id === 1) for (const k of ['size', 'packed', 'at']) if (entry[k] === 0xffffffff && v + 8 <= q + 4 + len) { entry[k] = Number(d.getBigUint64(v, true)); v += 8; }
      q += 4 + len;
    }
    if (!name.endsWith('/')) { if (flags & 1) throw new Error('This zip file has a password. Make one without a password.'); out.push([name, entry]); }
    p += 46 + n + x + c;
  }
  return out;
}

// Cuts off the folders above the game, wherever in the zip it is. Returns { path, file } for VFS.fromFileList.
export function gameFiles(entries, name) {
  let top = null; for (const [p] of entries) { const m = /^(.*?\/)?RainWorld_Data\//i.exec(p); if (m && (top === null || (m[1] ?? '').length < top.length)) top = m[1] ?? ''; }
  return entries.filter(([p]) => p.startsWith(top ?? '')).map(([p, file]) => ({ path: `${name}/${p.slice((top ?? '').length)}`, file }));
}

// Unpacks files, a list of [path, entry], in the order they have in the zip. write gets pieces of data in order, next is called before each file.
export async function unpack(file, files, next, write) {
  const WINDOW = 32 << 20, BIG = 8 << 20; let start = 0, held = new Uint8Array(0);
  const read = async (at, n) => { if (at < start || at + n > start + held.length) { start = at; held = new Uint8Array(await file.slice(at, at + Math.max(n, WINDOW)).arrayBuffer()); } return held.subarray(at - start, at - start + n); };
  for (const [path, e] of [...files].sort((a, b) => a[1].at - b[1].at)) {
    if (e.method !== 0 && e.method !== 8) throw new Error('this zip uses a kind of compression that browsers cannot unpack. Make it again with "Compressed (zipped) folder" in Windows, or with Deflate in another program');
    const h = await read(e.at, 30), v = new DataView(h.buffer, h.byteOffset, 30); if (h.length < 30 || v.getUint32(0, true) !== LOCAL) throw new Error('the zip file is damaged');
    const from = e.at + 30 + v.getUint16(26, true) + v.getUint16(28, true); let got = 0; next(path, e.size);
    const put = b => { got += b.length; if (got > e.size) throw new Error(`the zip file is damaged (${path})`); write(b); };
    if (e.method === 0 && e.packed <= BIG) put(await read(from, e.packed));
    else {
      const source = e.packed <= BIG ? new Blob([await read(from, e.packed)]) : file.slice(from, from + e.packed), raw = source.stream();
      const r = (e.method === 8 ? raw.pipeThrough(new DecompressionStream('deflate-raw')) : raw).getReader();
      try { for (;;) { const { done, value } = await r.read(); if (done) break; put(value); } } catch (err) { throw /damaged/.test(err.message) ? err : new Error(`the zip file is damaged (${path})`); }
    }
    if (got !== e.size) throw new Error(`the zip file is damaged (${path})`);
  }
}
