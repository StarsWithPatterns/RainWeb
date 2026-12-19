// Plays the game's sounds with Web Audio. The game sends short text commands, one per line (see runner/Shim/Audio.cs).

const KEEP = 250e6; // bytes of unpacked sound to hold on to

export class Mixer {
  constructor(files, ctx) {
    this.ctx = ctx;
    this.out = this.ctx.createGain(); this.level = 1;
    const safety = this.ctx.createDynamicsCompressor(); safety.threshold.value = -6; safety.ratio.value = 12; // tames many sounds at once
    this.out.connect(safety).connect(this.ctx.destination);
    this.sources = new Map(); this.clips = new Map(); this.held = 0; this.waiting = new Map(); this.next = 1; this.failed = new Set(); this.clocks = new Map();
    this.worker = new Worker(new URL('./audio-worker.js', import.meta.url), { type: 'module' });
    this.worker.onmessage = ({ data: m }) => { const w = this.waiting.get(m.id); this.waiting.delete(m.id); if (m.error) w.no(new Error(m.error)); else w.yes(m); };
    this.worker.postMessage({ type: 'open', ...files });
  }
  clip(bundle, name) {
    const key = `${bundle}/${name}`; let c = this.clips.get(key);
    if (c) { this.clips.delete(key); this.clips.set(key, c); return c.ready; }
    c = { size: 0 };
    c.ready = new Promise((yes, no) => { const id = this.next++; this.waiting.set(id, { yes, no }); this.worker.postMessage({ type: 'get', id, bundle, name }); }).then(async m => {
      let b;
      if (m.ogg) b = await this.ctx.decodeAudioData(m.ogg);
      else { b = this.ctx.createBuffer(m.channels.length, Math.max(1, m.channels[0].length), m.rate); m.channels.forEach((d, i) => b.copyToChannel(d, i)); }
      c.size = b.length * b.numberOfChannels * 4; this.held += c.size; this.trim(); return b;
    });
    c.ready.catch(e => { if (!this.failed.has(key)) { this.failed.add(key); console.warn(`sound ${key}: ${e.message}`); } });
    this.clips.set(key, c); return c.ready;
  }
  trim() { for (const [k, c] of this.clips) { if (this.held <= KEEP) break; if (!c.size) continue; this.clips.delete(k); this.held -= c.size; } }

  run(text) {
    for (const line of text.split('\n')) {
      const [op, id, ...a] = line.split('\t'); if (!op) continue;
      if (op === 'play') { this.play(id, a); continue; }
      if (op === 'master') { this.level = +a[0]; this.out.gain.setTargetAtTime(this.level, this.ctx.currentTime, 0.02); continue; }
      const s = this.sources.get(id); if (!s) continue;
      if (op === 'stop') { this.end(s); this.sources.delete(id); continue; }
      const v = +a[0], t = this.ctx.currentTime;
      if (op === 'vol') { s.vol = v; s.gain?.gain.setTargetAtTime(v, t, 0.015); }
      else if (op === 'pitch') { s.pitch = v; s.node?.playbackRate.setTargetAtTime(v, t, 0.015); }
      else if (op === 'pan') { s.pan = v; s.panner?.pan.setTargetAtTime(v, t, 0.015); }
      else if (op === 'loop') { s.loop = v === 1; if (s.node) s.node.loop = s.loop; }
      else if (op === 'cut') { s.cut = v; if (s.node && !s.filter && v < 20000) this.filter(s); s.filter?.frequency.setTargetAtTime(Math.min(v, 22000), t, 0.02); }
    }
  }
  async play(id, [bundle, name, loop, vol, pitch, pan, at, cut, sync]) {
    const old = this.sources.get(id); if (old) this.end(old);
    const s = { loop: loop === '1', vol: +vol, pitch: +pitch, pan: +pan, cut: +cut, asked: performance.now() }; this.sources.set(id, s);
    // Sounds with the same sync name run on one clock: where each has to be follows from when the first one was asked for.
    if (sync && !this.clocks.has(sync)) { if (this.clocks.size > 20) this.clocks.clear(); this.clocks.set(sync, this.ctx.currentTime - +at); }
    const clock = sync ? this.clocks.get(sync) : null;
    let b; try { b = await this.clip(bundle, name); } catch { return; }
    if (s.ended) return;
    // Music keeps its place in time if it took a while to unpack. Short sounds just start late, or not at all when much too late.
    const late = (performance.now() - s.asked) / 1000 * s.pitch; let offset = +at;
    if (b.duration > 10) offset += late; else if (!s.loop && late > 1) { this.sources.delete(id); return; }
    if (s.loop) offset %= b.duration; else if (offset >= b.duration) return;
    const c = this.ctx; s.node = c.createBufferSource(); s.node.buffer = b; s.node.loop = s.loop; s.node.playbackRate.value = s.pitch;
    s.gain = c.createGain(); s.gain.gain.value = s.vol; s.panner = c.createStereoPanner(); s.panner.pan.value = s.pan;
    s.node.connect(s.gain).connect(s.panner).connect(this.out); if (s.cut < 20000) this.filter(s);
    s.node.onended = () => { if (this.sources.get(id) === s && !s.node.loop) this.sources.delete(id); this.drop(s); };
    if (clock !== null) { const when = c.currentTime + 0.03; s.node.start(when, (when - clock) % b.duration); } else s.node.start(0, offset); this.started = (this.started ?? 0) + 1;
  }
  filter(s) { s.filter = this.ctx.createBiquadFilter(); s.filter.type = 'lowpass'; s.filter.frequency.value = s.cut; s.node.disconnect(); s.node.connect(s.filter).connect(s.gain); }
  drop(s) { for (const n of [s.node, s.filter, s.gain, s.panner]) n?.disconnect(); }
  end(s) {
    s.ended = true; if (!s.node) return;
    const t = this.ctx.currentTime; s.gain.gain.cancelScheduledValues(t); s.gain.gain.setTargetAtTime(0, t, 0.008); // no click
    try { s.node.stop(t + 0.05); } catch { /* already over */ }
  }
  pause() { this.ctx.suspend(); }
  resume() { this.ctx.resume(); }
  close() { this.worker.terminate(); this.ctx.close(); }
}
