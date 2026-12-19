// Reads textures and text out of Unity 2020.3 serialized files (globalgamemanagers, resources.assets).
// Works on Blobs, reading only the parts it needs, so a 600 MB install costs little memory.

export const CLASS = { AUDIO: 83, BUNDLE: 142, SPRITE: 213, TEXTURE: 28, TEXT: 49, RESOURCE_MANAGER: 147 };

export class Reader {
  constructor(buffer, little = true) { this.v = new DataView(buffer); this.p = 0; this.le = little; }
  u8() { return this.v.getUint8(this.p++); }
  i16() { const x = this.v.getInt16(this.p, this.le); this.p += 2; return x; }
  i32() { const x = this.v.getInt32(this.p, this.le); this.p += 4; return x; }
  u32() { const x = this.v.getUint32(this.p, this.le); this.p += 4; return x; }
  i64() { const x = this.v.getBigInt64(this.p, this.le); this.p += 8; return Number(x); }
  // Path ids use all 64 bits, so keep them as text.
  id64() { const x = this.v.getBigInt64(this.p, this.le); this.p += 8; return String(x); }
  skip(n) { this.p += n; }
  align() { this.p = (this.p + 3) & ~3; }
  bytes(n) { const b = new Uint8Array(this.v.buffer, this.v.byteOffset + this.p, n); this.p += n; return b; }
  cstr() { let s = this.p; while (this.v.getUint8(this.p)) this.p++; const t = new TextDecoder().decode(new Uint8Array(this.v.buffer, s, this.p - s)); this.p++; return t; }
  str() { const n = this.i32(); const t = new TextDecoder().decode(this.bytes(n)); this.align(); return t; }
}

export class SerializedFile {
  // blob: the file. Throws on versions this reader does not know.
  static async open(blob, name = 'file') {
    const head = new Reader(await blob.slice(0, 48).arrayBuffer(), false);
    head.skip(8);
    const version = head.u32();
    if (version !== 22) throw new Error(`${name}: unsupported Unity file version ${version}`);
    head.skip(4);
    const little = head.u8() === 0; head.skip(3);
    const metaSize = head.u32(); head.i64();
    const dataOffset = head.i64();
    const f = new SerializedFile();
    f.blob = blob; f.name = name; f.little = little; f.dataOffset = dataOffset; f.objects = new Map(); f.externals = [];
    const r = new Reader(await blob.slice(0, 48 + metaSize).arrayBuffer(), little);
    r.p = 48;
    f.unity = r.cstr(); r.i32();
    const trees = r.u8() !== 0; // descriptions of every type, which bundles carry and this reader skips
    const types = [];
    for (let n = r.i32(); n > 0; n--) {
      const cls = r.i32(); r.u8(); r.i16();
      if (cls === 114) r.skip(16);
      r.skip(16); types.push(cls);
      if (trees) { const nodes = r.i32(), names = r.i32(); r.skip(nodes * 32 + names); r.skip(r.i32() * 4); }
    }
    for (let n = r.i32(); n > 0; n--) {
      r.align();
      const id = r.id64(), start = r.i64(), size = r.u32(), type = r.i32();
      f.objects.set(id, { id, start, size, cls: types[type] });
    }
    for (let n = r.i32(); n > 0; n--) { r.i32(); r.align(); r.skip(8); }
    for (let n = r.i32(); n > 0; n--) { r.cstr(); r.skip(20); f.externals.push(r.cstr()); }
    return f;
  }
  async read(obj) {
    const at = this.dataOffset + obj.start;
    return new Reader(await this.blob.slice(at, at + obj.size).arrayBuffer(), this.little);
  }
}

// Everything the game can fetch with Resources.Load, by lower-case path.
export class UnityResources {
  // getFile(name) returns a Blob from RainWorld_Data, or null.
  static async open(getFile) {
    const r = new UnityResources();
    r.getFile = getFile; r.files = new Map(); r.index = new Map();
    const ggm = await getFile('globalgamemanagers');
    if (!ggm) throw new Error('globalgamemanagers was not found. Pick the whole game folder, not just StreamingAssets.');
    const main = await SerializedFile.open(ggm, 'globalgamemanagers');
    const rm = [...main.objects.values()].find(o => o.cls === CLASS.RESOURCE_MANAGER);
    if (!rm) throw new Error('No resource list in globalgamemanagers');
    const d = await main.read(rm);
    for (let n = d.i32(); n > 0; n--) {
      const path = d.str().toLowerCase(), file = d.i32(), id = d.id64();
      const where = file === 0 ? 'globalgamemanagers' : main.externals[file - 1];
      if (!r.index.has(path)) r.index.set(path, []);
      r.index.get(path).push({ where, id });
    }
    return r;
  }
  async file(name) {
    if (!this.files.has(name)) {
      this.files.set(name, (async () => {
        const b = await this.getFile(name);
        return b ? SerializedFile.open(b, name) : null;
      })());
    }
    return this.files.get(name);
  }
  // Returns { text } or { texture: { width, height, rgba } } entries stored under a path.
  async load(path) {
    const out = {};
    for (const { where, id } of this.index.get(path.toLowerCase()) ?? []) {
      const f = await this.file(where);
      const obj = f?.objects.get(id);
      if (!obj) continue;
      if (obj.cls === CLASS.TEXT) {
        const r = await f.read(obj); r.str(); out.text = r.str();
      } else if (obj.cls === CLASS.TEXTURE) {
        out.texture = await this.texture(await f.read(obj));
      }
    }
    return out;
  }
  async texture(r) {
    const name = r.str();
    r.i32(); r.u8(); r.u8(); r.align();
    const width = r.i32(), height = r.i32(); r.i32(); r.i32();
    const format = r.i32(), mips = r.i32();
    r.skip(4); r.align(); r.i32(); r.i32(); r.i32();
    r.skip(24); r.i32(); r.i32();
    r.skip(r.i32()); r.align();
    const inline = r.i32();
    let data;
    if (inline > 0) data = r.bytes(inline).slice();
    else {
      const offset = r.i64(), size = r.u32(), path = r.str();
      const blob = await this.getFile(path.split('/').pop());
      if (!blob) throw new Error(`${name}: ${path} is missing`);
      data = new Uint8Array(await blob.slice(offset, offset + size).arrayBuffer());
    }
    return { name, width, height, format, mips, rgba: decodeTexture(data, width, height, format, name) };
  }
}

