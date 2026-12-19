// Draws the game's sprite batches with WebGL2, using the game's own shaders. Those are read from the player's
// files and translated by shaderlab.js and hlsl.js. Each batch names the shader it wants.
import { parseShader, translatePass } from './shaderlab.js';

export const WIDTH = 1366, HEIGHT = 768;
// Worth having ready before the first picture. Everything else is built when it is first needed.
const FIRST = ['Futile/Basic', 'Futile/LevelColor', 'Futile/EdgeFade', 'Futile/MenuText', 'Futile/RippleMaskedBasic', 'Futile/SceneBlur', 'Futile/SceneLighten', 'Futile/SceneMultiply', 'Futile/SceneOverlay', 'Futile/SceneSoftLight',
  'Futile/SceneBlurLightEdges', 'Futile/FlatLight', 'Futile/HoldButtonCircle', 'Futile/VectorCircle', 'Futile/VectorCircleFadable', 'Futile/LightSource', 'Futile/Fog', 'Futile/DeepWater', 'Futile/WaterSurface', 'Futile/LightBloom', 'Futile/SkyBloom'];
// The picture makes no sense without these, so drawing waits for them.
const VITAL = new Set(['Futile/Basic', 'Futile/LevelColor', 'Futile/EdgeFade', 'Futile/RippleMaskedBasic']);

