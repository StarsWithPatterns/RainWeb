import test from 'node:test';
import assert from 'node:assert/strict';
import { parseShader, translatePass } from '../site/game/shaderlab.js';

// Made-up shaders, written for these tests.
const wrap = (code, state = 'Blend SrcAlpha OneMinusSrcAlpha', extra = '') => `Shader "Test/One" {
  Properties { _MainTex ("Base", 2D) = "white" {} _Amount ("Amount", Float) = 0.5 }
  SubShader { ${extra} Pass { ${state}
    CGPROGRAM
    #pragma vertex vert
    #pragma fragment frag
    #include "UnityCG.cginc"
    sampler2D _MainTex; float _Amount;
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
    v2f vert(appdata_full v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; o.color = v.color; return o; }
    ${code}
    ENDCG
  } } }`;
const passOf = s => s.steps.find(x => x.program);
const translate = (code, keywords = [], include = () => null) => translatePass(passOf(parseShader(wrap(code))).program, keywords, include);

test('reads the name, defaults, blending and screen grabs', () => {
  const s = parseShader(wrap('half4 frag(v2f i) : SV_Target { return 1; }', 'Blend One One', 'GrabPass { }'));
  assert.equal(s.name, 'Test/One'); assert.equal(s.defaults._MainTex.texture, 'white'); assert.equal(s.defaults._Amount.value[0], 0.5);
  assert.ok(s.steps.some(x => x.grab)); assert.deepEqual(passOf(s).blend.map(x => x.toLowerCase()), ['one', 'one']);
});
test('translates a fragment program and lists what it needs', () => {
  const r = translate('half4 frag(v2f i) : SV_Target { half4 c = tex2D(_MainTex, i.uv) * i.color; c.rgb = lerp(c.rgb, 0, _Amount); return c; }');
  assert.match(r.vertex, /^#version 300 es/); assert.match(r.fragment, /^#version 300 es/); assert.match(r.fragment, /texture\(/);
  assert.ok(r.uniforms.some(u => u.name === '_MainTex' && u.type.k === 'sampler')); assert.ok(r.uniforms.some(u => u.name === '_Amount'));
});
test('a program may write to its own copy of a shared value', () => {
  const r = translate('half4 frag(v2f i) : SV_Target { _Amount += 1; return _Amount; }'), u = r.uniforms.find(x => x.name === '_Amount');
  assert.match(r.fragment, new RegExp(`uniform float ${u.glsl};`)); assert.match(r.fragment, new RegExp(`main\\(\\)\\{[^}]*= ${u.glsl};`));
});
test('keywords choose the code', () => {
  const code = `half4 frag(v2f i) : SV_Target {
    #if WARM
    return half4(0.75, 0, 0, 1);
    #else
    return half4(0, 0.25, 0, 1);
    #endif
  }`;
  assert.match(translate(code, ['WARM']).fragment, /0\.75/); assert.doesNotMatch(translate(code).fragment, /0\.75/);
});
test('includes are looked up by name', () => {
  const r = translate('#include "shared.cginc"\n half4 frag(v2f i) : SV_Target { return twice(_Amount); }', [], f => /shared/.test(f) ? 'float twice(float x) { return x * 2; }' : null);
  assert.match(r.fragment, /twice/);
});
test('counts a result that is almost a whole step as that step', () => {
  // Some graphics chips give 0.9999999 for 30.0 / 30.0. Plain trunc and floor would then be a whole step off.
  const r = translate('half4 frag(v2f i) : SV_Target { int n = _Amount / 30.0; return fmod(_Amount, 30.0) + floor(_Amount / 30.0) + n; }').fragment, main = r.slice(r.indexOf('struct'));
  assert.match(main, /hl_fmod\(/); assert.match(main, /hl_floor\(/); assert.match(main, /int\(hl_trunc\(/); assert.doesNotMatch(main, /[^_](floor|trunc)\(/);
  const near = +/abs\(a\) \* ([\d.e-]+)/.exec(r)[1], trunc = a => Math.trunc(a + a * near), fmod = (a, b) => { const x = a - b * trunc(a / b * 0.9999999); return x * a < 0 ? 0 : x; };
  for (let n = 0; n < 256; n++) assert.ok(Math.abs(fmod(n, 30) - n % 30) < 1e-9, `fmod(${n}, 30)`);
});
test('writes divisions by 2, 4, 8 and so on as exact multiplications', () => {
  const r = translate('half4 frag(v2f i) : SV_Target { return _Amount / 32.0 + _Amount / 8 + _Amount / 30.0; }').fragment;
  assert.match(r, /\* 0\.03125\)/); assert.match(r, /\* 0\.125\)/); assert.match(r, /\/ 30\.0\)/);
});