// Unity stores rows bottom-up. The result keeps that order, which is also what WebGL expects.
export function decodeTexture(d, w, h, format, name = 'texture') {
  const n = w * h, out = new Uint8Array(n * 4);
  switch (format) {
    case 1: for (let i = 0; i < n; i++) { out[i * 4] = out[i * 4 + 1] = out[i * 4 + 2] = 255; out[i * 4 + 3] = d[i]; } break;
    case 3: for (let i = 0; i < n; i++) { out[i * 4] = d[i * 3]; out[i * 4 + 1] = d[i * 3 + 1]; out[i * 4 + 2] = d[i * 3 + 2]; out[i * 4 + 3] = 255; } break;
    case 4: out.set(d.subarray(0, n * 4)); break;
    case 5: for (let i = 0; i < n; i++) { out[i * 4] = d[i * 4 + 1]; out[i * 4 + 1] = d[i * 4 + 2]; out[i * 4 + 2] = d[i * 4 + 3]; out[i * 4 + 3] = d[i * 4]; } break;
    case 14: for (let i = 0; i < n; i++) { out[i * 4] = d[i * 4 + 2]; out[i * 4 + 1] = d[i * 4 + 1]; out[i * 4 + 2] = d[i * 4]; out[i * 4 + 3] = d[i * 4 + 3]; } break;
    case 10: blocks(d, w, h, out, false); break;
    case 12: blocks(d, w, h, out, true); break;
    default: throw new Error(`${name}: texture format ${format} is not supported yet`);
  }
  return out;
}

// DXT1 and DXT5.
function blocks(d, w, h, out, alpha) {
  let p = 0; const c = new Uint8Array(16), a = new Uint8Array(8);
  for (let by = 0; by < h; by += 4) for (let bx = 0; bx < w; bx += 4) {
    let abits = 0n;
    if (alpha) {
      a[0] = d[p]; a[1] = d[p + 1];
      if (a[0] > a[1]) for (let i = 1; i < 7; i++) a[i + 1] = ((7 - i) * a[0] + i * a[1]) / 7;
      else { for (let i = 1; i < 5; i++) a[i + 1] = ((5 - i) * a[0] + i * a[1]) / 5; a[6] = 0; a[7] = 255; }
      for (let i = 0; i < 6; i++) abits |= BigInt(d[p + 2 + i]) << BigInt(8 * i);
      p += 8;
    }
    const c0 = d[p] | d[p + 1] << 8, c1 = d[p + 2] | d[p + 3] << 8;
    const bits = (d[p + 4] | d[p + 5] << 8 | d[p + 6] << 16 | d[p + 7] << 24) >>> 0; p += 8;
    const put = (i, v) => { c[i] = (v >> 11 & 31) * 255 / 31; c[i + 1] = (v >> 5 & 63) * 255 / 63; c[i + 2] = (v & 31) * 255 / 31; c[i + 3] = 255; };
    put(0, c0); put(4, c1);
    for (let k = 0; k < 3; k++) {
      if (alpha || c0 > c1) { c[8 + k] = (2 * c[k] + c[4 + k]) / 3; c[12 + k] = (c[k] + 2 * c[4 + k]) / 3; }
      else { c[8 + k] = (c[k] + c[4 + k]) / 2; c[12 + k] = 0; }
    }
    c[11] = 255; c[15] = alpha || c0 > c1 ? 255 : 0;
    const lo = Number(abits & 0xffffffn), hi = Number(abits >> 24n);
    for (let i = 0; i < 16; i++) {
      const x = bx + (i & 3), y = by + (i >> 2); if (x >= w || y >= h) continue;
      const o = (y * w + x) * 4, k = (bits >>> (2 * i) & 3) * 4;
      out[o] = c[k]; out[o + 1] = c[k + 1]; out[o + 2] = c[k + 2];
      out[o + 3] = alpha ? a[(i < 8 ? lo >> (3 * i) : hi >> (3 * (i - 8))) & 7] : c[k + 3];
    }
  }
}
