// Mods the player adds as a zip. They are unpacked in this browser and kept there, next to the game files.
// A kept mod is { folder, id, name, version, requires, files: [[path, start, size]], data }, with all its files in one Blob.
import { readZip, unpack } from './zip.js';
import { getAll, put, remove, get } from './store.js';

export const COMES_WITH_GAME = new Set(['devtools', 'expedition', 'jollycoop', 'moreslugcats', 'rwremix', 'versioning', 'watcher', 'rainweb']);

// An id can hold any text. Keep in step with Files.FolderOf in the runner.
export const folderName = id => id.toLowerCase().replace(/[^a-z0-9._-]+/g, '-').replace(/^[.-]+|[.-]+$/g, '');

// Mod makers write modinfo.json by hand, and the game is forgiving about mistakes in it.
export function modInfo(text) {
  text = text.replace(/^\uFEFF/, '');
  const pick = k => { const m = new RegExp(`"${k}"\\s*:\\s*"((?:[^"\\\\]|\\\\.)*)"`, 'i').exec(text); return m ? m[1].replace(/\\(.)/g, '$1') : ''; };
  let j = {}; try { j = JSON.parse(text); } catch { const r = /"requirements"\s*:\s*\[([^\]]*)\]/i.exec(text); j = { id: pick('id'), name: pick('name'), version: pick('version'), requirements: [...(r?.[1] ?? '').matchAll(/"([^"]+)"/g)].map(m => m[1]) }; }
  const str = v => typeof v === 'string' || typeof v === 'number' ? String(v).trim() : '';
  return { id: str(j?.id), name: str(j?.name) || str(j?.id), version: str(j?.version), requires: (Array.isArray(j?.requirements) ? j.requirements : []).map(str).filter(Boolean) };
}

// Finds every mod in a zip, as [folder in the zip, its entries]. Steam names the folders by number, and a zip may hold several.
export function findMods(entries) {
  const ok = entries.filter(([p]) => !/(^|\/)(__MACOSX|\.\.)\//.test(p));
  let tops = ok.filter(([p]) => /(^|\/)modinfo\.json$/i.test(p)).map(([p]) => p.slice(0, -'modinfo.json'.length)).sort((a, b) => a.length - b.length);
  tops = tops.filter((t, i) => !tops.slice(0, i).some(u => t.startsWith(u)));
  return tops.map(t => [t, ok.filter(([p]) => p.startsWith(t)).map(([p, e]) => [p.slice(t.length), e])]);
}

// Unpacks all mods in a zip and keeps them. Gives [{ ...mod, updated }].
export async function addZip(file, tell = () => {}) {
  if (typeof DecompressionStream === 'undefined') throw new Error('This browser cannot unpack zips.');
  const found = findMods(await readZip(file)); if (!found.length) throw new Error('There is no Rain World mod in this zip. Zip the folder of the mod, the one with modinfo.json in it.');
  const total = found.reduce((n, [, f]) => n + f.reduce((m, [, e]) => m + e.size, 0), 0), mods = []; let done = 0, skipped = 0;
  for (const [, entries] of found) {
    const files = []; let whole = [], pieces = [], held = 0, at = 0;
    const flush = () => { if (pieces.length) whole.push(new Blob(pieces)); pieces = []; held = 0; };
    await unpack(file, entries, (path, size) => files.push([path.toLowerCase(), at, size]), b => { pieces.push(b.slice()); at += b.length; held += b.length; done += b.length; if (held > 16 << 20) { flush(); tell(done / total); } });
    flush(); const data = new Blob(whole), [, from, size] = files.find(f => f[0] === 'modinfo.json'), info = modInfo(await data.slice(from, from + size).text()), folder = folderName(info.id);
    if (!folder) throw new Error('The modinfo.json in this zip has no id, so the game could not use it.');
    if (COMES_WITH_GAME.has(folder)) { skipped++; continue; }
    mods.push({ folder, ...info, files, data });
  }
  if (!mods.length) throw new Error(skipped ? 'This comes with the game, so it does not need to be added.' : 'There is no Rain World mod in this zip.');
  for (const m of mods) {
    m.updated = !!await get(`mod:${m.folder}`); const { updated, ...keep } = m;
    if (updated) await remove('mods'); // the combined files may hold pieces of the old version
    await put(`mod:${m.folder}`, keep).catch(e => { throw new Error(e?.name === 'QuotaExceededError' ? 'This browser does not have enough free space for the mod.' : `The mod could not be saved: ${e?.message}`); });
  }
  return mods;
}
export const addedMods = async () => (await getAll('mod:')).map(([, m]) => m).sort((a, b) => a.folder < b.folder ? -1 : 1);
export const removeMod = folder => remove(`mod:${folder}`);

// The files of a mod as paths in the game folder.
export const modFiles = m => m.files.map(([p, at, size]) => [`mods/${m.folder}/${p}`, m.data.slice(at, at + size)]);
// The code of a mod as ["folder/file.dll", Blob]. Some mods hold one copy for old versions of the game and one for new ones.
export function modCode(m) {
  const all = m.files.filter(([p]) => p.endsWith('.dll')), under = d => all.filter(([p]) => p.startsWith(d));
  const old = [...new Set(all.map(([p]) => /^v[\d.]+\/plugins\//.exec(p)?.[0]).filter(Boolean))].sort((a, b) => b.localeCompare(a, 'en', { numeric: true }));
  const use = ['newest/plugins/', 'plugins/', ...old].map(under).find(l => l.length) ?? [];
  return use.map(([p, at, size]) => [`${m.folder}/${p.split('/').pop()}`, m.data.slice(at, at + size)]);
}

// What to tell the player after adding mods. notes: folder -> why its code is left out. all: every added mod.
export function news(added, all, notes) {
  const have = new Set([...COMES_WITH_GAME].filter(i => i !== 'watcher')), by = new Map(all.map(m => [m.id.toLowerCase(), m])), said = [];
  for (const m of added) {
    const l = [`${m.name} was ${m.updated ? 'updated' : 'added'}.`]; let ok = true;
    if (notes.get(m.folder)) { ok = false; l.push('Its code cannot run in the browser yet.', 'Only its rooms, art, sounds and text can work.'); }
    for (const r of m.requires) {
      const need = by.get(r.toLowerCase());
      if (r.toLowerCase() === 'watcher') { ok = false; l.push('It needs The Watcher, which does not work here yet.'); }
      else if (need && notes.get(need.folder)) { ok = false; l.push(`It needs ${need.name}, whose code cannot run in the browser yet.`); }
      else if (!need && !have.has(r.toLowerCase())) { ok = false; l.push(`It also needs the mod "${r}". Add that one too.`); }
    }
    if (ok && !m.updated) l.push('Tick it in the list, then press APPLY MODS.');
    said.push(l.join('\n'));
  }
  return said.length > 4 ? `${added.length} mods were added.\nTick the ones you want in the list, then press APPLY MODS.` : said.join('\n\n');
}
