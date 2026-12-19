// Turns the game's packed sounds (FMOD "FSB5" banks) into something a browser can play.
// Effects are plain samples. Music and ambience are Vorbis with the decoder setup left out: the bank only
// stores a checksum of it. The setup itself is in the Unity player that comes with the game, so it is
// looked up in the player's own copy of UnityPlayer.dll and checked against that checksum.

const RATES = [4000, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000];
const CRC = new Uint32Array(256).map((_, i) => { for (let k = 0; k < 8; k++) i = i & 1 ? i >>> 1 ^ 0xedb88320 : i >>> 1; return i; });
const OGG = new Uint32Array(256).map((_, i) => { i <<= 24; for (let k = 0; k < 8; k++) i = i & 0x80000000 ? i << 1 ^ 0x04c11db7 : i << 1; return i; });
const crc32 = b => { let c = -1; for (let i = 0; i < b.length; i++) c = CRC[(c ^ b[i]) & 255] ^ c >>> 8; return ~c >>> 0; };

export function readBank(bytes) {
  const v = new DataView(bytes.buffer, bytes.byteOffset, bytes.length);
  if (v.getUint32(0) !== 0x46534235) throw new Error('not an FSB5 bank');
  const version = v.getUint32(4, true), headers = v.getUint32(12, true), names = v.getUint32(16, true), mode = v.getUint32(24, true);
  const start = version === 0 ? 64 : 60;
  const raw = v.getBigUint64(start, true); let more = Number(raw & 1n), p = start + 8;
  let rate = RATES[Number(raw >> 1n & 15n) - 1] ?? 44100, channels = [1, 2, 6, 8][Number(raw >> 5n & 3n)], crc = 0;
  const samples = Number(raw >> 34n);
  while (more) {
    const c = v.getUint32(p, true), size = c >>> 1 & 0xffffff, type = c >>> 25; p += 4; more = c & 1;
    if (type === 1) channels = v.getUint8(p); else if (type === 2) rate = v.getUint32(p, true); else if (type === 11) crc = v.getUint32(p, true);
    p += size;
  }
  return { mode, rate, channels, samples, crc, data: bytes.subarray(start + headers + names) };
}

// Finds Vorbis setup packets in UnityPlayer.dll.
export class SetupTable {
  constructor(dll) {
    this.dll = dll; this.v = new DataView(dll.buffer, dll.byteOffset, dll.length); this.found = new Map();
    const v = this.v, pe = v.getUint32(60, true), n = v.getUint16(pe + 6, true), at = pe + 24 + v.getUint16(pe + 20, true);
    this.base = Number(v.getBigUint64(pe + 48, true));
    this.sections = Array.from({ length: n }, (_, i) => { const o = at + i * 40; return { va: v.getUint32(o + 12, true), size: v.getUint32(o + 16, true), raw: v.getUint32(o + 20, true) }; });
  }
  pointer(at) {
    const r = Number(this.v.getBigUint64(at, true)) - this.base, s = this.sections.find(s => r >= s.va && r < s.va + s.size);
    return s ? r - s.va + s.raw : -1;
  }
  // Each entry is a packet, or a base packet plus a few replaced bytes.
  packet(crc) {
    if (this.found.has(crc)) return this.found.get(crc);
    const { dll, v } = this;
    for (let p = 12; p + 20 <= dll.length; p += 4) {
      if (v.getUint32(p, true) !== crc) continue;
      const data = this.pointer(p - 12), size = v.getUint32(p - 4, true), base = this.pointer(p + 4), from = v.getUint32(p + 12, true), n = v.getUint32(p + 16, true);
      if (data < 0 || size < 16 || size > 65536) continue;
      let out = dll.slice(base < 0 ? data : base, (base < 0 ? data : base) + size);
      if (base >= 0) { if (from + n > size) continue; out.set(dll.subarray(data, data + n), from); }
      if (crc32(out) === crc) { this.found.set(crc, out); return out; }
    }
    throw new Error(`no decoder setup for ${crc.toString(16)}`);
  }
}

