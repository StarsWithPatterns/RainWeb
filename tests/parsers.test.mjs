import { test } from 'node:test';
import assert from 'node:assert/strict';
import { parseWorld, parseMap, parseRoom, parseRoomHeader, parseKeyValues, TILE } from '../site/js/parsers.js';
import { makeRoomText, WORLD_TXT, MAP_TXT } from './fixtures.mjs';

test('parseWorld reads rooms, connections and tags', () => {
  const w = parseWorld(WORLD_TXT);
  assert.equal(w.rooms.length, 4);
  assert.deepEqual(w.rooms[0], { name: 'TT_A01', connections: ['TT_A02', 'TT_S01'], tags: [] });
  assert.deepEqual(w.rooms[2].tags, ['SHELTER']);
  assert.deepEqual(w.rooms[1].connections, ['TT_A01', 'DISCONNECTED', 'GATE_TT_UU']);
  assert.ok(w.sections.CREATURES.length === 1);
});

test('parseMap reads positions and connections', () => {
  const m = parseMap(MAP_TXT);
  const a = m.rooms.get('TT_A01');
  assert.equal(a.canvasX, 100);
  assert.equal(a.devY, 20);
  assert.equal(a.subregion, 'Test Area');
  assert.equal(m.rooms.get('TT_A02').layer, 1);
  assert.equal(m.connections.length, 1);
  assert.equal(m.connections[0].b, 'TT_A02');
});

test('parseRoom reads size, cameras and column-major geometry', () => {
  const text = makeRoomText('TT_A01', 5, 4, {
    cameras: [[-20, 10], [1200, 10]],
    water: 2,
    cell: (x, y) => (x === 4 && y === 0 ? '1' : x === 2 && y === 3 ? '3,4' : x === 1 && y === 1 ? '0,1,2' : '0'),
  });
  const r = parseRoom(text);
  assert.equal(r.name, 'TT_A01');
  assert.equal(r.width, 5);
  assert.equal(r.height, 4);
  assert.equal(r.waterLevel, 2);
  assert.deepEqual(r.cameras, [{ x: -20, y: 10 }, { x: 1200, y: 10 }]);
  assert.ok(r.hasGeometry);
  assert.equal(r.tile(4, 0), TILE.SOLID);
  assert.equal(r.tile(2, 3), TILE.FLOOR);
  assert.ok(r.has(2, 3, 4));
  assert.ok(r.has(1, 1, 1) && r.has(1, 1, 2));
  assert.equal(r.tile(0, 0), TILE.AIR);
});

test('parseRoom rejects non-room text', () => {
  assert.throws(() => parseRoom('hello\nworld'));
});

test('parseRoomHeader reads only the size', () => {
  assert.deepEqual(parseRoomHeader(makeRoomText('X', 7, 9)), { width: 7, height: 9 });
});

test('parseKeyValues', () => {
  assert.deepEqual(parseKeyValues('Palette: 12\nEffectColorA: 3 // c\n'), { Palette: '12', EffectColorA: '3' });
});
