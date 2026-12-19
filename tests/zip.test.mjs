import test from 'node:test';
import assert from 'node:assert/strict';
import zlib from 'node:zlib';
import { readZip, gameFiles, unpack } from '../site/js/zip.js';

// Builds a small zip. big: write sizes and places the way zips over 4 GB do.
function zip(files, { big = false, flags = 0, method = 8 } = {}) {
  const parts = [], dir = []; let at = 0; const put = b => { parts.push(b); at += b.length; };
  for (const [name, text] of files) {
    const raw = Buffer.from(text), n = Buffer.from(name), body = method === 8 ? zlib.deflateRawSync(raw) : raw, start = at;
    const h = Buffer.alloc(30); h.writeUInt32LE(0x04034b50, 0); h.writeUInt16LE(method, 8); h.writeUInt16LE(n.length, 26); h.writeUInt16LE(3, 28); put(Buffer.concat([h, n, Buffer.from([1, 2, 3]), body]));
    const x = big ? Buffer.alloc(28) : Buffer.alloc(0); if (big) { x.writeUInt16LE(1, 0); x.writeUInt16LE(24, 2); x.writeBigUInt64LE(BigInt(raw.length), 4); x.writeBigUInt64LE(BigInt(body.length), 12); x.writeBigUInt64LE(BigInt(start), 20); }
    const d = Buffer.alloc(46); d.writeUInt32LE(0x02014b50, 0); d.writeUInt16LE(flags, 8); d.writeUInt16LE(method, 10); d.writeUInt32LE(big ? 0xffffffff : body.length, 20); d.writeUInt32LE(big ? 0xffffffff : raw.length, 24); d.writeUInt16LE(n.length, 28); d.writeUInt16LE(x.length, 30); d.writeUInt32LE(big ? 0xffffffff : start, 42);
    dir.push(Buffer.concat([d, n, x]));
  }
  const from = at, list = Buffer.concat(dir); put(list);
  if (big) {
    const z = Buffer.alloc(56), l = Buffer.alloc(20), here = at; z.writeUInt32LE(0x06064b50, 0); z.writeBigUInt64LE(BigInt(files.length), 32); z.writeBigUInt64LE(BigInt(list.length), 40); z.writeBigUInt64LE(BigInt(from), 48);
    l.writeUInt32LE(0x07064b50, 0); l.writeBigUInt64LE(BigInt(here), 8); put(z); put(l);
  }
  const e = Buffer.alloc(22); e.writeUInt32LE(0x06054b50, 0); e.writeUInt16LE(big ? 0xffff : files.length, 10); e.writeUInt32LE(big ? 0xffffffff : list.length, 12); e.writeUInt32LE(big ? 0xffffffff : from, 16); put(e);
  return new Blob(parts);
}
async function contents(blob, files) {
  const out = {}; let now; const d = new TextDecoder();
  await unpack(blob, files, p => { now = p; out[p] = ''; }, b => { out[now] += d.decode(b); }); return out;
}
const some = [['Games/Rain World/', ''], ['Games/Rain World/UnityPlayer.dll', 'player'], ['Games/Rain World/RainWorld_Data/a.txt', 'hello '.repeat(500)], ['Games/other.txt', 'no'], ['Games/Rain World/RainWorld_Data/empty.txt', '']];

for (const big of [false, true]) for (const method of [0, 8]) test(`reads a ${big ? 'very large' : 'normal'} zip, ${method ? 'compressed' : 'stored'}`, async () => {
  const z = zip(some, { big, method }), files = gameFiles(await readZip(z), 'mine').map(f => [f.path, f.file]);
  assert.deepEqual(files.map(f => f[0]), ['mine/UnityPlayer.dll', 'mine/RainWorld_Data/a.txt', 'mine/RainWorld_Data/empty.txt']);
  assert.deepEqual(await contents(z, files), { 'mine/UnityPlayer.dll': 'player', 'mine/RainWorld_Data/a.txt': 'hello '.repeat(500), 'mine/RainWorld_Data/empty.txt': '' });
});
test('says what is wrong with a zip it cannot use', async () => {
  await assert.rejects(readZip(new Blob(['not a zip at all, only some text'])), /not a zip/);
  await assert.rejects(readZip(zip(some, { flags: 1 })), /password/);
  const odd = zip(some, { method: 9 }); await assert.rejects(readZip(odd).then(e => contents(odd, e)), /compression/);
  const cut = zip(some), e = await readZip(cut); e[1][1].size++; await assert.rejects(contents(cut, e), /damaged/);
});
