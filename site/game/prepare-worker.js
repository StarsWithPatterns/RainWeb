// Prepares part of the game's code. See prepare.js.
import { dotnet } from './runtime/dotnet.js';

onmessage = async ({ data: { dlls, part } }) => {
  try {
    const rt = await dotnet.create(); rt.setModuleImports('rainweb', {}); await rt.runMain(); const host = (await rt.getAssemblyExports('Host')).Host;
    for (const [name, bytes] of dlls) host.AddDll(name, bytes);
    const t = performance.now(), names = host.Prepare(part).split('\n').filter(Boolean), out = names.map(n => [n, host.Take(n)]);
    console.log(`prepared ${part || 'everything'} in ${Math.round(performance.now() - t)} ms`);
    postMessage({ version: host.Version(), dlls: out }, out.map(d => d[1].buffer));
  } catch (e) { console.error(e); postMessage({ error: e?.message ?? String(e) }); }
};
