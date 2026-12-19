// Same scenarios on desktop .NET. Usage: node desktop-run.mjs <Desktop.exe> <folder with rootREGION folders> <save folder> <repeats>
import fs from 'node:fs'; import path from 'node:path'; import { spawnSync } from 'node:child_process';
const [exe, roots, save, repeats] = process.argv.slice(2);
for (const [n, s] of Object.entries(JSON.parse(fs.readFileSync(new URL('./scenarios.json', import.meta.url))))) for (let k = 0; k < +repeats; k++) {
  const r = spawnSync(exe, [path.join(roots, 'root' + s.room.split('_')[0].toLowerCase()), save, s.room, s.creatures, s.warmup, s.frames], { encoding: 'utf8' });
  console.log(`### desktop | ${n} | run ${k + 1}\n${r.stdout}${r.stderr}`);
}
