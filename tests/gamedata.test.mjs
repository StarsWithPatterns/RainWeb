import { test } from 'node:test';
import assert from 'node:assert/strict';
import { VFS } from '../site/js/vfs.js';
import { Game } from '../site/js/gamedata.js';
import { makeRoomText, WORLD_TXT, MAP_TXT } from './fixtures.mjs';

// Minimal File stand-in for Node.
const file = (name, text) => ({ path: name, file: new Blob([text]) });

function fakeInstall(prefix) {
  const sa = `${prefix}/StreamingAssets`;
  return [
    file(`${sa}/world/tt/world_tt.txt`, WORLD_TXT),
    file(`${sa}/world/tt/map_tt.txt`, MAP_TXT),
    file(`${sa}/world/tt/properties.txt`, 'Palette: 3\n'),
    file(`${sa}/world/tt/displayname.txt`, 'Test Territory'),
    file(`${sa}/world/tt-rooms/tt_a01.txt`, makeRoomText('TT_A01', 10, 8)),
    file(`${sa}/world/tt-rooms/tt_a01_1.png`, 'png'),
    file(`${sa}/world/tt-rooms/tt_a01_settings.txt`, 'Palette: 5\n'),
    file(`${sa}/world/tt-rooms/tt_a02.txt`, makeRoomText('TT_A02', 12, 8)),
    file(`${sa}/world/gates/gate_tt_uu.txt`, makeRoomText('GATE_TT_UU', 20, 8)),
    file(`${sa}/palettes/palette0.png`, 'png'),
    file(`${sa}/mods/somemod/world/zz/world_zz.txt`, 'ROOMS\nZZ_A01 : DISCONNECTED\nEND ROOMS\n'),
    file(`${sa}/mods/somemod/world/zz-rooms/zz_a01.txt`, makeRoomText('ZZ_A01', 4, 4)),
    file(`${sa}/mods/somemod/world/tt-rooms/tt_a02.txt`, makeRoomText('TT_A02', 14, 8)),
  ];
}

test('finds StreamingAssets from the install folder and indexes everything', async () => {
  const vfs = VFS.fromFileList(fakeInstall('Rain World/RainWorld_Data'));
  const game = await Game.load(vfs);
  assert.deepEqual([...game.regions.keys()].sort(), ['TT', 'ZZ']);
  assert.equal(game.roomEntries('TT_A01')[0].images.length, 1);
  assert.equal(game.roomEntries('tt_a01')[0].settings, 'tt_a01_settings.txt');
  assert.equal(game.roomEntries('GATE_TT_UU').length, 1);
  // Base game copy comes first, mod copy second.
  const a02 = game.roomEntries('TT_A02');
  assert.equal(a02.length, 2);
  assert.equal(a02[0].source.id, 'base');
  assert.ok(game.palettes.has(0));

  const region = await game.loadRegion('TT');
  assert.equal(region.displayName, 'Test Territory');
  assert.equal(region.properties.Palette, '3');
  assert.equal(region.world.rooms.length, 4);
  assert.ok(region.map.rooms.has('TT_A01'));
});

test('also accepts StreamingAssets picked directly', async () => {
  const files = fakeInstall('x').map(f => ({ ...f, path: f.path.replace(/^x\//, '') }));
  const game = await Game.load(VFS.fromFileList(files));
  assert.ok(game.regions.has('TT'));
});

test('legacy World/Regions layout', async () => {
  const files = [
    file('RW/RainWorld_Data/StreamingAssets/World/Regions/OLD/world_OLD.txt', 'ROOMS\nOLD_A : DISCONNECTED\nEND ROOMS'),
    file('RW/RainWorld_Data/StreamingAssets/World/Regions/OLD/Rooms/OLD_A.txt', makeRoomText('OLD_A', 3, 3)),
  ];
  const game = await Game.load(VFS.fromFileList(files));
  assert.ok(game.regions.has('OLD'));
  assert.equal(game.roomEntries('OLD_A').length, 1);
});

test('reports a helpful error for the wrong folder', async () => {
  await assert.rejects(Game.load(VFS.fromFileList([file('Docs/readme.txt', 'hi')])), /does not look like a Rain World install/);
});
