import test from 'node:test';
import assert from 'node:assert/strict';
import { findMods, folderName, modInfo, modCode, modFiles, news } from '../site/js/mods.js';

const e = {};
test('finds mods wherever they are in a zip', () => {
  const names = z => findMods(z.map(p => [p, e])).map(([top, files]) => [top, files.map(f => f[0])]);
  assert.deepEqual(names(['modinfo.json', 'world/a.txt']), [['', ['modinfo.json', 'world/a.txt']]]);
  assert.deepEqual(names(['1/modinfo.json', '1/plugins/a.dll', '2/ModInfo.json', '2/x.png', 'readme.txt']), [['1/', ['modinfo.json', 'plugins/a.dll']], ['2/', ['ModInfo.json', 'x.png']]]);
  assert.deepEqual(names(['__MACOSX/m/modinfo.json', 'm/modinfo.json', 'm/extra/modinfo.json']), [['m/', ['modinfo.json', 'extra/modinfo.json']]]);
  assert.deepEqual(names(['a/readme.txt']), []);
  assert.deepEqual(names(['m/modinfo.json', 'm/../../evil.txt']), [['m/', ['modinfo.json']]]);
});
test('reads what a mod says about itself, also with mistakes in it', () => {
  assert.deepEqual(modInfo('\uFEFF{"id":"a.b","name":"A","version":"1.0","requirements":["c"]}'), { id: 'a.b', name: 'A', version: '1.0', requires: ['c'] });
  assert.deepEqual(modInfo('{\n"id": "a b", // mine\n"name": "Say \\"hi\\"",\n"version": "2",\n"requirements": ["x", "y"],\n}'), { id: 'a b', name: 'Say "hi"', version: '2', requires: ['x', 'y'] });
  assert.deepEqual(modInfo('nothing'), { id: '', name: '', version: '', requires: [] });
});
test('makes a safe folder name from an id', () => {
  assert.equal(folderName('Observing eyes DMS'), 'observing-eyes-dms'); assert.equal(folderName('una.scarfmod'), 'una.scarfmod'); assert.equal(folderName('../../x'), 'x'); assert.equal(folderName('..'), '');
});
const mod = files => ({ folder: 'm', id: 'm', files: files.map((p, i) => [p, i, 1]), data: new Blob(['abcdef']) });
test('takes the code meant for the newest game', async () => {
  const of = files => modCode(mod(files)).map(c => c[0]);
  assert.deepEqual(of(['plugins/a.dll', 'world/x.txt']), ['m/a.dll']);
  assert.deepEqual(of(['plugins/a.dll', 'newest/plugins/b.dll']), ['m/b.dll']);
  assert.deepEqual(of(['v1.9.15/plugins/a.dll', 'v1.10.4/plugins/b.dll']), ['m/b.dll']);
  assert.deepEqual(of(['world/x.txt']), []);
  const [[path, blob]] = modFiles(mod(['one', 'two'])).slice(1); assert.equal(path, 'mods/m/two'); assert.equal(await blob.text(), 'b');
});
test('tells the player what to expect', () => {
  const a = { folder: 'a', id: 'A', name: 'Art pack', requires: ['dress', 'moreslugcats'] }, d = { folder: 'dress', id: 'dress', name: 'Dress', requires: [] }, notes = new Map([['dress', 'why']]);
  assert.match(news([a], [a], new Map()), /also needs the mod "dress"/); assert.match(news([a], [a, d], notes), /needs Dress, whose code/);
  assert.match(news([d], [d], notes), /cannot run in the browser yet/); assert.match(news([d], [d], new Map()), /press APPLY MODS/); assert.match(news([{ ...d, updated: true }], [d], new Map()), /^Dress was updated\.$/);
});
