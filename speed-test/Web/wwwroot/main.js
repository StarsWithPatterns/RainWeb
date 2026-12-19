// ?room=SU_A22&creatures=pink=3,green=1&warmup=400&frames=400&draw=1&opt=--no-jiterpreter-traces-enabled
import { dotnet } from './_framework/dotnet.js';
const q = new URLSearchParams(location.search), out = document.getElementById('out');
const say = s => { out.textContent += s + '\n'; };
try {
  out.textContent = navigator.userAgent + '\n';
  let b = dotnet; if (q.get('opt')) b = b.withRuntimeOptions(q.get('opt').split(' '));
  const t0 = performance.now();
  const rt = await b.create(); await rt.runMain();
  const { Host } = await rt.getAssemblyExports(rt.getConfig().mainAssemblyName);
  say(`runtime start: ${(performance.now() - t0).toFixed(0)} ms`);
  Host.Mount(new Uint8Array(await (await fetch('/pack.bin')).arrayBuffer()));
  say(Host.Boot()); await new Promise(r => setTimeout(r, 50));
  say(Host.Run(q.get('room') ?? 'SU_A22', q.get('creatures') ?? '', +(q.get('warmup') ?? 400), +(q.get('frames') ?? 400), q.get('draw') !== '0'));
  say('DONE');
} catch (e) { say('ERROR ' + (e.stack ?? e)); say('DONE'); }
if (q.get('post')) await fetch('/result', { method: 'POST', body: out.textContent });
