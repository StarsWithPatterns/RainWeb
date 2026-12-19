// Draws the game's sprite batches with WebGL2. The game's own shaders are not used: each batch names the
// shader it wants, and KINDS maps that name to one of a few simple stand-ins. Unlisted names draw as plain sprites.

export const WIDTH = 1366, HEIGHT = 768;

const KINDS = {
  LevelColor: 'level',
  Background: 'behind',
  FlatLight: 'glow', FlatLightBehindTerrain: 'glow', FlatLightBothSides: 'glow', FlatLightRippleSide: 'glow',
  LightSource: 'light', LightSourceBothSides: 'light', LightSourceRippleSide: 'light',
  VectorCircle: 'ring', VectorCircleBothSides: 'ring', VectorCircleRippleSide: 'ring', VectorCircleFadable: 'ringFade',
  ColoredSprite: 'coded', ColoredSprite2: 'coded', ColoredSprite3: 'coded',
  BasicAdditive: 'add', Additive: 'add',
  DeepWater: 'water', WaterSurface: 'water', WaterFall: 'fall',
};
// Screen effects that need a copy of the finished picture, or lighting this renderer does not have.
const SKIP = new Set(['EdgeFade', 'Decal', 'Fog', 'LightBloom', 'SkyBloom', 'LightAndSkyBloom', 'WaterLight', 'UnderWaterLight', 'DeathRain', 'BulletRain', 'HeatDistortion',
  'LevelHeat', 'LevelMelt', 'LevelMelt2', 'ShockWave', 'Adrenaline', 'AdrenalineBothSides', 'DustWave', 'SpecificDepth', 'LocalBlur', 'Dust', 'GravityDisruptor', 'Rainbow', 'CustomDepth', 'CustomDepthBothSides']);

// Distant scenery keeps data in its images instead of colours, so it would show up as bright red and green.
const SKIP_GROUPS = /^(Cloud|DistantBkg|Background[A-Z]|AncientUrban|SkyWhale|Lightning|DeathFall|LightBeam)/;
const skipped = name => SKIP.has(name) || SKIP_GROUPS.test(name);

const VERT = `#version 300 es
layout(location=0) in vec3 p; layout(location=1) in vec2 t; layout(location=2) in vec4 c;
uniform vec2 size; out vec2 uv; out vec4 col;
void main(){ uv = t; col = c; gl_Position = vec4(p.xy / size * 2.0 - 1.0, 0.0, 1.0); }`;

