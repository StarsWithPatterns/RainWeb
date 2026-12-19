// Unpacks sounds from the player's files, away from the page so playback and drawing stay smooth.
import { Bundle } from './bundle.js';
import { SetupTable, listClips, readBank, toOgg, toSamples } from './sounds.js';

const bundles = new Map(); let player, table;

async function find(bundle, name) {
  const b = await bundles.get(bundle); if (!b) throw new Error(`${bundle} is missing`);
  const c = b.clips.get(name.toLowerCase()); if (!c) throw new Error(`${name} is not in ${bundle}`);
  const bytes = new Uint8Array(await b.file.file(c.source).slice(c.offset, c.offset + c.size).arrayBuffer());
  return readBank(bytes);
}

onmessage = async ({ data: m }) => {
  if (m.type === 'open') {
    player = m.player;
    for (const [name, blob] of m.bundles) {
      const ready = (async () => { const file = await Bundle.open(blob, name); return { file, clips: new Map((await listClips(file)).map(c => [c.name.toLowerCase(), c])) }; })();
      ready.catch(() => {}); bundles.set(name, ready);
    }
    return;
  }
  try {
    const bank = await find(m.bundle, m.name);
    if (bank.mode === 15) {
      if (!player) throw new Error('UnityPlayer.dll is missing, so music cannot be unpacked');
      table ??= player.arrayBuffer().then(b => new SetupTable(new Uint8Array(b)));
      const ogg = await toOgg(bank, (await table).packet(bank.crc)).arrayBuffer();
      postMessage({ id: m.id, ogg }, [ogg]);
    } else {
      const channels = toSamples(bank); postMessage({ id: m.id, rate: bank.rate, channels }, channels.map(c => c.buffer));
    }
  } catch (e) { postMessage({ id: m.id, error: e.message }); }
};