// The setup packet ends with a list of modes. Each says whether its packets are long or short, which is
// needed to work out where every packet sits in time. Reading backwards avoids parsing the rest.
export function readModes(setup) {
  const bit = i => setup[i >> 3] >> (i & 7) & 1, bits = (i, n) => { let x = 0; for (let k = 0; k < n; k++) x |= bit(i + k) << k; return x; };
  let end = setup.length * 8 - 1; while (!bit(end)) end--;            // framing bit
  const flags = []; let best = null;
  for (let p = end - 41; p > 0 && flags.length < 64; p -= 41) {       // flag 1, window 16, transform 16, mapping 8
    if (bits(p + 1, 16) || bits(p + 17, 16) || bits(p + 33, 8) > 63) break;
    flags.unshift(bit(p));
    if (bits(p - 6, 6) + 1 === flags.length) best = [...flags];
  }
  if (!best) throw new Error('could not read the Vorbis modes');
  return best;
}

function text(s) { return new TextEncoder().encode(s); }
export function toOgg(bank, setup) {
  const modes = readModes(setup), modeBits = modes.length > 1 ? 32 - Math.clz32(modes.length - 1) : 0;
  const id = new Uint8Array(30), iv = new DataView(id.buffer); id.set([1, ...text('vorbis')]); id[11] = bank.channels; iv.setUint32(12, bank.rate, true); id[28] = 0xb8; id[29] = 1; // blocks of 256 and 2048
  const vendor = text('RainWeb'), note = new Uint8Array(7 + 4 + vendor.length + 5), nv = new DataView(note.buffer);
  note.set([3, ...text('vorbis')]); nv.setUint32(7, vendor.length, true); note.set(vendor, 11); note[note.length - 1] = 1;
  const pages = []; let seq = 0;
  const page = (packets, granule, kind) => {
    const lace = packets.flatMap(p => [...new Array(Math.floor(p.length / 255)).fill(255), p.length % 255]), size = packets.reduce((n, p) => n + p.length, 0);
    const b = new Uint8Array(27 + lace.length + size), v = new DataView(b.buffer);
    b.set(text('OggS')); b[5] = kind; v.setBigInt64(6, BigInt(granule), true); v.setUint32(14, 1, true); v.setUint32(18, seq++, true); b[26] = lace.length; b.set(lace, 27);
    let at = 27 + lace.length; for (const p of packets) { b.set(p, at); at += p.length; }
    let c = 0; for (let i = 0; i < b.length; i++) c = c << 8 ^ OGG[(c >>> 24 ^ b[i]) & 255]; v.setUint32(22, c >>> 0, true);
    pages.push(b);
  };
  page([id], 0, 2);
  page([note], 0, 0); page([setup], 0, 0);
  const d = bank.data; let p = 0, time = 0, last = 0, group = [], laces = 0;
  while (p + 2 <= d.length) {
    const n = d[p] | d[p + 1] << 8; p += 2; if (!n || p + n > d.length) break;
    const packet = d.subarray(p, p + n); p += n;
    const size = modes[packet[0] >> 1 & (1 << modeBits) - 1] ? 2048 : 256, need = Math.floor(n / 255) + 1;
    if (laces + need > 255) { page(group, time, 0); group = []; laces = 0; }
    if (last) time += (last + size) / 4; last = size;
    group.push(packet); laces += need;
  }
  page(group, Math.min(time, bank.samples || time), 4);
  return new Blob(pages, { type: 'audio/ogg' });
}

// Plain samples to one Float32Array per channel.
export function toSamples(bank) {
  const n = bank.channels, kind = bank.mode;
  if (kind !== 2) throw new Error(`sound format ${kind} is not supported`);
  const d = new Int16Array(bank.data.buffer.slice(bank.data.byteOffset, bank.data.byteOffset + (bank.data.length & ~1))), count = Math.min(bank.samples, Math.floor(d.length / n));
  return Array.from({ length: n }, (_, c) => { const o = new Float32Array(count); for (let i = 0, k = c; i < count; i++, k += n) o[i] = d[k] / 32768; return o; });
}

export const BUNDLES = ['loadedsoundeffects', 'loadedsoundeffects_ambient', 'music_procedural', 'music_songs'];

// Lists the sounds in an opened bundle: name, length and where the data is.
export async function listClips(bundle) {
  const f = await bundle.contents(), out = [];
  for (const o of f.objects.values()) {
    if (o.cls !== 83) continue;
    const r = await f.read(o), name = r.str(); r.i32();
    const channels = r.i32(), rate = r.i32(); r.i32();
    const seconds = r.v.getFloat32(r.p, true); r.p += 4; r.u8(); r.u8(); r.align(); r.i32(); r.u8(); r.u8(); r.u8(); r.align();
    out.push({ name, channels, rate, seconds, source: r.str(), offset: r.i64(), size: r.i64() });
  }
  return out;
}
