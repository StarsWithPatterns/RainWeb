import test from 'node:test';
import assert from 'node:assert/strict';
import { Bundle, lz4 } from '../site/game/bundle.js';
import { SetupTable, readBank, readModes, toOgg, toSamples } from '../site/game/sounds.js';

// Everything here is made up. No game data is involved.
const le = (v, n) => Array.from({ length: n }, (_, i) => Number(BigInt(v) >> BigInt(8 * i) & 255n));
const be = (v, n) => le(v, n).reverse();
const txt = s => [...new TextEncoder().encode(s)];

function bank({ mode, rateIndex = 9, channels = 1, samples, crc, data }) {
  const extra = crc === undefined ? [] : [...le(11 * 2 ** 25 + 4 * 2, 4), ...le(crc, 4)];
  const head = BigInt(extra.length ? 1 : 0) | BigInt(rateIndex) << 1n | BigInt(channels === 2 ? 1 : 0) << 5n | BigInt(samples) << 34n;
  return new Uint8Array([...txt('FSB5'), ...le(1, 4), ...le(1, 4), ...le(8 + extra.length, 4), ...le(0, 4), ...le(data.length, 4), ...le(mode, 4), ...new Array(32).fill(0), ...le(head, 8), ...extra, ...data]);
}

test('unpacks LZ4, including overlapping copies', () => {
  assert.deepEqual([...lz4(new Uint8Array([0x24, 97, 98, 2, 0, 0x10, 99]), 11)], txt('ababababab').concat(99));
});

test('reads part of a file that spans bundle blocks', async () => {
  const body = new Uint8Array(300).map((_, i) => i), info = [...new Array(16).fill(0), ...be(2, 4), ...be(200, 4), ...be(200, 4), 0, 0, ...be(100, 4), ...be(100, 4), 0, 0, ...be(1, 4), ...be(50, 8), ...be(250, 8), ...be(0, 4), ...txt('CAB-x'), 0];
  const head = [...txt('UnityFS'), 0, ...be(6, 4), ...txt('5.x.x'), 0, ...txt('2020.3.45f1'), 0, ...be(0, 8), ...be(info.length, 4), ...be(info.length, 4), ...be(64, 4)];
  const b = await Bundle.open(new Blob([new Uint8Array([...head, ...info]), body]));
  const got = new Uint8Array(await b.file('archive:/x/CAB-x').slice(140, 160).arrayBuffer());
  assert.deepEqual([...got], [...body.slice(190, 210)]);
});

test('splits plain stereo samples into channels', () => {
  const b = readBank(bank({ mode: 2, channels: 2, samples: 2, data: [...le(16384, 2), ...le(65536 - 16384, 2), 0, 0, ...le(32767, 2)] }));
  assert.equal(b.rate, 44100); assert.equal(b.channels, 2);
  const [l, r] = toSamples(b); assert.deepEqual([...l], [0.5, 0]); assert.equal(r[0], -0.5);
});

// Two modes, short then long, packed the way Vorbis ends its setup packet.
function setup() {
  const bits = []; const put = (v, n) => { for (let i = 0; i < n; i++) bits.push(v >> i & 1); };
  for (const c of [5, ...txt('vorbis'), 0x55, 0xaa]) put(c, 8);
  put(1, 6); for (const long of [0, 1]) { put(long, 1); put(0, 16); put(0, 16); put(0, 8); } put(1, 1);
  while (bits.length % 8) bits.push(0);
  return new Uint8Array(Array.from({ length: bits.length / 8 }, (_, i) => bits.slice(i * 8, i * 8 + 8).reduce((n, b, k) => n | b << k, 0)));
}

test('works out long and short packets and builds a valid Ogg file', async () => {
  const s = setup(); assert.deepEqual(readModes(s), [0, 1]);
  const packets = [[0, 1], [2, 1], [2, 2]].flatMap(p => [...le(p.length, 2), ...p]);
  const b = readBank(bank({ mode: 15, channels: 2, samples: 5000, crc: 7, data: packets })); assert.equal(b.crc, 7);
  const o = new Uint8Array(await toOgg(b, s).arrayBuffer()), v = new DataView(o.buffer), at = [];
  for (let i = 0; i + 4 <= o.length; i++) if (String.fromCharCode(...o.subarray(i, i + 4)) === 'OggS') at.push(i);
  assert.equal(at.length, 4);
  // short then long is (256 + 2048) / 4, long then long is 1024
  assert.equal(v.getBigInt64(at[3] + 6, true), 576n + 1024n);
});

test('finds a patched setup packet in a program file', () => {
  const dll = new Uint8Array(1024), v = new DataView(dll.buffer), base = 0x180000000n, file = 512, va = 4096;
  v.setUint32(60, 64, true); v.setUint16(64 + 6, 1, true); v.setUint16(64 + 20, 64, true); v.setBigUint64(64 + 48, base, true);
  const sec = 64 + 24 + 64; v.setUint32(sec + 12, va, true); v.setUint32(sec + 16, 512, true); v.setUint32(sec + 20, file, true);
  const ptr = o => base + BigInt(va + o - file), want = new Uint8Array(20).map((_, i) => i + 1); want[3] = 99;
  dll.set(want, 600); dll[603] = 4; dll[640] = 99; // the base packet, then the byte that replaces its fourth
  const crc = b => { let c = -1; for (const x of b) { c ^= x; for (let k = 0; k < 8; k++) c = c & 1 ? c >>> 1 ^ 0xedb88320 : c >>> 1; } return ~c >>> 0; };
  v.setBigUint64(700, ptr(640), true); v.setUint32(708, 20, true); v.setUint32(712, crc(want), true); v.setBigUint64(716, ptr(600), true); v.setUint32(724, 3, true); v.setUint32(728, 1, true);
  assert.deepEqual([...new SetupTable(dll).packet(crc(want))], [...want]);
  assert.throws(() => new SetupTable(dll).packet(1234), /no decoder setup/);
});
