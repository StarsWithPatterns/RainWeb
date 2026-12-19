// Runs the game away from the page, so loading never freezes it. Everything here stays on the player's computer.
import { dotnet } from './runtime/dotnet.js';
import { Renderer } from './renderer.js';
import { UnityResources } from './unityassets.js';

// What the game asks Unity's packed resources for: every sprite sheet, except fonts for other alphabets, and a few loose images.
const LOOSE = ['palettes/noise', 'palettes/noise2', 'palettes/textgradient', 'palettes/citypalette', 'illustrations/cloudstexture', 'illustrations/apartments'];
const wanted = path => path.startsWith('atlases/') ? !/font.*(chi|jap|kor|rus|tha)|ps4glyphs|copy/.test(path) : LOOSE.includes(path);

let host, renderer, keys = 0, running = false, last = 0, ticks = 0, frames = 0, since = 0;
const say = text => postMessage({ type: 'progress', text });
const bytes = async f => new Uint8Array(await f.arrayBuffer());

async function load({ canvas, room, dlls, data, files }) {
  renderer = new Renderer(canvas);
  say('Starting .NET…');
  const rt = await dotnet.create();
  rt.setModuleImports('rainweb', { upload: (...a) => renderer.upload(...a), layer: (...a) => renderer.layer(...a), palette: id => renderer.palette(id) });
  await rt.runMain();
  host = (await rt.getAssemblyExports('Host')).Host;

  say('Reading the game code…');
  for (const [name, f] of dlls) host.AddDll(name, await bytes(f));
  say('Preparing the game code. This can take a while…');
  await new Promise(r => setTimeout(r, 30));
  let t = performance.now(); host.Prepare(); console.log(`prepared in ${Math.round(performance.now() - t)} ms`);

  await addFiles(files);
  say('Unpacking sprites…');
  const byName = new Map(data.map(([n, f]) => [n.toLowerCase(), f]));
  const res = await UnityResources.open(async n => byName.get(n.toLowerCase()) ?? null);
  for (const path of [...res.index.keys()].filter(wanted)) {
    try {
      const x = await res.load(path);
      if (x.text) host.AddText(path, x.text);
      if (x.texture) host.AddTexture(path, x.texture.width, x.texture.height, x.texture.rgba);
    } catch (e) { console.warn(path, e.message); }
  }
  say('Starting the game…');
  await new Promise(r => setTimeout(r, 30));
  t = performance.now(); host.Boot(); console.log(`booted in ${Math.round(performance.now() - t)} ms`);
  begin(room);
}

async function addFiles(files) {
  let done = 0;
  for (const [path, f] of files) {
    host.AddFile(path, await bytes(f));
    if (++done % 100 === 0) say(`Reading game data… ${done}/${files.length}`);
  }
}

function begin(room) {
  running = false; say(`Loading ${room}…`);
  setTimeout(() => {
    try {
      const t = performance.now(); host.Start(room); console.log(`${room} loaded in ${Math.round(performance.now() - t)} ms`);
      running = true; last = since = performance.now(); postMessage({ type: 'playing' }); requestAnimationFrame(step);
    } catch (e) { fail(e); }
  }, 30);
}

function step(now) {
  if (!running) return;
  try {
    renderer.begin(); ticks += host.Frame(Math.max(0, now - last), keys); renderer.end();
  } catch (e) { return fail(e); }
  last = now; frames++; keys &= ~256;
  if (now - since > 1000) {
    const [name, state, objects, at, cam, errors] = host.Status().split('|');
    postMessage({ type: 'status', room: name, state, objects: +objects, at, cam, errors: +errors, ticks: ticks * 1000 / (now - since), fps: frames * 1000 / (now - since) });
    ticks = frames = 0; since = now;
  }
  requestAnimationFrame(step);
}

function fail(e) { running = false; console.error(e); postMessage({ type: 'error', text: e?.message ?? String(e) }); }

onmessage = ({ data: m }) => {
  if (m.type === 'load') load(m).catch(fail);
  else if (m.type === 'keys') keys = keys & 256 | m.keys;
  else if (m.type === 'restart') keys |= 256;
  else if (m.type === 'room') { running = false; addFiles(m.files).then(() => begin(m.room), fail); }
  else if (m.type === 'pause') { running = false; }
  else if (m.type === 'resume' && host && !running) { running = true; last = since = performance.now(); ticks = frames = 0; requestAnimationFrame(step); }
};