export class Renderer {
  // sources: [path, () => text] for every shader file the player has
  constructor(canvas, sources, scale = 1) {
    this.canvas = canvas;
    const gl = this.gl = canvas.getContext('webgl2', { alpha: false, antialias: false });
    if (!gl) throw new Error('This browser does not support WebGL2.');
    this.parallel = gl.getExtension('KHR_parallel_shader_compile');
    this.textures = new Map(); this.globals = new Map(); this.globalTextures = new Map(); this.keywords = new Set(); this.version = 1; this.grabs = new Map(); this.time = 0;
    this.files = new Map(); this.byName = new Map(); this.shaders = new Map(); this.warned = new Set();
    for (const [path, read] of sources) {
      const key = path.toLowerCase().replace(/^.*?shaders\//, ''); this.files.set(key, read);
      if (key.endsWith('.shader')) { const name = /^\s*Shader\s+"([^"]+)"/m.exec(read())?.[1]; if (name && !(this.byName.has(name) && / - copy/.test(key))) this.byName.set(name, read); }
    }
    this.buffers = [0, 1, 2].map(() => gl.createBuffer()); this.index = gl.createBuffer();
    this.vao = gl.createVertexArray(); gl.bindVertexArray(this.vao);
    [[3, 0], [2, 1], [4, 2]].forEach(([n, i]) => { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[i]); gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, n, gl.FLOAT, false, 0, 0); });
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, this.index);
    this.fbo = gl.createFramebuffer(); this.resize(scale);
    const flat = (...c) => { const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(c)); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST); return { gl: t, w: 1, h: 1 }; };
    this.plain = { white: flat(255, 255, 255, 255), black: flat(0, 0, 0, 0), gray: flat(128, 128, 128, 128), grey: flat(128, 128, 128, 128), bump: flat(128, 128, 255, 255) };
    for (const n of FIRST) this.shader(n, []);
  }
  // The game always lays things out for 1366 by 768. A smaller picture has fewer pixels to work out.
  resize(scale) {
    const gl = this.gl, w = this.w = Math.round(WIDTH * scale), h = this.h = Math.round(HEIGHT * scale); this.canvas.width = w; this.canvas.height = h;
    if (this.target) gl.deleteTexture(this.target); for (const g of this.grabs.values()) gl.deleteTexture(g.gl); this.grabs.clear();
    this.target = this.blank(w, h); gl.bindFramebuffer(gl.FRAMEBUFFER, this.fbo); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, this.target, 0);
  }
  blank(w, h) {
    const gl = this.gl, t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t); gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, w, h);
    for (const [k, v] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, k, v);
    return t;
  }
  warn(name, e) { if (this.warned.has(name)) return; this.warned.add(name); console.warn(`shader ${name}: ${e.message ?? e}`); }

  // ---- Shaders
  include(file) { const f = file.toLowerCase().replace(/\\/g, '/').replace(/^(\.\.?\/)+/, ''); const k = this.files.has(f) ? f : [...this.files.keys()].find(x => x.endsWith('/' + f)); return k ? this.files.get(k)() : null; }
  source(name) {
    if (!this.shaders.has(name)) {
      let s = null; const read = this.byName.get(name);
      try { if (read) s = parseShader(read()); else this.warn(name, 'not in the game folder'); } catch (e) { this.warn(name, e); }
      if (s) { s.builds = new Map(); s.known = new Set([...read().matchAll(/multi_compile\w*\s+([^\n]*)/g)].flatMap(m => m[1].trim().split(/\s+/)).concat('RIPPLE', 'ripple_other_side', 'ripple_other_side_alt', 'ripple_both_sides', 'ripple_clip_distortion')); }
      this.shaders.set(name, s);
    }
    return this.shaders.get(name);
  }
  // A shader with a certain set of keywords, as a list of things to do.
  shader(name, own) {
    const s = this.source(name); if (!s) return null;
    const on = [...new Set([...own, ...this.keywords])].filter(k => s.known.has(k)).sort(), key = on.join(' ');
    if (!s.builds.has(key)) {
      const steps = [];
      for (const x of s.steps) {
        if (x.grab) { steps.push(x); continue; }
        if (x.use) { const [, shader, pass] = /^(.*)\/([^/]+)$/.exec(x.use) ?? [], other = this.source(shader)?.steps.find(y => y.name?.toUpperCase() === pass.toUpperCase()); if (other) steps.push(this.build(name, { ...other }, on)); continue; }
        steps.push(this.build(name, x, on));
      }
      s.builds.set(key, steps.filter(Boolean));
    }
    return s.builds.get(key);
  }
  build(name, pass, keywords) {
    const gl = this.gl;
    try {
      const code = translatePass(pass.program, keywords, f => this.include(f)), program = gl.createProgram(), parts = [];
      for (const [type, src] of [[gl.VERTEX_SHADER, code.vertex], [gl.FRAGMENT_SHADER, code.fragment]]) { const o = gl.createShader(type); gl.shaderSource(o, src); gl.compileShader(o); gl.attachShader(program, o); parts.push(o); }
      gl.linkProgram(program);
      return { name, program, parts, list: code.uniforms, blend: pass.blend, op: pass.op, mask: pass.mask, defaults: this.source(name).defaults, ready: false, version: 0 };
    } catch (e) { this.warn(name, e); return null; }
  }
  // Compiling runs beside drawing where the browser allows it. Until a shader is ready, its sprites are left out.
  usable(s) {
    if (s.ready) return true; if (s.broken) return false; const gl = this.gl;
    if (this.parallel && !VITAL.has(s.name) && !gl.getProgramParameter(s.program, this.parallel.COMPLETION_STATUS_KHR)) return false;
    if (!gl.getProgramParameter(s.program, gl.LINK_STATUS)) { s.broken = true; this.warn(s.name, s.parts.map(o => gl.getShaderInfoLog(o)).join(' ').slice(0, 300) || gl.getProgramInfoLog(s.program)); return false; }
    gl.useProgram(s.program); let unit = 0; s.samplers = []; s.values = [];
    for (const u of s.list) {
      const at = gl.getUniformLocation(s.program, u.glsl); if (!at) continue;
      if (u.type.k === 'sampler') { gl.uniform1i(at, unit); s.samplers.push({ name: u.name, unit: unit++ }); } else s.values.push({ ...u, at, of: /^(.*)_(TexelSize|ST)$/.exec(u.name) });
    }
    s.parts.forEach(o => gl.deleteShader(o)); s.parts = null; return s.ready = true;
  }
  set(u, v) {
    const gl = this.gl, t = u.type, a = t.k === 'array' ? t.of : t;
    if (t.k === 'array') { const n = Math.min(v.length, t.len * a.n); gl[`uniform${a.n}fv`](u.at, v.length === t.len * a.n ? v : Float32Array.from({ length: n }, (_, i) => v[Math.floor(i / a.n) * 4 + i % a.n] ?? 0)); return; }
    if (a.k === 'f') gl[`uniform${a.n}fv`](u.at, a.n === 1 ? [v[0]] : Array.from(v).concat(0, 0, 0).slice(0, a.n)); else if (a.k === 'i' || a.k === 'b') gl[`uniform${a.n}iv`](u.at, Array.from(v).concat(0, 0, 0).slice(0, a.n).map(Math.trunc)); else if (a.k === 'u') gl[`uniform${a.n}uiv`](u.at, Array.from(v).slice(0, a.n).map(x => x >>> 0));
  }
  builtin(name) {
    const t = this.time;
    switch (name) {
      case '_Time': return [t / 20, t, t * 2, t * 3]; case '_SinTime': return [8, 4, 2, 1].map(d => Math.sin(t / d)); case '_CosTime': return [8, 4, 2, 1].map(d => Math.cos(t / d)); case 'unity_DeltaTime': return [1 / 60, 60, 1 / 60, 60];
      case '_ScreenParams': return [WIDTH, HEIGHT, 1 + 1 / WIDTH, 1 + 1 / HEIGHT]; case 'rainweb_Screen': return [WIDTH, HEIGHT, 0, 0]; case '_ProjectionParams': return [1, 0.3, 1000, 0.001]; default: return null;
    }
  }
  find(s, name, main) {
    if (name === '_MainTex') return main;
    const g = this.globalTextures.get(name); if (g !== undefined) return this.textures.get(g) ?? this.plain.black; // set by the game, but to a picture this renderer does not make
    return this.grabs.get(name) ?? this.plain[s.defaults[name]?.texture || 'gray'] ?? this.plain.gray;
  }

  // ---- Called from Runner.cs
  upload(id, w, h, flags, view) { // flags: 1 = sharp pixels, 2 = repeat
    const gl = this.gl; let t = this.textures.get(id); if (!t) this.textures.set(id, t = { gl: gl.createTexture() }); t.w = w; t.h = h;
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t.gl); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, view.slice());
    const f = flags & 1 ? gl.NEAREST : gl.LINEAR, r = flags & 2 ? gl.REPEAT : gl.CLAMP_TO_EDGE;
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, f); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, f); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, r); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, r);
  }
  global(name, x, y, z, w) { this.globals.set(name, [x, y, z, w]); this.version++; }
  globalArray(name, view) { const b = view.slice(); this.globals.set(name, new Float32Array(b.buffer, b.byteOffset, b.byteLength / 4)); this.version++; }
  globalTexture(name, id) { this.globalTextures.set(name, id); }
  keyword(name, on) { if (on) this.keywords.add(name); else this.keywords.delete(name); }

  begin(seconds) {
    const gl = this.gl; this.time = seconds; this.version++; this.grabbed = new Set(); gl.bindFramebuffer(gl.FRAMEBUFFER, this.fbo); gl.viewport(0, 0, this.w, this.h);
    gl.colorMask(true, true, true, true); gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); gl.enable(gl.BLEND); gl.bindVertexArray(this.vao);
  }
  end() {
    const gl = this.gl; gl.colorMask(true, true, true, true); gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.fbo); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    gl.blitFramebuffer(0, 0, this.w, this.h, 0, 0, this.w, this.h, gl.COLOR_BUFFER_BIT, gl.NEAREST);
  }
  grab({ grab, named }) {
    if (named && this.grabbed.has(grab)) return; this.grabbed.add(grab);
    const gl = this.gl; let t = this.grabs.get(grab); if (!t) this.grabs.set(grab, t = { gl: this.blank(this.w, this.h), w: WIDTH, h: HEIGHT });
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t.gl); gl.copyTexSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 0, 0, this.w, this.h);
  }
  factor(f) {
    const gl = this.gl; return { one: gl.ONE, zero: gl.ZERO, srccolor: gl.SRC_COLOR, srcalpha: gl.SRC_ALPHA, dstcolor: gl.DST_COLOR, dstalpha: gl.DST_ALPHA, oneminussrccolor: gl.ONE_MINUS_SRC_COLOR, oneminussrcalpha: gl.ONE_MINUS_SRC_ALPHA, oneminusdstcolor: gl.ONE_MINUS_DST_COLOR, oneminusdstalpha: gl.ONE_MINUS_DST_ALPHA }[f.toLowerCase()];
  }
  layer(name, keywords, texture, xyz, uv, rgba, indices) {
    const steps = this.shader(name, keywords ? keywords.split(' ') : []); if (!steps?.length) return;
    const passes = steps.filter(s => s.program); if (!passes.every(s => this.usable(s))) return;
    const gl = this.gl, main = this.textures.get(texture) ?? this.plain.white, n = indices.length / 4;
    [xyz, uv, rgba].forEach((v, i) => { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[i]); gl.bufferData(gl.ARRAY_BUFFER, v.slice(), gl.STREAM_DRAW); });
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices.slice(), gl.STREAM_DRAW);
    for (const s of steps) {
      if (s.grab) { this.grab(s); continue; }
      gl.useProgram(s.program); const bound = new Map();
      for (const t of s.samplers) { const x = this.find(s, t.name, main); bound.set(t.name, x); gl.activeTexture(gl.TEXTURE0 + t.unit); gl.bindTexture(gl.TEXTURE_2D, x.gl); }
      const fresh = s.version !== this.version; s.version = this.version;
      for (const u of s.values) {
        if (u.of) { // sizes belong to a texture, which can differ from batch to batch
          const [, tex, kind] = u.of, x = bound.get(tex) ?? this.find(s, tex, main); this.set(u, kind === 'ST' ? [1, 1, 0, 0] : [1 / x.w, 1 / x.h, x.w, x.h]); continue;
        }
        if (fresh) this.set(u, this.builtin(u.name) ?? this.globals.get(u.name) ?? s.defaults[u.name]?.value ?? [0, 0, 0, 0]);
      }
      if (!s.blend?.length) gl.disable(gl.BLEND);
      else { gl.enable(gl.BLEND); const f = s.blend.map(x => this.factor(x)); gl.blendFuncSeparate(f[0], f[1], f[2] ?? f[0], f[3] ?? f[1]); }
      gl.blendEquation(/^min$/i.test(s.op) ? gl.MIN : /^max$/i.test(s.op) ? gl.MAX : /^revsub$/i.test(s.op) ? gl.FUNC_REVERSE_SUBTRACT : gl.FUNC_ADD);
      const m = s.mask?.toUpperCase(); gl.colorMask(!m || m.includes('R'), !m || m.includes('G'), !m || m.includes('B'), !m || m.includes('A'));
      gl.drawElements(gl.TRIANGLES, n, gl.UNSIGNED_INT, 0);
    }
  }
}
