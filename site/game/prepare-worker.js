// Prepares part of the game's code. See prepare.js.
import { dotnet } from './runtime/dotnet.js';

onmessage = async ({ data: { dlls, part, ready, mods } }) => {
  try {
    const rt = await dotnet.create(); rt.setModuleImports('rainweb', {}); await rt.runMain(); const host = (await rt.getAssemblyExports('Host')).Host;
    for (const [name, bytes] of dlls) host.AddDll(name, bytes);
    for (const [name, bytes] of ready ?? []) host.AddReady(name, bytes);
    for (const [name, bytes] of mods ?? []) host.AddMod(name, bytes);
    const t = performance.now(), list = mods ? host.PrepareMods() : '', names = (mods ? host.Ready() : host.Prepare(part)).split('\n').filter(Boolean), out = names.map(n => [n, host.Take(n)]);
    console.log(`prepared ${mods ? 'mods' : part || 'everything'} in ${Math.round(performance.now() - t)} ms`);
    postMessage({ version: host.Version(), list, dlls: out }, out.map(d => d[1].buffer));
  } catch (e) { console.error(e); postMessage({ error: e?.message ?? String(e) }); }
};