const FRAG = {
  plain: 'void main(){ o = texture(tex, uv) * col; }',
  behind: 'void main(){ vec4 c = texture(tex, uv) * col; o = vec4(c.rgb * c.a, c.a); }',
  sky: 'void main(){ o = vec4(pal(vec2(0, 0)), 1.0); }',
  add: 'void main(){ o = texture(tex, uv) * col; }',
  water: 'void main(){ o = vec4(mix(pal(vec2(4, 0)), vec3(.1, .25, .35), .5), .45); }',
  // Doors, gates and similar: red, green and blue stand for light, middle and shadow in the room's own colours.
  coded: 'void main(){ vec4 c = texture(tex, uv); float shade = c.r > max(c.g, c.b) ? 0.0 : c.g > c.b ? 1.0 : 2.0; o = vec4(pal(vec2(4.0, 5.0 + shade)), step(.5, c.a) * step(.01, c.r + c.g + c.b)); }',
  // Waterfalls keep flow data in their vertex colours, so those are not shown.
  fall: 'void main(){ float s = fract(sin(floor(uv.x * 24.0) * 91.7) * 437.5); o = vec4(mix(pal(vec2(4, 0)), vec3(.7, .85, .9), .6), .2 + .25 * s); }',
  // Circles are drawn from a square: alpha is how thick the line is. The fading kind keeps its strength in blue and a colour number in red.
  ring: 'void main(){ float d = length(uv - .5) * 2.0, w = fwidth(d); o = vec4(col.rgb, smoothstep(1.0 - col.a - w, 1.0 - col.a, d) * (1.0 - smoothstep(1.0 - w, 1.0, d)) * step(.001, col.a)); }',
  ringFade: 'void main(){ float d = length(uv - .5) * 2.0, w = fwidth(d); float k = floor(col.r * 255.0 + .5); vec3 c = k == 1.0 ? vec3(1, 0, 0) : k == 2.0 ? vec3(.3, .6, 1) : vec3(1); o = vec4(c, col.b * smoothstep(1.0 - col.a - w, 1.0 - col.a, d) * (1.0 - smoothstep(1.0 - w, 1.0, d)) * step(.001, col.a)); }',
  glow: 'void main(){ float d = length(uv - .5) * 2.0; o = vec4(col.rgb, col.a * pow(clamp(1.0 - d, 0.0, 1.0), 2.0)); }',
  light: 'void main(){ float d = length(uv - .5) * 2.0; o = vec4(col.rgb, col.a * .35 * pow(clamp(1.0 - d, 0.0, 1.0), 2.0)); }',
  // Level images hold data, not colours. Red is light and depth, green and blue mark tinted areas.
  // "front" picks the layers in front of creatures (depth 0 to 5) or the ones behind them.
  level: `uniform bool front;
    void main(){
      ivec2 sz = textureSize(tex, 0); vec4 s = floor(texelFetch(tex, clamp(ivec2(uv * vec2(sz)), ivec2(0), sz - 1), 0) * 255.0 + .5);
      bool sky = (s.r == 255.0 && s.g == 255.0 && s.b == 255.0) || s.r == 0.0;
      float red = s.r; bool sun = red > 90.0; if (sun) red -= 90.0;
      float depth = mod(red - 1.0, 30.0), shade = clamp(floor((red - 1.0) / 30.0), 0.0, 2.0);
      if (sky || front != (depth < 6.0)) discard; // sky is filled in last, behind everything
      vec3 c = pal(vec2(depth, (sun ? 2.0 : 5.0) + shade));
      float g = mod(s.g, 16.0);
      if (g >= 1.0 && g <= 2.0 && s.b > 0.0) c = mix(c, pal(vec2(29.0 + g, sun ? 2.0 : 5.0)), s.b / 255.0);
      o = vec4(mix(c, pal(vec2(1, 0)), depth / 30.0 * fog), 1.0);
    }`,
};
const HEAD = `#version 300 es
precision highp float; precision highp int;
in vec2 uv; in vec4 col; out vec4 o; uniform sampler2D tex, palette; uniform float fog;
// Palette rows are counted from the top of the image, as in the game's palette files.
vec3 pal(vec2 at){ ivec2 sz = textureSize(palette, 0); return texelFetch(palette, ivec2(clamp(int(at.x), 0, sz.x - 1), clamp(sz.y - 1 - int(at.y), 0, sz.y - 1)), 0).rgb; }
`;

