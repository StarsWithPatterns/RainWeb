import test from 'node:test';
import assert from 'node:assert/strict';
import { VFS } from '../site/js/vfs.js';
import { collect, dataFolder } from '../site/game/play.js';
import { UnityResources, decodeTexture } from '../site/game/unityassets.js';

// Builds a tiny made-up Unity file (version 22, no type trees). No game data is involved.
class Writer {
  constructor(le = true) { this.b = []; this.le = le; }
  n(v, size) { const a = []; let x = BigInt.asUintN(size * 8, BigInt(v)); for (let i = 0; i < size; i++) { a.push(Number(x & 255n)); x >>= 8n; } this.b.push(...(this.le ? a : a.reverse())); return this; }
  u8(v) { return this.n(v, 1); } i16(v) { return this.n(v, 2); } i32(v) { return this.n(v, 4); } i64(v) { return this.n(v, 8); }
  raw(a) { this.b.push(...a); return this; }
  align() { while (this.b.length % 4) this.b.push(0); return this; }
  cstr(s) { return this.raw(new TextEncoder().encode(s)).u8(0); }
  str(s) { const e = new TextEncoder().encode(s); return this.i32(e.length).raw(e).align(); }
}
function unityFile(objects, externals = []) {
  const m = new Writer(); m.cstr('2020.3.45f1').i32(19).u8(0).i32(objects.length);
  for (const o of objects) m.i32(o.cls).u8(0).i16(-1).raw(new Array(16).fill(0));
  m.i32(objects.length); let at = 0;
  while ((48 + m.b.length) % 4) m.u8(0);
  objects.forEach((o, i) => { m.i64(o.id).i64(at).i32(o.data.length).i32(i); at += o.data.length; });
  m.i32(0).i32(externals.length);
  for (const e of externals) m.cstr('').raw(new Array(16).fill(0)).i32(0).cstr(e);
  const dataAt = 48 + m.b.length;
  const h = new Writer(false); h.i32(0).i32(0).i32(22).i32(0).u8(0).raw([0, 0, 0]).i32(m.b.length).i64(0).i64(dataAt).i64(0);
  return new Blob([new Uint8Array([...h.b, ...m.b, ...objects.flatMap(o => o.data)])]);
}

test('reads text and a texture through the resource list', async () => {
  const list = new Writer().i32(2).str('atlases/thing').i32(1).i64(5).str('atlases/thing').i32(1).i64(-6).b;
  const text = new Writer().str('thing').str('{"frames":{}}').b;
  const tex = new Writer().str('thing').i32(0).u8(0).u8(0).align().i32(2).i32(1).i32(8).i32(0).i32(4).i32(1).raw([1, 0, 0, 0]).align().i32(0).i32(1).i32(2)
    .raw(new Array(24).fill(0)).i32(0).i32(1).i32(0).i32(0).i64(4).i32(8).str('res.resS').b;
  const files = {
    globalgamemanagers: unityFile([{ cls: 147, id: 1, data: list }], ['resources.assets']),
    'resources.assets': unityFile([{ cls: 49, id: 5, data: text }, { cls: 28, id: -6, data: tex }]),
    'res.resS': new Blob([new Uint8Array([9, 9, 9, 9, 1, 2, 3, 4, 5, 6, 7, 8])]),
  };
  const r = await UnityResources.open(async n => files[n] ?? null);
  const x = await r.load('Atlases/Thing');
  assert.equal(x.text, '{"frames":{}}');
  assert.equal(x.texture.width, 2);
  assert.deepEqual([...x.texture.rgba], [1, 2, 3, 4, 5, 6, 7, 8]);
});

test('decodes a solid DXT1 block', () => {
  const out = decodeTexture(new Uint8Array([0x00, 0xf8, 0, 0, 0, 0, 0, 0]), 4, 4, 10);
  assert.deepEqual([...out.slice(0, 4)], [255, 0, 0, 255]);
  assert.deepEqual([...out.slice(60)], [255, 0, 0, 255]);
});

const f = path => ({ path: `Rain World/${path}`, file: new Blob(['x']) });
const SA = 'RainWorld_Data/StreamingAssets/';
const install = ['UnityPlayer.dll', 'RainWorld_Data/Managed/Assembly-CSharp.dll', 'RainWorld_Data/Managed/Mono.Cecil.dll', 'RainWorld_Data/resources.assets', SA + 'text/a.txt', SA + 'World/XX/world_XX.txt',
  SA + 'World/XX-Rooms/XX_A01_1.png', SA + 'mods/extra/world/a.txt', SA + 'AssetBundles/music_songs', SA + 'mergedmods/b.txt'].map(f);

test('collects loose files with lower-case paths, and leaves mods and bundles out', async () => {
  const root = VFS.fromFileList(install), sa = await root.sub('RainWorld_Data/StreamingAssets');
  const got = await collect(root, sa, 'RainWorld_Data/StreamingAssets');
  assert.deepEqual(got.files.map(x => x[0]).sort(), ['text/a.txt', 'world/xx-rooms/xx_a01_1.png', 'world/xx/world_xx.txt']);
  assert.deepEqual(got.dlls.map(x => x[0]).sort(), ['Assembly-CSharp', 'Mono.Cecil']);
  assert.deepEqual(got.data.map(x => x[0]), ['resources.assets']);
  assert.deepEqual(got.bundles.map(x => x[0]), ['music_songs']);
  assert.ok(got.player);
});

test('explains when only StreamingAssets was picked', async () => {
  const sa = await VFS.fromFileList(install).sub('RainWorld_Data/StreamingAssets');
  await assert.rejects(collect(sa, sa, '.'), /whole Rain World folder/);
  assert.equal(dataFolder('StreamingAssets'), '');
  assert.equal(dataFolder('RainWorld_Data/StreamingAssets'), 'RainWorld_Data');
});
test('takes the mods that come with the game and leaves the others', async () => {
  const sa = 'RainWorld_Data/StreamingAssets/';
  const extra = ['mods/moreslugcats/modinfo.json', 'mods/devtools/modinfo.json', 'mods/watcher/modinfo.json', 'mods/someones-mod/modinfo.json', 'mergedmods/world/regions.txt'].map(p => f(SA + p));
  const root = VFS.fromFileList([...install, ...extra]), got = await collect(root, await root.sub('RainWorld_Data/StreamingAssets'), 'RainWorld_Data/StreamingAssets');
  assert.deepEqual(got.files.map(x => x[0]).filter(p => /^m/.test(p)), ['mods/devtools/modinfo.json', 'mods/moreslugcats/modinfo.json']);
});
