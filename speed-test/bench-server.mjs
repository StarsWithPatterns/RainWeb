// Runs one browser build through a list of scenarios in a real browser and collects the numbers.
// Usage: node bench-server.mjs <label> <wwwroot> <folder with pack-REGION.bin files> <browser.exe> <profile dir> <repeats> [runtime options]
import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path'; import { spawn, spawnSync } from 'node:child_process';
const [label, root, packs, exe, profile, repeats, opt = ''] = process.argv.slice(2);
const scenarios = JSON.parse(fs.readFileSync(new URL('./scenarios.json', import.meta.url)));
const types = { '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json' };
let done, pack;
// Close the whole browser. Helper processes can outlive the one we started, and leftovers skew later runs,
// so on Windows stop everything that was started with this run's own profile folder, then check.
function close(dir, child) {
  if (process.platform !== 'win32') { child.kill(); return; }
  const ps = `$d = '${path.basename(dir)}'; foreach ($n in 1..20) { $p = @(Get-CimInstance Win32_Process | Where-Object { $_.Name -in 'msedge.exe','chrome.exe','firefox.exe' -and $_.CommandLine -like "*$d*" }); if (!$p.Count) { exit 0 }; $p | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Milliseconds 300 }; exit 1`;
  if (spawnSync('powershell.exe', ['-NoProfile', '-Command', ps]).status !== 0) { console.log('LEFTOVER browser processes'); process.exit(1); }
  try { fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); } catch (e) { console.log('could not delete ' + dir); }
}
const srv = http.createServer((q, r) => {
  const p = decodeURIComponent(new URL(q.url, 'http://x').pathname);
  if (p === '/result') { let b = ''; q.on('data', d => b += d).on('end', () => { r.end(); done(b); }); return; }
  const f = p === '/pack.bin' ? pack : path.join(root, p === '/' ? 'index.html' : p);
  if (p !== '/pack.bin' && path.relative(root, f).startsWith('..')) { r.writeHead(403).end(); return; }
  fs.stat(f, (e, s) => { if (e || !s.isFile()) { r.writeHead(404).end(); return; } r.writeHead(200, { 'content-type': types[path.extname(f)] ?? 'application/octet-stream', 'content-length': s.size }); fs.createReadStream(f).pipe(r); });
}).listen(0, '127.0.0.1', async () => {
  const base = `http://127.0.0.1:${srv.address().port}/`, ff = /firefox/i.test(exe);
  for (const [name, s] of Object.entries(scenarios)) for (let k = 0; k < +repeats; k++) {
    pack = path.join(packs, `pack-${s.room.split('_')[0].toLowerCase()}.bin`);
    const url = base + '?' + new URLSearchParams({ ...s, opt, post: 1 }); const dir = path.resolve(profile, `${label}-${name}-${k}-${process.pid}`); fs.mkdirSync(dir, { recursive: true });
    const result = new Promise(r => done = r);
    const child = spawn(exe, ff ? ['--headless', '--no-remote', '--profile', dir, url] : ['--headless=new', '--no-first-run', '--no-default-browser-check', '--disable-extensions', '--disable-background-networking', `--user-data-dir=${dir}`, url], { stdio: 'ignore' });
    const text = await Promise.race([result, new Promise(r => setTimeout(r, 420000, 'TIMEOUT'))]);
    console.log(`### ${label} | ${name} | run ${k + 1}\n${text}`);
    close(dir, child);
  }
  srv.close(); process.exit(0);
});
