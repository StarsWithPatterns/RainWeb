// Runs the game away from the page, so loading never freezes it. Everything here stays on the player's computer.
import { dotnet } from './runtime/dotnet.js';
import { Renderer } from './renderer.js';
import { UnityResources } from './unityassets.js';
import { Bundle } from './bundle.js';
import { listClips } from './sounds.js';

// What the game asks Unity's packed resources for: every sprite sheet, except fonts for other alphabets, and a few loose images.
const LOOSE = ['palettes/noise', 'palettes/noise2', 'palettes/textgradient', 'palettes/citypalette', 'illustrations/cloudstexture', 'illustrations/apartments'];
const wanted = path => path.startsWith('atlases/') ? !/font.*(chi|jap|kor|rus|tha)|ps4glyphs|copy/.test(path) : LOOSE.includes(path);

let host, renderer, blobs, opened, running = false, last = 0, frames = 0, since = 0;
let scene = false, settings = { scale: 1, fps: 0, quality: '' }, next = 0;
const input = { codes: new Set(), tapped: new Set(), x: -1, y: -1, buttons: 0, clicked: 0, wheel: 0 };
const say = text => postMessage({ type: 'progress', text });
const breathe = () => new Promise(r => setTimeout(r, 30));

async function load({ canvas, room, code, again, data, files, bundles, saves, mods, settings: set, news }) {
  blobs = files.map(f => f[1]);
  const sync = new FileReaderSync(), shaders = files.filter(([p]) => p.startsWith('shaders/')).map(([p, f]) => { let t; return [p, () => t ??= sync.readAsText(f)]; });
  settings = { ...settings, ...set }; renderer = new Renderer(canvas, shaders, settings.scale);
  say('Starting .NET…');
  const rt = await dotnet.create();
  rt.setModuleImports('rainweb', {
    upload: (...a) => renderer.upload(...a), layer: (...a) => renderer.layer(...a), global: (...a) => renderer.global(...a), globalArray: (...a) => renderer.globalArray(...a), globalTexture: (...a) => renderer.globalTexture(...a), keyword: (...a) => renderer.keyword(...a),
    sound: text => postMessage({ type: 'sound', text }), save: (file, text) => postMessage({ type: 'save', file, text }), keepPack: (stamp, view) => postMessage({ type: 'mods', stamp, pack: view.slice() }),
    ask: what => postMessage({ type: 'ask', what }),
    // The game expects files at once. Workers can do that.
    open: id => { opened = new Uint8Array(new FileReaderSync().readAsArrayBuffer(blobs[id])); return opened.length; },
    read: view => { view.set(opened); opened = null; },
  });
  await rt.runMain();
  host = (await rt.getAssemblyExports('Host')).Host;

  if (host.Version() !== code.version && !again) { postMessage({ type: 'stale' }); return; }
  for (const [name, bytes] of code.dlls) host.AddReady(name, bytes);
  host.Load();

  host.SetFiles(files.map(f => f[0]).join('\n'));
  if (code.list) host.SetMods(code.list);
  if (news) host.News(news);
  for (const [file, text] of saves) host.AddSave(file, text);
  if (mods) host.AddPack(mods.stamp, mods.pack);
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
  say('Listing sounds…');
  for (const [name, f] of bundles) {
    try { host.AddClips((await listClips(await Bundle.open(f, name))).map(c => [name, c.name, c.seconds, c.rate, c.channels].join('\t')).join('\n')); } catch (e) { console.warn(name, e.message); }
  }
  say('Starting the game…'); await breathe();
  const t = performance.now(); host.Boot(); console.log(`booted in ${Math.round(performance.now() - t)} ms`);
  host.Quality(settings.quality); host.Start(room); postMessage({ type: 'playing' }); go();
}

function go() { if (running) return; running = true; last = since = performance.now(); frames = 0; requestAnimationFrame(step); }

function step(now) {
  if (!running) return;
  if (settings.fps) { const gap = 1000 / settings.fps; if (now < next - 2) { requestAnimationFrame(step); return; } next = Math.max(next + gap, now); }
  let on;
  try {
    // A quick tap between two frames still counts as a press.
    host.Input([...new Set([...input.codes, ...input.tapped])].join(' '), input.x, input.y, input.buttons | input.clicked, input.wheel);
    input.tapped.clear(); input.clicked = 0; input.wheel = 0;
    renderer.begin(now / 1000); on = host.Frame(Math.max(0, now - last)); renderer.end();
  } catch (e) { return fail(e); }
  last = now; frames++;
  if (frames % 8 === 0) { // tells the page when slugcat is on screen, for the touch buttons
    const [screen, , , , busy] = host.Status().split('|'), playing = /^(Game|SlideShow|IntroRoll)$/.test(screen) && busy !== '1'; if (playing !== scene) postMessage({ type: 'scene', playing: scene = playing });
  }
  if (!on) { running = false; postMessage({ type: 'quit' }); return; }
  if (now - since > 1000) {
    const [screen, room, slugcat, errors] = host.Status().split('|');
    postMessage({ type: 'status', screen, room, slugcat, errors: +errors, fps: frames * 1000 / (now - since) }); frames = 0; since = now;
  }
  requestAnimationFrame(step);
}

function fail(e) { running = false; console.error(e); postMessage({ type: 'error', text: e?.message ?? String(e) }); }

onmessage = ({ data: m }) => {
  if (m.type === 'load') load(m).catch(fail);
  else if (m.type === 'key') { if (m.down) { input.codes.add(m.code); input.tapped.add(m.code); } else input.codes.delete(m.code); }
  else if (m.type === 'mouse') { input.x = m.x; input.y = m.y; input.buttons = m.buttons; input.clicked |= m.buttons; input.wheel += m.wheel ?? 0; }
  else if (m.type === 'settings') { const was = settings; settings = { ...settings, ...m.settings }; if (renderer && was.scale !== settings.scale) renderer.resize(settings.scale); if (host && was.quality !== settings.quality) host.Quality(settings.quality); }
  else if (m.type === 'news') host?.News(m.text);
  else if (m.type === 'release') { input.codes.clear(); input.buttons = 0; }
  else if (m.type === 'start') { try { host.Start(m.room); go(); } catch (e) { fail(e); } }
  else if (m.type === 'pause') running = false;
  else if (m.type === 'resume' && host) go();
};
