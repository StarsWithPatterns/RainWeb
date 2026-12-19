// Reads Unity asset bundles (UnityFS). Only the blocks that are needed get read and unpacked,
// so a 1 GB sound bundle costs a few MB of memory.
import { Reader, SerializedFile } from './unityassets.js';

const CACHE = 96; // unpacked blocks kept, usually 128 KB each

export function lz4(src, size) {
  const out = new Uint8Array(size); let s = 0, d = 0;
  while (s < src.length) {
    const token = src[s++]; let n = token >> 4;
    if (n === 15) { let b; do { b = src[s++]; n += b; } while (b === 255); }
    out.set(src.subarray(s, s + n), d); s += n; d += n;
    if (s >= src.length) break;
    const back = src[s] | src[s + 1] << 8; s += 2;
    n = token & 15; if (n === 15) { let b; do { b = src[s++]; n += b; } while (b === 255); }
    n += 4;
    if (back >= n) { out.copyWithin(d, d - back, d - back + n); d += n; }
    else for (const end = d + n; d < end; d++) out[d] = out[d - back];
  }
  return out;
}

function unpack(data, size, flags) {
  const kind = flags & 63;
  if (kind === 0) return data;
  if (kind === 2 || kind === 3) return lz4(data, size);
  throw new Error(`Bundle compression ${kind} is not supported`);
}

export class Bundle {
  static async open(blob, name = 'bundle') {
    const r = new Reader(await blob.slice(0, 4096).arrayBuffer(), false);
    if (r.cstr() !== 'UnityFS') throw new Error(`${name} is not a Unity bundle`);
    const version = r.u32(); r.cstr(); r.cstr(); r.i64();
    const packed = r.u32(), size = r.u32(), flags = r.u32();
    if (version >= 7) r.p = (r.p + 15) & ~15;
    const infoAt = flags & 128 ? blob.size - packed : r.p;
    let at = flags & 128 ? r.p : r.p + packed;
    if (flags & 512) at = (at + 15) & ~15;
    const info = unpack(new Uint8Array(await blob.slice(infoAt, infoAt + packed).arrayBuffer()), size, flags);
    const d = new Reader(info.buffer.slice(info.byteOffset, info.byteOffset + info.length), false); d.skip(16);
    const b = new Bundle(); b.blob = blob; b.name = name; b.blocks = []; b.files = new Map(); b.cache = new Map();
    let start = 0;
    for (let n = d.i32(); n > 0; n--) { const u = d.u32(), c = d.u32(), f = d.v.getUint16(d.p); d.p += 2; b.blocks.push({ start, size: u, at, packed: c, flags: f }); start += u; at += c; }
    for (let n = d.i32(); n > 0; n--) { const offset = d.i64(), len = d.i64(); d.u32(); b.files.set(d.cstr(), { offset, size: len }); }
    return b;
  }
  block(i) {
    let p = this.cache.get(i);
    if (p) this.cache.delete(i);
    else { const k = this.blocks[i]; p = this.blob.slice(k.at, k.at + k.packed).arrayBuffer().then(a => unpack(new Uint8Array(a), k.size, k.flags)); }
    this.cache.set(i, p); if (this.cache.size > CACHE) this.cache.delete(this.cache.keys().next().value);
    return p;
  }
  async range(from, to) {
    const out = new Uint8Array(to - from);
    let lo = 0, hi = this.blocks.length - 1;
    while (lo < hi) { const m = (lo + hi + 1) >> 1; if (this.blocks[m].start <= from) lo = m; else hi = m - 1; }
    const jobs = [];
    for (let i = lo; i < this.blocks.length && this.blocks[i].start < to; i++) {
      const k = this.blocks[i];
      jobs.push(this.block(i).then(b => { const a = Math.max(from, k.start), z = Math.min(to, k.start + k.size); out.set(b.subarray(a - k.start, z - k.start), a - from); }));
    }
    await Promise.all(jobs); return out;
  }
  // A Blob-like view of one file inside the bundle.
  file(name) {
    const f = this.files.get(name) ?? this.files.get(name.split('/').pop()); if (!f) return null;
    return { size: f.size, slice: (a, z) => ({ arrayBuffer: async () => (await this.range(f.offset + a, f.offset + Math.min(z, f.size))).buffer }) };
  }
  async contents() {
    const name = [...this.files.keys()].find(n => !/\.(resS|resource)$/i.test(n));
    return this.main ??= await SerializedFile.open(this.file(name), name);
  }
}
