// Translates HLSL, as written in Unity shaders, to GLSL ES 3.00 for WebGL2.
// The game's shaders are read from the player's own files and translated in their browser. None are included here.
// HLSL converts between types by itself and GLSL does not, so this works out the type of every expression.

export class ShaderError extends Error {}
const fail = m => { throw new ShaderError(m); };

// ---- Preprocessor ------------------------------------------------------------

export function preprocess(source, { defines = {}, include = () => null } = {}) {
  const macros = new Map(Object.entries(defines).map(([k, v]) => [k, { body: String(v) }])), keywords = [];
  const strip = s => s.replace(/\/\*[\s\S]*?\*\//g, m => m.replace(/[^\n]/g, ' ')).replace(/\/\/[^\n]*/g, '').replace(/\r/g, '').replace(/\\\n/g, ' ');
  const expand = (line, busy = []) => {
    let out = '', i = 0;
    while (i < line.length) {
      const m = /^[A-Za-z_]\w*/.exec(line.slice(i));
      if (!m) { const n = /^(\d[\w.]*|\.\d\w*)/.exec(line.slice(i)); const t = n ? n[0] : line[i]; out += t; i += t.length; continue; }
      const name = m[0]; i += name.length; const d = macros.get(name);
      if (!d || busy.includes(name)) { out += name; continue; }
      if (!d.args) { out += expand(d.body, [...busy, name]); continue; }
      const open = /^\s*\(/.exec(line.slice(i)); if (!open) { out += name; continue; }
      i += open[0].length; const args = ['']; let depth = 1;
      for (; i < line.length && depth; i++) {
        const c = line[i]; if (c === '(') depth++; else if (c === ')' && !--depth) continue;
        if (c === ',' && depth === 1) args.push(''); else args[args.length - 1] += c;
      }
      const body = d.body.replace(/\s*##\s*/g, '\u0001').replace(/[A-Za-z_]\w*/g, w => { const k = d.args.indexOf(w); return k < 0 ? w : args[k]?.trim() ?? ''; }).replace(/\u0001/g, '');
      out += expand(body, [...busy, name]);
    }
    return out;
  };
  const test = text => {
    let t = text.replace(/defined\s*\(\s*(\w+)\s*\)|defined\s+(\w+)/g, (_, a, b) => macros.has(a ?? b) ? '1' : '0');
    t = expand(t).replace(/\b[A-Za-z_]\w*(\s*\([^()]*\))?/g, '0').replace(/(\d)[uUlL]+/g, '$1').trim();
    if (!t) return false;
    if (!/^[\d\s()!<>=&|+\-*/%.]+$/.test(t)) fail(`cannot evaluate #if ${text}`);
    return condition(t);
  };
  const seen = []; const out = [];
  const run = (text, depth) => {
    if (depth > 12) fail('includes are nested too deeply');
    const stack = []; const on = () => stack.every(s => s.on);
    for (const line of strip(text).split('\n')) {
      const m = /^\s*#\s*(\w+)\s*(.*)$/.exec(line);
      if (!m) { if (on()) out.push(line); continue; }
      const [, op, rest] = m;
      if (op === 'if' || op === 'ifdef' || op === 'ifndef') {
        const v = on() && (op === 'if' ? test(rest) : macros.has(rest.trim().split(/\W/)[0]) === (op === 'ifdef'));
        stack.push({ on: v, done: v });
      } else if (op === 'elif' || op === 'else') {
        const s = stack.at(-1); if (!s) continue; s.on = false; s.on = !s.done && stack.slice(0, -1).every(x => x.on) && (op === 'else' || test(rest)); s.done ||= s.on;
      } else if (op === 'endif') stack.pop();
      else if (!on()) continue;
      else if (op === 'define') {
        const d = /^(\w+)(\(([^)]*)\))?\s*(.*)$/.exec(rest); if (d) macros.set(d[1], { args: d[2] ? d[3].split(',').map(x => x.trim()) : undefined, body: d[4].trim() });
      } else if (op === 'undef') macros.delete(rest.trim());
      else if (op === 'include') { const f = rest.replace(/["<>]/g, '').trim(), t = include(f); if (t == null) fail(`missing include ${f}`); seen.push(f); run(t, depth + 1); }
      else if (op === 'pragma') { const k = /^(multi_compile\w*|shader_feature\w*)\s+(.*)/.exec(rest); if (k) keywords.push(k[2].trim().split(/\s+/)); }
    }
  };
  run(source, 0);
  // Macros can span lines, so expand the text as a whole.
  return { text: expand(out.join('\n')), keywords, includes: seen };
}

// A tiny evaluator for #if conditions, so nothing from a file is ever run as code.
function condition(text) {
  const t = text.match(/&&|\|\||[<>=!]=|[<>!+\-*/%()]|\d+(\.\d+)?/g) ?? []; let p = 0;
  const level = [['||'], ['&&'], ['==', '!='], ['<', '>', '<=', '>='], ['+', '-'], ['*', '/', '%']];
  const unary = () => {
    const x = t[p++]; if (x === '!') return unary() ? 0 : 1; if (x === '-') return -unary(); if (x === '(') { const v = bin(0); p++; return v; } return Number(x ?? 0);
  };
  const go = { '||': (a, b) => +(!!a || !!b), '&&': (a, b) => +(!!a && !!b), '==': (a, b) => +(a === b), '!=': (a, b) => +(a !== b), '<': (a, b) => +(a < b), '>': (a, b) => +(a > b), '<=': (a, b) => +(a <= b), '>=': (a, b) => +(a >= b), '+': (a, b) => a + b, '-': (a, b) => a - b, '*': (a, b) => a * b, '/': (a, b) => Math.trunc(a / b), '%': (a, b) => a % b };
  const bin = l => { if (l === level.length) return unary(); let a = bin(l + 1); while (level[l].includes(t[p])) { const o = t[p++]; a = go[o](a, bin(l + 1)); } return a; };
  return !!bin(0);
}

// ---- Types ---------------------------------------------------------------------

const T = (k, n = 1) => ({ k, n }), F = T('f'), I = T('i'), B = T('b'), VOID = { k: 'void' };
const BASE = { float: 'f', half: 'f', fixed: 'f', double: 'f', real: 'f', min16float: 'f', min10float: 'f', int: 'i', min16int: 'i', uint: 'u', dword: 'u', bool: 'b' };
const SAMPLER = /^sampler(2D(_half|_float)?|3D|CUBE)?$/;
function typeName(w) {
  if (w === 'void') return VOID; if (SAMPLER.test(w)) return { k: 'sampler', d: w.includes('3D') ? '3D' : w.includes('CUBE') ? 'Cube' : '2D' };
  const m = /^([a-z]+(?:16|10)?[a-z]*?)([1-4])?(?:x([1-4]))?$/.exec(w); if (!m || !(m[1] in BASE)) return null;
  if (m[3]) return { k: 'm', r: +m[2], c: +m[3] };
  return T(BASE[m[1]], +(m[2] ?? 1));
}
const isNum = t => 'fiub'.includes(t.k);
const same = (a, b) => a.k === b.k && a.n === b.n && a.r === b.r && a.c === b.c && a.name === b.name;
function glsl(t) {
  switch (t.k) {
    case 'f': return t.n === 1 ? 'float' : `vec${t.n}`; case 'i': return t.n === 1 ? 'int' : `ivec${t.n}`; case 'u': return t.n === 1 ? 'uint' : `uvec${t.n}`; case 'b': return t.n === 1 ? 'bool' : `bvec${t.n}`;
    case 'm': return t.r === t.c ? `mat${t.r}` : `mat${t.r}x${t.c}`; case 'void': return 'void'; case 'struct': return t.name; case 'sampler': return `sampler${t.d}`; default: fail(`no GLSL type for ${t.k}`);
  }
}
const declare = (t, n) => t.k === 'array' ? `${glsl(t.of)} ${n}[${t.len}]` : `${glsl(t)} ${n}`;
const smooth = t => (t.k === 'array' ? t.of.k : t.k) === 'f' ? '' : 'flat ';
const id = n => (n.startsWith('_') ? 'h' + n : 'k_' + n).replace(/__+/g, '_x_'); // keeps clear of GLSL's own names
const real = s => /[.eE]/.test(s) ? s.replace(/^\./, '0.').replace(/\.$/, '.0').replace(/\.([eE])/, '.0$1') : s + '.0';

// ---- Translator ------------------------------------------------------------------

const PREC = [['||'], ['&&'], ['|'], ['^'], ['&'], ['==', '!='], ['<', '>', '<=', '>='], ['<<', '>>'], ['+', '-'], ['*', '/', '%']];

// Functions that work on each component. n: how many arguments share the widest type.
const EACH = {
  abs: 'abs', sin: 'sin', cos: 'cos', tan: 'tan', asin: 'asin', acos: 'acos', atan: 'atan', sinh: 'sinh', cosh: 'cosh', tanh: 'tanh', exp: 'exp', exp2: 'exp2', log: 'log', log2: 'log2', sqrt: 'sqrt', rsqrt: 'inversesqrt',
  floor: 'hl_floor', ceil: 'hl_ceil', round: 'round', trunc: 'hl_trunc', frac: 'fract', sign: 'sign', radians: 'radians', degrees: 'degrees', ddx: 'dFdx', ddy: 'dFdy', fwidth: 'fwidth', atan2: 'atan', min: 'min', max: 'max', step: 'step',
};

// Many phone and Chromebook chips divide a little inexactly: 30.0 / 30.0 can come out as 0.9999999. The game counts on such
// results being whole, for example to tell how deep a piece of terrain is, so anything that close to a step counts as on it.
const NEAR = '5e-7';
const STEPS = ['float', 'vec2', 'vec3', 'vec4'].map(t => `${t} hl_floor(${t} a){ return floor(a + abs(a) * ${NEAR}); } ${t} hl_ceil(${t} a){ return ceil(a - abs(a) * ${NEAR}); } ${t} hl_trunc(${t} a){ return trunc(a + a * ${NEAR}); } ` +
  `${t} hl_fmod(${t} a, ${t} b){ ${t} r = a - b * hl_trunc(a / b); return r * step(0.0, r * a); }`).join('\n');

export const HELPERS = `
${STEPS}
float hl_ss(float a, float b, float x){ float t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); } vec2 hl_ss(vec2 a, vec2 b, vec2 x){ vec2 t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }
vec3 hl_ss(vec3 a, vec3 b, vec3 x){ vec3 t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); } vec4 hl_ss(vec4 a, vec4 b, vec4 x){ vec4 t = clamp((x - a) / (b - a), 0.0, 1.0); return t * t * (3.0 - 2.0 * t); }
`;

export class Translator {
  constructor(text) {
    this.tokens = []; const re = /\s+|"[^"]*"|0[xX][\da-fA-F]+[uU]?|(?:\d+\.\d*|\.\d+|\d+)(?:[eE][+-]?\d+)?[a-zA-Z]*|[A-Za-z_]\w*|<<=|>>=|&&|\|\||[-+*/%<>=!&|^]=|<<|>>|\+\+|--|::|[^\s]/gy; let m;
    while ((m = re.exec(text))) if (m[0].trim()) this.tokens.push(m[0]);
    this.p = 0; this.structs = new Map(); this.functions = new Map(); this.globals = new Map(); this.scopes = []; this.start = []; this.order = [];
    while (this.p < this.tokens.length) this.top();
  }
  get t() { return this.tokens[this.p]; }
  at(k) { return this.tokens[this.p + k]; }
  eat(x) { if (this.t === x) { this.p++; return true; } return false; }
  need(x) { if (!this.eat(x)) fail(`expected ${x} but found ${this.tokens.slice(Math.max(0, this.p - 6), this.p + 4).join(' ')}`); }
  type(w = this.t) { return typeName(w ?? '') ?? (this.structs.has(w) ? { k: 'struct', name: id(w), of: w } : null); }

  // ---- declarations
  top() {
    if (this.eat(';')) return;
    if (this.t === '[') { while (!this.eat(']')) this.p++; return; }
    if (this.t === 'struct') return this.struct();
    if (this.t === 'cbuffer' || this.t === 'CBUFFER_START') { while (!this.eat('{')) this.p++; return; } // its contents are plain uniforms
    if (this.t === '}') { this.p++; return; }
    const mods = new Set(); while (/^(uniform|static|const|inline|extern|shared|volatile|precise|nointerpolation)$/.test(this.t)) mods.add(this.tokens[this.p++]);
    const type = this.type(); if (!type) fail(`unknown type ${this.t} near ${this.tokens.slice(this.p, this.p + 6).join(' ')}`); this.p++;
    const name = this.tokens[this.p++];
    if (this.t === '(') return this.func(type, name);
    this.p--;
    do {
      const n = this.tokens[this.p++]; let t = type; t = this.dims(t);
      if (this.eat(':')) { this.p++; if (this.eat('(')) while (!this.eat(')')) this.p++; }
      const g = { name: n, type: t, static: mods.has('static') || (mods.has('const') && !mods.has('uniform')) };
      if (this.eat('=')) { this.scopes.push(new Map()); g.init = this.initial(t); this.scopes.pop(); }
      if (!this.globals.has(n)) { this.globals.set(n, g); if (g.static) { const late = g.init && /\b(h_|k_)|\b(?!(?:vec|ivec|uvec|bvec|mat)\d|float|int|uint|bool)[a-z]\w*\(/.test(g.init); this.order.push(`${declare(t, id(n))}${g.init && !late ? ' = ' + g.init : ''};`); if (late) this.start.push(`${id(n)} = ${g.init};`); } }
    } while (this.eat(','));
    this.need(';');
  }
  dims(t) { const d = []; while (this.eat('[')) { const e = this.expr(); d.push(e.const ?? e.s); this.need(']'); } for (const len of d.reverse().map(x => typeof x === 'number' ? Math.trunc(x) : x)) t = { k: 'array', of: t, len }; return t; }
  struct() {
    this.need('struct'); const name = this.tokens[this.p++]; this.need('{'); const fields = [];
    while (!this.eat('}')) {
      while (/^(nointerpolation|centroid|linear|noperspective|uniform|const)$/.test(this.t)) this.p++;
      const type = this.type(); if (!type) fail(`unknown type ${this.t} in struct ${name}`); this.p++;
      do { const n = this.tokens[this.p++], t = this.dims(type); let sem = ''; if (this.eat(':')) sem = this.tokens[this.p++].toUpperCase(); fields.push({ name: n, type: t, sem }); } while (this.eat(','));
      this.need(';');
    }
    this.eat(';'); if (this.structs.has(name)) return;
    this.structs.set(name, fields);
    this.order.push(`struct ${id(name)} { ${fields.map(f => f.type.k === 'array' ? `${glsl(f.type.of)} ${id(f.name)}[${f.type.len}];` : `${glsl(f.type)} ${id(f.name)};`).join(' ')} };`);
  }
  func(type, name) {
    this.need('('); const params = [], scope = new Map();
    while (!this.eat(')')) {
      let dir = ''; while (/^(in|out|inout|uniform|const|nointerpolation)$/.test(this.t)) { if (this.t !== 'const' && this.t !== 'uniform') dir = this.t; this.p++; }
      if (this.t === 'void' && this.at(1) === ')') { this.p++; continue; }
      const t0 = this.type(); if (!t0) fail(`unknown type ${this.t} in ${name}()`); this.p++;
      const n = this.tokens[this.p++], t = this.dims(t0); let sem = '', init; if (this.eat(':')) sem = this.tokens[this.p++].toUpperCase(); if (this.eat('=')) init = this.expr();
      params.push({ name: n, type: t, dir, sem, init }); scope.set(n, { type: t, s: id(n) }); this.eat(',');
    }
    let sem = ''; if (this.eat(':')) sem = this.tokens[this.p++].toUpperCase();
    if (!this.functions.has(name)) this.functions.set(name, []);
    const f = { name, type, params, sem }; const list = this.functions.get(name);
    const twin = list.findIndex(o => o.params.length === params.length && o.params.every((p, i) => same(p.type, params[i].type)));
    if (twin >= 0) f.repeat = true; else list.push(f);
    if (this.eat(';')) { if (twin < 0) list.pop(); return; }
    this.scopes.push(scope); this.current = f; const body = this.block(); this.scopes.pop(); this.current = null;
    if (f.repeat) return;
    this.order.push(`${glsl(type)} ${id(name)}(${params.map(p => `${p.dir && p.dir !== 'in' ? p.dir + ' ' : ''}${p.type.k === 'array' ? `${glsl(p.type.of)} ${id(p.name)}[${p.type.len}]` : `${glsl(p.type)} ${id(p.name)}`}`).join(', ')}) ${body}`);
  }

  // ---- statements
  block() { this.need('{'); this.scopes.push(new Map()); let s = '{\n'; while (!this.eat('}')) s += this.statement(); this.scopes.pop(); return s + '}\n'; }
  nested() { if (this.t === '{') return this.block(); this.scopes.push(new Map()); const s = this.statement(); this.scopes.pop(); return `{ ${s} }\n`; }
  statement() {
    while (this.t === '[') { while (!this.eat(']')) this.p++; }
    if (this.t === '{') return this.block(); if (this.eat(';')) return '';
    if (this.eat('if')) { this.need('('); const c = this.sub(() => this.expr()); this.need(')'); let s = `if (${this.bool(c)}) ${this.nested()}`; if (this.eat('else')) s += `else ${this.nested()}`; return s; }
    if (this.eat('for')) {
      this.need('('); this.scopes.push(new Map()); const a = this.t === ';' ? (this.p++, ';') : this.isDecl() ? this.declare(true) : this.list(';') + ';';
      const c = this.t === ';' ? 'true' : this.bool(this.expr()); this.need(';'); const u = this.t === ')' ? '' : this.list(')', false); this.need(')'); const b = this.nested(); this.scopes.pop(); return `for (${a.trim()} ${c}; ${u}) ${b}`;
    }
    if (this.eat('while')) { this.need('('); const c = this.bool(this.expr()); this.need(')'); return `while (${c}) ${this.nested()}`; }
    if (this.eat('do')) { const b = this.nested(); this.need('while'); this.need('('); const c = this.bool(this.expr()); this.need(')'); this.need(';'); return `do ${b} while (${c});\n`; }
    if (this.eat('return')) { if (this.eat(';')) return 'return;\n'; const e = this.expr(); this.need(';'); return this.current.type.k === 'void' ? 'return;\n' : `return ${this.conv(e, this.current.type)};\n`; }
    if (this.eat('discard')) { this.need(';'); return 'discard;\n'; }
    if (this.eat('break')) { this.need(';'); return 'break;\n'; } if (this.eat('continue')) { this.need(';'); return 'continue;\n'; }
    if (this.isDecl()) return this.declare();
    return this.list(';') + ';\n';
  }
  list(end, take = true) { const a = [this.expr().s]; while (this.eat(',')) a.push(this.expr().s); if (take) this.need(end); return a.filter(Boolean).join(', '); }
  isDecl() { let k = 0; while (/^(const|static|uniform|precise)$/.test(this.at(k))) k++; return !!this.type(this.at(k)) && /^[A-Za-z_]\w*$/.test(this.at(k + 1) ?? ''); }
  declare(inFor = false) {
    while (/^(const|static|uniform|precise)$/.test(this.t)) this.p++;
    const type = this.type(); this.p++; const parts = [], scope = this.scopes.at(-1); let s = '';
    do {
      const n = this.tokens[this.p++], t = this.dims(type);
      if (type.k === 'sampler') { this.need('='); const e = this.expr(); scope.set(n, { type, s: e.s, alias: true, global: e.global }); continue; } // only ever another name for a texture
      const init = this.eat('=') ? this.initial(t) : null; scope.set(n, { type: t, s: id(n) });
      // HLSL compilers start variables at zero in practice, and some shaders count on it.
      const zero = isNum(t) ? (t.n === 1 ? { f: '0.0', i: '0', u: '0u', b: 'false' }[t.k] : `${glsl(t)}(${{ f: '0.0', i: '0', u: '0u', b: 'false' }[t.k]})`) : null;
      parts.push(t.k === 'array' ? `${glsl(t.of)} ${id(n)}[${t.len}]${init ? ' = ' + init : ''}` : `${glsl(t)} ${id(n)}${init ?? zero ? ' = ' + (init ?? zero) : ''}`);
    } while (this.eat(','));
    this.need(';');
    if (inFor) return (parts.length > 1 ? parts[0] + parts.slice(1).map(x => ', ' + x.slice(x.indexOf(' ') + 1)).join('') : parts[0]) + ';';
    for (const x of parts) s += x + ';\n'; return s;
  }
  initial(t) {
    if (this.t !== '{') return this.conv(this.expr(), t);
    const flat = []; const read = () => { this.need('{'); while (!this.eat('}')) { if (this.t === '{') read(); else flat.push(this.expr()); this.eat(','); } }; read();
    const build = type => {
      if (type.k === 'array') return `${glsl(type.of)}[${type.len}](${Array.from({ length: +type.len }, () => build(type.of)).join(', ')})`;
      if (type.k === 'struct') return `${type.name}(${this.structs.get(type.of).map(f => build(f.type)).join(', ')})`;
      if (type.k === 'm') return `${glsl(type)}(${Array.from({ length: type.r * type.c }, () => this.conv(flat.shift(), F)).join(', ')})`;
      if (flat[0] && isNum(flat[0].t) && flat[0].t.n === type.n) return this.conv(flat.shift(), type);
      return `${glsl(type)}(${Array.from({ length: type.n }, () => this.conv(flat.shift() ?? { s: '0', t: I, const: 0 }, T(type.k))).join(', ')})`;
    };
    return build(t);
  }

  // ---- conversions
  conv(e, t) {
    if (!t || t.k === 'void') return e.s; const a = e.t;
    if (t.k === 'struct') return a.k === 'struct' ? e.s : this.zero(t);
    if (t.k === 'array' || t.k === 'sampler') return e.s;
    if (t.k === 'm') return a.k === 'm' && a.r === t.r && a.c === t.c ? e.s : a.k === 'm' ? `${glsl(t)}(${e.s})` : `${glsl(t)}(${Array(t.r * t.c).fill(this.conv(e, F)).join(', ')})`;
    if (!isNum(a)) fail(`cannot turn ${a.k} into ${glsl(t)}: ${e.s.slice(0, 60)}`);
    if (same(a, t)) return e.s;
    if (e.const !== undefined && t.n === 1) return t.k === 'f' ? real(String(e.const)) : t.k === 'b' ? String(!!e.const) : t.k === 'u' ? `${Math.trunc(e.const) >>> 0}u` : String(Math.trunc(e.const));
    if (a.n === 1 && t.n > 1) return `${glsl(t)}(${this.conv(e, T(t.k))})`;
    if (a.n < t.n) return `${glsl(t)}(${this.conv(e, T(t.k, a.n))}${`, ${this.conv({ s: '0', t: I, const: 0 }, T(t.k))}`.repeat(t.n - a.n)})`;
    const s = a.n > t.n ? `${this.wrap(e.s)}.${'xyzw'.slice(0, t.n)}` : e.s;
    return a.k === t.k ? s : a.k === 'f' && (t.k === 'i' || t.k === 'u') ? `${glsl(t)}(hl_trunc(${s}))` : `${glsl(t)}(${s})`;
  }
  zero(t) { return t.k === 'struct' ? `${t.name}(${this.structs.get(t.of).map(f => this.zero(f.type)).join(', ')})` : t.k === 'array' ? `${glsl(t.of)}[${t.len}](${Array(+t.len).fill(this.zero(t.of)).join(', ')})` : t.k === 'm' ? `${glsl(t)}(0.0)` : this.conv({ s: '0', t: I, const: 0 }, t); }
  wrap(s) { return /^[\w.]+$/.test(s) && !/^\d/.test(s) || /^\w+\([^()]*\)$/.test(s) ? s : `(${s})`; }
  bool(e) { return e.t.k === 'b' && e.t.n === 1 ? e.s : e.t.n > 1 ? this.bool({ s: `${this.wrap(e.s)}.x`, t: T(e.t.k) }) : e.t.k === 'f' ? `(${e.s} != 0.0)` : e.t.k === 'u' ? `(${e.s} != 0u)` : e.const !== undefined ? String(!!e.const) : `(${e.s} != 0)`; }
  wide(...es) { // the type several arguments agree on
    const ts = es.map(e => e.t), n = ts.some(t => t.n > 1) ? Math.min(...ts.filter(t => t.n > 1).map(t => t.n)) : 1;
    return T(ts.some(t => t.k === 'f') ? 'f' : ts.some(t => t.k === 'u') ? 'u' : 'i', n);
  }

  // ---- expressions: each returns { s: GLSL text, t: type, const: number when known }
  expr() { return this.assign(); }
  assign() {
    const a = this.ternary(), op = this.t;
    if (!/^([-+*/%&|^]|<<|>>)?=$/.test(op ?? '')) return a;
    this.p++; const b = this.assign();
    if (a.t.k !== 'sampler' && a.global && this.globals.has(a.global)) this.globals.get(a.global).written = true;
    if (a.t.k === 'sampler') { for (const s of [...this.scopes].reverse()) if (s.has(a.name)) { s.set(a.name, { ...s.get(a.name), s: b.s, global: b.global }); break; } return { s: '', t: VOID }; }
    const v = op === '=' ? b : this.binary(op.slice(0, -1), a, b);
    const s = `${a.s} = ${this.conv(v, a.t)}`; return { s: this.depth ? `(${s})` : s, t: a.t, set: true };
  }
  ternary() {
    const c = this.bin(0); if (!this.eat('?')) return c;
    const a = this.sub(() => this.assign()); this.need(':'); const b = this.sub(() => this.assign());
    if (!isNum(a.t)) return { s: `(${this.bool(c)} ? ${a.s} : ${b.s})`, t: a.t };
    let t = a.t.k === 'b' && b.t.k === 'b' ? T('b', Math.max(a.t.n, b.t.n)) : this.wide(a, b);
    if (c.t.n > 1) { t = T(t.k === 'f' ? 'f' : 'f', c.t.n); return { s: `mix(${this.conv(b, t)}, ${this.conv(a, t)}, ${this.conv(c, T('b', c.t.n))})`, t }; }
    return { s: `(${this.bool(c)} ? ${this.conv(a, t)} : ${this.conv(b, t)})`, t };
  }
  sub(f) { this.depth = (this.depth ?? 0) + 1; try { return f(); } finally { this.depth--; } }
  bin(l) {
    if (l === PREC.length) return this.unary();
    let a = this.bin(l + 1); while (PREC[l].includes(this.t)) { const op = this.tokens[this.p++]; a = this.binary(op, a, this.bin(l + 1)); } return a;
  }
  binary(op, a, b) {
    if (op === '&&' || op === '||') return { s: `(${this.bool(a)} ${op} ${this.bool(b)})`, t: B };
    if (a.t.k === 'm' || b.t.k === 'm') {
      const t = a.t.k === 'm' ? a.t : b.t; if (op === '*' && a.t.k === 'm' && b.t.k === 'm') return { s: `matrixCompMult(${a.s}, ${b.s})`, t };
      return { s: `(${a.t.k === 'm' ? a.s : this.conv(a, F)} ${op} ${b.t.k === 'm' ? b.s : this.conv(b, F)})`, t };
    }
    if (!isNum(a.t) || !isNum(b.t)) fail(`cannot use ${op} on ${a.s.slice(0, 40)} and ${b.s.slice(0, 40)}`);
    const t = this.wide(a, b);
    if (/^([<>]=?|[=!]=)$/.test(op)) {
      const x = this.conv(a, t), y = this.conv(b, t); if (t.n === 1) return { s: `(${x} ${op} ${y})`, t: B };
      return { s: `${{ '<': 'lessThan', '>': 'greaterThan', '<=': 'lessThanEqual', '>=': 'greaterThanEqual', '==': 'equal', '!=': 'notEqual' }[op]}(${x}, ${y})`, t: T('b', t.n) };
    }
    if (a.const !== undefined && b.const !== undefined && t.k === 'i' && '+-*'.includes(op)) { const v = op === '+' ? a.const + b.const : op === '-' ? a.const - b.const : a.const * b.const; return { s: String(v), t: I, const: v }; }
    if (op === '%' && t.k === 'f') return { s: `hl_fmod(${this.conv(a, t)}, ${this.conv(b, t)})`, t };
    if ('&|^<<>>'.includes(op) && t.k === 'f') { const i = T('i', t.n); return { s: `(${this.conv(a, i)} ${op} ${this.conv(b, i)})`, t: i }; }
    // A lone number next to a vector is fine in GLSL, as long as both are float.
    const side = e => e.t.n === 1 && t.n > 1 ? this.conv(e, T(t.k)) : this.conv(e, t);
    // Dividing by 2, 4, 8 and so on is exact on every chip when it is written as a multiplication. Palettes are read this way.
    if (op === '/' && t.k === 'f' && b.const > 0 && Number.isInteger(Math.log2(b.const))) return { s: `(${side(a)} * ${real(String(1 / b.const))})`, t };
    return { s: `(${side(a)} ${op} ${side(b)})`, t };
  }
  unary() {
    const op = this.t;
    if (op === '-' || op === '+') { this.p++; const e = this.unary(); if (op === '+') return e; if (e.const !== undefined) return { s: e.t.k === 'f' ? `(-${real(String(e.const))})` : `(-${e.const})`, t: e.t, const: -e.const }; const t = e.t.k === 'b' ? T('i', e.t.n) : e.t; return { s: `(-${this.conv(e, t)})`, t }; }
    if (op === '!') { this.p++; const e = this.unary(); return e.t.n > 1 ? { s: `not(${this.conv(e, T('b', e.t.n))})`, t: T('b', e.t.n) } : { s: `(!${this.bool(e)})`, t: B }; }
    if (op === '~') { this.p++; const e = this.unary(); return { s: `(~${e.s})`, t: e.t }; }
    if (op === '++' || op === '--') { this.p++; const e = this.unary(); return { s: `${op}${e.s}`, t: e.t }; }
    if (op === '(' && this.type(this.at(1)) && this.at(2) === ')') { this.p++; const t = this.type(); this.p += 2; const e = this.unary(); return { s: this.conv(e, t), t }; }
    return this.postfix();
  }
  postfix() {
    let e = this.primary();
    for (;;) {
      if (this.eat('.')) {
        const n = this.tokens[this.p++];
        if (e.t.k === 'struct') { const f = this.structs.get(e.t.of).find(f => f.name === n); if (!f) fail(`no field ${n}`); e = { s: `${e.s}.${id(n)}`, t: f.type }; continue; }
        if (e.t.k === 'm') { // _m00 or _11, one or more
          const parts = [...n.matchAll(/_m(\d)(\d)|_(\d)(\d)/g)].map(m => m[1] !== undefined ? [+m[1], +m[2]] : [m[3] - 1, m[4] - 1]); const s = parts.map(([r, c]) => `${this.wrap(e.s)}[${r}][${c}]`); e = { s: s.length === 1 ? s[0] : `vec${s.length}(${s.join(', ')})`, t: T('f', s.length) }; continue;
        }
        if (!/^([xyzw]{1,4}|[rgba]{1,4})$/.test(n) || !isNum(e.t)) fail(`cannot read .${n} of ${e.s.slice(0, 60)}`);
        if (e.t.n === 1) { if (n.length > 1) e = { s: `${glsl(T(e.t.k, n.length))}(${this.conv(e, T(e.t.k))})`, t: T(e.t.k, n.length) }; continue; }
        e = { s: `${this.wrap(e.s)}.${n}`, t: T(e.t.k, n.length), global: e.global }; continue;
      }
      if (this.eat('[')) { const i = this.sub(() => this.expr()); this.need(']'); const t = e.t.k === 'array' ? e.t.of : e.t.k === 'm' ? T('f', e.t.c) : T(e.t.k); e = { s: `${this.wrap(e.s)}[${this.conv(i, I)}]`, t, global: e.global }; continue; }
      if (this.t === '++' || this.t === '--') { e = { s: `${e.s}${this.tokens[this.p++]}`, t: e.t }; continue; }
      return e;
    }
  }
  primary() {
    const w = this.tokens[this.p++]; if (w === undefined) fail('unexpected end');
    if (w === '(') { const e = this.sub(() => this.expr()); while (this.eat(',')) this.sub(() => this.expr()); this.need(')'); return e.const !== undefined || /^\(.*\)$/.test(e.s) ? e : { ...e, s: `(${e.s})` }; }
    if (/^[\d.]/.test(w)) {
      if (/^0x/i.test(w)) return { s: w.replace(/u$/i, '') + 'u', t: T('u') };
      const s = w.replace(/[fFhHlL]+$/, ''); if (/[uU]$/.test(s)) return { s: s.toLowerCase(), t: T('u') };
      return /[.eE]/.test(s) || /[fFhH]$/.test(w) ? { s: real(s), t: F, const: Number(s) } : { s, t: I, const: Number(s) };
    }
    if (w === 'true' || w === 'false') return { s: w, t: B };
    const t = this.type(w); if (t && this.t === '(') { this.p++; return this.construct(t, this.args()); }
    if (this.t === '(') { this.p++; return this.call(w, this.args()); }
    for (const s of [...this.scopes].reverse()) if (s.has(w)) { const v = s.get(w); return { s: v.s, t: v.type, name: w, global: v.global }; }
    const g = this.globals.get(w); if (g) { g.used = true; return { s: id(w), t: g.type, name: w, global: w }; }
    fail(`unknown name ${w}`);
  }
  args() { const a = []; while (!this.eat(')')) { a.push(this.sub(() => this.expr())); this.eat(','); } return a; }
  construct(t, a) {
    if (t.k === 'm') return { s: `${glsl(t)}(${a.map(x => x.t.k === 'm' ? x.s : this.conv(x, T('f', x.t.n))).join(', ')})`, t };
    if (a.length === 1) return { s: t.n === 1 || a[0].t.n === 1 ? `${glsl(t)}(${this.conv(a[0], T(t.k))})` : this.conv(a[0], t), t };
    let left = t.n; const parts = []; for (const x of a) { if (!left) break; const n = Math.min(x.t.n, left); parts.push(this.conv(x, T(t.k, n))); left -= n; }
    while (left-- > 0) parts.push(this.conv({ s: '0', t: I, const: 0 }, T(t.k)));
    return { s: `${glsl(t)}(${parts.join(', ')})`, t };
  }
  call(name, a) {
    const own = this.functions.get(name); if (own) return this.callOwn(name, own, a);
    const f = e => T('f', e.t.n), one = (g, t = f(a[0])) => ({ s: `${g}(${this.conv(a[0], t)})`, t });
    if (name in EACH) {
      const ints = /^(abs|min|max|sign)$/.test(name) && a.every(x => x.t.k === 'i'); const w = this.wide(...a), t = ints ? w : T('f', w.n);
      return { s: `${EACH[name]}(${a.map(x => this.conv(x, t)).join(', ')})`, t };
    }
    switch (name) {
      case 'saturate': return { s: `clamp(${this.conv(a[0], f(a[0]))}, 0.0, 1.0)`, t: f(a[0]) };
      case 'lerp': { const w = T('f', this.wide(...a).n); return { s: `mix(${a.map(x => this.conv(x, w)).join(', ')})`, t: w }; }
      case 'clamp': { const w = this.wide(...a), t = w.k === 'f' ? w : T(w.k, w.n); return { s: `clamp(${a.map(x => this.conv(x, t)).join(', ')})`, t }; }
      case 'smoothstep': { const w = T('f', this.wide(...a).n); return { s: `hl_ss(${a.map(x => this.conv(x, w)).join(', ')})`, t: w }; }
      case 'fmod': { const w = T('f', this.wide(...a).n); return { s: `hl_fmod(${a.map(x => this.conv(x, w)).join(', ')})`, t: w }; }
      case 'pow': {
        const w = T('f', this.wide(...a).n), n = a[1].const; // whole powers also work below zero
        if (n > 0 && n <= 8 && Number.isInteger(n) && /^[\w.]+$/.test(a[0].s)) return { s: `(${Array(n).fill(this.conv(a[0], w)).join(' * ')})`, t: w };
        return { s: n === 2 || n === 4 || n === 6 ? `pow(abs(${this.conv(a[0], w)}), ${this.conv(a[1], w)})` : `pow(${this.conv(a[0], w)}, ${this.conv(a[1], w)})`, t: w };
      }
      case 'exp10': return { s: `pow(${glsl(f(a[0]))}(10.0), ${this.conv(a[0], f(a[0]))})`, t: f(a[0]) };
      case 'log10': return { s: `(log(${this.conv(a[0], f(a[0]))}) * 0.4342944819)`, t: f(a[0]) };
      case 'rcp': return { s: `(1.0 / ${this.conv(a[0], f(a[0]))})`, t: f(a[0]) };
      case 'mad': return this.binary('+', this.binary('*', a[0], a[1]), a[2]);
      case 'length': return { s: `length(${this.conv(a[0], f(a[0]))})`, t: F };
      case 'distance': case 'dot': { const w = T('f', this.wide(...a).n); return { s: `${name}(${a.map(x => this.conv(x, w)).join(', ')})`, t: F }; }
      case 'normalize': return one('normalize');
      case 'cross': return { s: `cross(${this.conv(a[0], T('f', 3))}, ${this.conv(a[1], T('f', 3))})`, t: T('f', 3) };
      case 'reflect': return { s: `reflect(${this.conv(a[0], f(a[0]))}, ${this.conv(a[1], f(a[0]))})`, t: f(a[0]) };
      case 'refract': return { s: `refract(${this.conv(a[0], f(a[0]))}, ${this.conv(a[1], f(a[0]))}, ${this.conv(a[2], F)})`, t: f(a[0]) };
      case 'any': case 'all': return a[0].t.n === 1 ? { s: this.bool(a[0]), t: B } : { s: `${name}(${a[0].t.k === 'b' ? a[0].s : `notEqual(${a[0].s}, ${this.zero(a[0].t)})`})`, t: B };
      case 'isnan': case 'isinf': return { s: `${name}(${a[0].s})`, t: T('b', a[0].t.n) };
      case 'transpose': return { s: `transpose(${a[0].s})`, t: { k: 'm', r: a[0].t.c, c: a[0].t.r } };
      case 'determinant': return { s: `determinant(${a[0].s})`, t: F };
      case 'mul': { // matrices are kept with their rows as GLSL columns, so the order swaps
        const [x, y] = a; if (x.t.k === 'm' && y.t.k === 'm') return { s: `(${y.s} * ${x.s})`, t: { k: 'm', r: x.t.r, c: y.t.c } };
        if (x.t.k === 'm') return y.t.n === 1 ? this.binary('*', x, y) : { s: `(${this.conv(y, T('f', x.t.c))} * ${x.s})`, t: T('f', x.t.r) };
        if (y.t.k === 'm') return { s: `(${y.s} * ${this.conv(x, T('f', y.t.r))})`, t: T('f', y.t.c) };
        return x.t.n > 1 && y.t.n > 1 ? this.call('dot', a) : this.binary('*', x, y);
      }
      case 'clip': return { s: `if (${a[0].t.n > 1 ? `any(lessThan(${this.conv(a[0], f(a[0]))}, ${glsl(f(a[0]))}(0.0)))` : `${this.conv(a[0], F)} < 0.0`}) discard`, t: VOID };
      case 'sincos': return { s: `${a[1].s} = ${this.conv({ s: `sin(${this.conv(a[0], f(a[0]))})`, t: f(a[0]) }, a[1].t)}, ${a[2].s} = ${this.conv({ s: `cos(${this.conv(a[0], f(a[0]))})`, t: f(a[0]) }, a[2].t)}`, t: VOID };
      case 'modf': return { s: `modf(${this.conv(a[0], F)}, ${a[1].s})`, t: F };
      case 'asfloat': return { s: a[0].t.k === 'f' ? a[0].s : `${a[0].t.k === 'u' ? 'uintBitsToFloat' : 'intBitsToFloat'}(${a[0].s})`, t: f(a[0]) };
      case 'tex2D': case 'tex2Dgrad': { const V2 = T('f', 2); return { s: name === 'tex2D' && a.length === 2 ? `texture(${a[0].s}, ${this.conv(a[1], V2)})` : `textureGrad(${a[0].s}, ${this.conv(a[1], V2)}, ${this.conv(a[2], V2)}, ${this.conv(a[3], V2)})`, t: T('f', 4) }; }
      case 'tex2Dlod': return { s: `textureLod(${a[0].s}, ${this.conv(a[1], T('f', 2))}, ${this.conv({ s: `${this.wrap(this.conv(a[1], T('f', 4)))}.w`, t: F }, F)})`, t: T('f', 4) };
      case 'tex2Dbias': return { s: `texture(${a[0].s}, ${this.conv(a[1], T('f', 2))}, ${this.wrap(this.conv(a[1], T('f', 4)))}.w)`, t: T('f', 4) };
      case 'tex2Dproj': return { s: `textureProj(${a[0].s}, ${this.conv(a[1], T('f', a[1].t.n === 3 ? 3 : 4))})`, t: T('f', 4) };
      case 'tex3D': return { s: `texture(${a[0].s}, ${this.conv(a[1], T('f', 3))})`, t: T('f', 4) };
      default: fail(`unknown function ${name}`);
    }
  }
  callOwn(name, list, a) {
    const cost = f => {
      if (a.length > f.params.length || f.params.slice(a.length).some(p => !p.init)) return Infinity;
      return a.reduce((c, x, i) => { const t = f.params[i].type; if (same(x.t, t)) return c; if (!isNum(x.t) || !isNum(t)) return x.t.k === t.k ? c + (x.t.name === t.name && x.t.r === t.r ? 0 : 1000) : Infinity; return c + (x.t.k === t.k ? 0 : 1) + (x.t.n === t.n ? 0 : x.t.n === 1 ? 4 : x.t.n > t.n ? 6 : 1000); }, 0);
    };
    const f = list.reduce((b, x) => cost(x) < cost(b) ? x : b); if (cost(f) === Infinity) fail(`no version of ${name}() takes these arguments`);
    return { s: `${id(name)}(${f.params.map((p, i) => i >= a.length ? this.conv(p.init, p.type) : p.dir && p.dir !== 'in' ? a[i].s : this.conv(a[i], p.type)).join(', ')})`, t: f.type };
  }

  // ---- whole programs
  uniforms() { return [...this.globals.values()].filter(g => !g.static && g.used); }
  // Runs before anything else in main.
  setup() { return this.uniforms().filter(g => g.written).map(g => `${id(g.name)} = ${uniformName(g)};`).concat(this.start).join(' '); }
  body() {
    const decl = this.uniforms().filter(g => g.type.k !== 'array' || g.type.of.k !== 'struct').map(g => `uniform ${g.type.k === 'sampler' ? 'highp ' : ''}${declare(g.type, uniformName(g))};${g.written ? ` ${declare(g.type, id(g.name))};` : ''}`);
    return `${HELPERS}${decl.join('\n')}\n${this.order.join('\n')}\n`;
  }
  entry(name) { return this.functions.get(name)?.at(-1) ?? fail(`no function ${name}`); }
  // What passes from the vertex to the fragment program, named by its HLSL semantic.
  links(f) { const s = f.type.k === 'struct' ? f.type : null; return s ? this.structs.get(s.of).filter(x => !/^(SV_)?POSITION/.test(x.sem)) : fail('the vertex program returns no struct'); }
  vertex(name, attributes) {
    const f = this.entry(name), inputs = f.params.map(p => {
      const fill = (sem, t) => { const g = attributes[sem.replace(/^(TEXCOORD|COLOR|POSITION)$/, '$10')] ?? attributes[sem]; return g ? this.conv(g, t) : this.zero(t); };
      return p.type.k === 'struct' ? `${p.type.name}(${this.structs.get(p.type.of).map(x => fill(x.sem, x.type)).join(', ')})` : fill(p.sem, p.type);
    });
    const pos = this.structs.get(f.type.of).find(x => /^(SV_)?POSITION/.test(x.sem)) ?? fail('the vertex program sets no position');
    const links = this.links(f);
    return { head: links.map(x => `${smooth(x.type)}out ${declare(x.type, `v_${x.sem}`)};`).join('\n'), main: `void main(){ ${this.setup()} ${f.type.name} o = ${id(name)}(${inputs.join(', ')}); gl_Position = ${this.conv({ s: `o.${id(pos.name)}`, t: pos.type }, T('f', 4))}; ${links.map(x => `v_${x.sem} = o.${id(x.name)};`).join(' ')} }`, links };
  }
  fragment(name, links) {
    const f = this.entry(name), have = new Map(links.map(x => [x.sem, x.type])), read = (sem, t) => /^(SV_POSITION|VPOS|POSITION)/.test(sem) ? this.conv({ s: 'gl_FragCoord', t: T('f', 4) }, t) : /^(SV_ISFRONTFACE|VFACE|FACE)/.test(sem) ? this.conv({ s: 'gl_FrontFacing', t: B }, t) : have.has(sem) ? this.conv({ s: `v_${sem}`, t: have.get(sem) }, t) : this.zero(t);
    const args = f.params.map(p => p.type.k === 'struct' ? `${p.type.name}(${this.structs.get(p.type.of).map(x => read(x.sem, x.type)).join(', ')})` : read(p.sem, p.type)), V4 = T('f', 4);
    let main; if (f.type.k === 'struct') { const c = this.structs.get(f.type.of).find(x => /^(SV_TARGET|COLOR)0?$/.test(x.sem)) ?? fail('no colour output'); main = `${f.type.name} o = ${id(name)}(${args.join(', ')}); o_color = ${this.conv({ s: `o.${id(c.name)}`, t: c.type }, V4)};`; }
    else main = `o_color = ${this.conv({ s: `${id(name)}(${args.join(', ')})`, t: f.type }, V4)};`;
    return { head: links.map(x => `${smooth(x.type)}in ${declare(x.type, `v_${x.sem}`)};`).join('\n') + '\nout vec4 o_color;', main: `void main(){ ${this.setup()} ${main} }` };
  }
}
export const uniformName = g => (g.written ? 'u_' : '') + id(g.name);
export const attribute = (s, n) => ({ s, t: T('f', n) });
