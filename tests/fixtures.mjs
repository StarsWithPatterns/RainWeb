// Synthetic, hand-made stand-ins for Rain World files. They follow the file
// formats but contain no data from the game.

export function makeRoomText(name, w, h, { cameras = [[0, 0]], water = -1, cell } = {}) {
  const cells = [];
  for (let x = 0; x < w; x++) {
    for (let y = 0; y < h; y++) {
      cells.push(cell ? cell(x, y) : (y === h - 1 || x === 0 ? '1' : '0'));
    }
  }
  return [
    name,
    `${w}*${h}|${water}|0`,
    '0.0000*1.0000|0|0',
    cameras.map(c => c.join(',')).join('|'),
    'Border: Passable',
    '',
    '',
    '',
    '',
    '0',
    '',
    cells.join('|') + '|',
    '',
  ].join('\r\n');
}

export const WORLD_TXT = `// test region
ROOMS
TT_A01 : TT_A02, TT_S01
TT_A02 : TT_A01, DISCONNECTED, GATE_TT_UU
TT_S01 : TT_A01 : SHELTER
GATE_TT_UU : TT_A02, DISCONNECTED : GATE
END ROOMS

CREATURES
TT_A01 : 2-Green
END CREATURES
`;

export const MAP_TXT = `TT_A01: 100><200><10><20><0><Test Area
TT_A02: 300><200><40><20><1><
Connection: TT_A01,TT_A02,10,5,0,5,1,3
`;