export class Renderer {
  constructor(canvas) {
    canvas.width = WIDTH; canvas.height = HEIGHT;
    const gl = this.gl = canvas.getContext('webgl2', { alpha: false, antialias: false });
    if (!gl) throw new Error('This browser does not support WebGL2.');
    this.textures = new Map(); this.programs = {}; this.paletteId = 0; this.seen = new Set();
    for (const k of Object.keys(FRAG)) this.programs[k] = this.link(VERT, HEAD + FRAG[k]);
    this.buffers = [0, 1, 2].map(() => gl.createBuffer()); this.index = gl.createBuffer();
    this.vao = gl.createVertexArray(); gl.bindVertexArray(this.vao);
    [[3, 0], [2, 1], [4, 2]].forEach(([n, i]) => { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[i]); gl.enableVertexAttribArray(i); gl.vertexAttribPointer(i, n, gl.FLOAT, false, 0, 0); });
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, this.index);
    // Draw into a texture first, because its alpha records which parts are covered. The level uses that to
    // put its far layers behind creatures, and distant backgrounds and the sky go behind everything.
    this.target = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, this.target);
    gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, WIDTH, HEIGHT);
    this.fbo = gl.createFramebuffer(); gl.bindFramebuffer(gl.FRAMEBUFFER, this.fbo);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, this.target, 0);
    this.white = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, this.white);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([0, 0, 0, 0]));
  }
  link(v, f) {
    const gl = this.gl, p = gl.createProgram();
    for (const [type, src] of [[gl.VERTEX_SHADER, v], [gl.FRAGMENT_SHADER, f]]) {
      const s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s);
      if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
      gl.attachShader(p, s);
    }
    gl.linkProgram(p);
    const u = Object.fromEntries(['size', 'tex', 'palette', 'fog', 'front'].map(n => [n, gl.getUniformLocation(p, n)]));
    gl.useProgram(p); gl.uniform2f(u.size, WIDTH, HEIGHT); gl.uniform1i(u.tex, 0); gl.uniform1i(u.palette, 1); gl.uniform1f(u.fog, 0.35);
    return { p, u };
  }
  begin() {
    const gl = this.gl; gl.bindFramebuffer(gl.FRAMEBUFFER, this.fbo); gl.viewport(0, 0, WIDTH, HEIGHT);
    gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT); gl.enable(gl.BLEND); gl.bindVertexArray(this.vao);
  }
  end() {
    const gl = this.gl;
    // Whatever nothing has covered is sky.
    const full = new Float32Array([0, 0, 0, WIDTH * 2, 0, 0, 0, HEIGHT * 2, 0]);
    gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[0]); gl.bufferData(gl.ARRAY_BUFFER, full, gl.STREAM_DRAW);
    for (const b of [1, 2]) { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[b]); gl.bufferData(gl.ARRAY_BUFFER, 48, gl.STREAM_DRAW); }
    gl.useProgram(this.programs.sky.p); gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, this.textures.get(this.paletteId) ?? this.white);
    gl.blendFunc(gl.ONE_MINUS_DST_ALPHA, gl.ONE); gl.drawArrays(gl.TRIANGLES, 0, 3);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, this.fbo); gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    gl.blitFramebuffer(0, 0, WIDTH, HEIGHT, 0, 0, WIDTH, HEIGHT, gl.COLOR_BUFFER_BIT, gl.NEAREST);
  }
  // Called from Runner.cs. flags: 1 = sharp pixels, 2 = repeat.
  upload(id, w, h, flags, view) {
    const gl = this.gl; let t = this.textures.get(id);
    if (!t) this.textures.set(id, t = gl.createTexture());
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, view.slice());
    const f = flags & 1 ? gl.NEAREST : gl.LINEAR, r = flags & 2 ? gl.REPEAT : gl.CLAMP_TO_EDGE;
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, f); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, f);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, r); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, r);
  }
  palette(id) { this.paletteId = id; }
  layer(name, texture, xyz, uv, rgba, indices) {
    if (!this.seen.has(name)) { this.seen.add(name); console.debug(`shader ${name}: ${skipped(name) ? 'not drawn' : KINDS[name] ?? 'plain'}`); }
    if (skipped(name)) return;
    const gl = this.gl, kind = KINDS[name] ?? 'plain', { p, u } = this.programs[kind];
    [xyz, uv, rgba].forEach((v, i) => { gl.bindBuffer(gl.ARRAY_BUFFER, this.buffers[i]); gl.bufferData(gl.ARRAY_BUFFER, v.slice(), gl.STREAM_DRAW); });
    gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices.slice(), gl.STREAM_DRAW);
    const n = indices.length / 4;
    gl.useProgram(p);
    gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, this.textures.get(this.paletteId) ?? this.white);
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, this.textures.get(texture) ?? this.white);
    if (kind === 'level') {
      gl.uniform1i(u.front, 1); gl.blendFunc(gl.ONE, gl.ZERO); gl.drawElements(gl.TRIANGLES, n, gl.UNSIGNED_INT, 0);
      gl.uniform1i(u.front, 0); gl.blendFunc(gl.ONE_MINUS_DST_ALPHA, gl.ONE); gl.drawElements(gl.TRIANGLES, n, gl.UNSIGNED_INT, 0);
      return;
    }
    if (kind === 'behind') gl.blendFunc(gl.ONE_MINUS_DST_ALPHA, gl.ONE);
    else if (kind === 'add' || kind === 'glow' || kind === 'light') gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE, gl.ZERO, gl.ONE);
    else gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.drawElements(gl.TRIANGLES, n, gl.UNSIGNED_INT, 0);
  }
}
