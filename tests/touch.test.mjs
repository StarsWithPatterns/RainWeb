import test from 'node:test';
import assert from 'node:assert/strict';
import { directions, taps } from '../site/game/touch.js';

const LEFT = 'T:1,0', RIGHT = 'T:1,1', DOWN = 'T:2,0', UP = 'T:2,1';
test('the stick gives eight directions and nothing in the middle', () => {
  assert.deepEqual(directions(0.1, 0.1), []); assert.deepEqual(directions(1, 0), [RIGHT]); assert.deepEqual(directions(-1, 0.3), [LEFT]);
  assert.deepEqual(directions(0, 1), [UP]); assert.deepEqual(directions(0.2, -1), [DOWN]); assert.deepEqual(directions(0.7, 0.7), [RIGHT, UP]); assert.deepEqual(directions(-0.7, -0.7), [LEFT, DOWN]);
});
const later = ms => new Promise(r => setTimeout(r, ms));
test('a short tap points first, then presses and lets go', async () => {
  const seen = [], tap = taps(m => seen.push(m.buttons), 10); tap('pointerdown', 5, 6); tap('pointerup', 5, 6); assert.deepEqual(seen, [0]); await later(60); assert.deepEqual(seen, [0, 1, 0]);
});
test('a long tap stays pressed until the finger is lifted', async () => {
  const seen = [], tap = taps(m => seen.push([m.x, m.buttons]), 10); tap('pointerdown', 1, 1); await later(40); tap('pointermove', 2, 1); await later(20); tap('pointerup', 2, 1); await later(30);
  assert.deepEqual(seen, [[1, 0], [1, 1], [2, 1], [2, 0]]);
});
