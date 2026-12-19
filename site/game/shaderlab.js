// Reads Unity ".shader" files: passes, blending, screen grabs and the programs inside them.
import { Translator, preprocess, attribute, uniformName, ShaderError } from './hlsl.js';

const PRELUDE = `
struct appdata_base { float4 vertex : POSITION; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; };
struct appdata_tan { float4 vertex : POSITION; float4 tangent : TANGENT; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; };
struct appdata_img { float4 vertex : POSITION; float2 texcoord : TEXCOORD0; };
struct appdata_full { float4 vertex : POSITION; float4 tangent : TANGENT; float3 normal : NORMAL; float4 texcoord : TEXCOORD0; float4 texcoord1 : TEXCOORD1; float4 texcoord2 : TEXCOORD2; float4 texcoord3 : TEXCOORD3; float4 color : COLOR; };
struct v2f_img { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
float4 _Time; float4 _SinTime; float4 _CosTime; float4 unity_DeltaTime; float4 _ScreenParams; float4 _ProjectionParams; float4 _ZBufferParams; float3 _WorldSpaceCameraPos;
float4 rainweb_Screen;
float4 UnityObjectToClipPos(float4 p) { return float4(p.xy / rainweb_Screen.xy * 2.0 - 1.0, 0.0, 1.0); }
float4 UnityObjectToClipPos(float3 p) { return UnityObjectToClipPos(float4(p, 1.0)); }
float4 ComputeScreenPos(float4 p) { return float4(p.xy * 0.5 + p.w * 0.5, p.zw); }
float4 ComputeGrabScreenPos(float4 p) { return ComputeScreenPos(p); }
float4 rainweb_world(float4 p) { return p; }
float Linear01Depth(float d) { return d; }
float LinearEyeDepth(float d) { return d; }
float3 UnityObjectToWorldNormal(float3 n) { return n; }
float DecodeFloatRG(float2 e) { return dot(e, float2(1.0, 1.0 / 255.0)); }
float2 EncodeFloatRG(float v) { float2 e = frac(float2(1.0, 255.0) * v); e.x -= e.y / 255.0; return e; }
float DecodeFloatRGBA(float4 e) { return dot(e, float4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0)); }
float Luminance(float3 c) { return dot(c, float3(0.22, 0.707, 0.071)); }
v2f_img vert_img(appdata_img v) { v2f_img o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
`;
const PLAIN = `
#pragma vertex vert
#pragma fragment frag
sampler2D _MainTex;
struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
v2f vert(appdata_full v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; o.color = v.color; return o; }
float4 frag(v2f i) : SV_Target { return tex2D(_MainTex, i.uv) * i.color; }
`;
const DEFINES = {
  SHADER_API_D3D11: 1, SHADER_TARGET: 50, UNITY_VERSION: 202030, UNITY_UV_STARTS_AT_TOP: 1, UNITY_NEAR_CLIP_VALUE: '1.0',
};
// Written as macros because they paste names together.
const MACROS = `
#define TRANSFORM_TEX(t, n) ((t).xy * n##_ST.xy + n##_ST.zw)
#define UNITY_PROJ_COORD(a) (a)
#define UNITY_INITIALIZE_OUTPUT(t, n) n = (t)0;
#define UNITY_SAMPLE_TEX2D(t, c) tex2D(t, c)
#define UNITY_DECLARE_TEX2D(t) sampler2D t
#define UNITY_DECLARE_DEPTH_TEXTURE(t) sampler2D t
#define SAMPLE_DEPTH_TEXTURE(t, c) (tex2D(t, c).r)
#define SAMPLE_DEPTH_TEXTURE_PROJ(t, c) (tex2Dproj(t, c).r)
#define UNITY_FOG_COORDS(n)
#define UNITY_TRANSFER_FOG(o, p)
#define UNITY_APPLY_FOG(a, b)
#define UNITY_VERTEX_INPUT_INSTANCE_ID
#define UNITY_VERTEX_OUTPUT_STEREO
#define UNITY_SETUP_INSTANCE_ID(v)
#define UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o)
#define UNITY_PI 3.14159265359
#define UNITY_TWO_PI 6.28318530718
#define UNITY_HALF_PI 1.57079632679
#define UNITY_BRANCH
#define UNITY_LOOP
#define UNITY_UNROLL
#define UNITY_FLATTEN
`;
const TEXT_FIXES = [
  [/mul\s*\(\s*(UNITY_MATRIX_MVP|UNITY_MATRIX_VP)\s*,/g, 'UnityObjectToClipPos('],
  [/mul\s*\(\s*(unity_ObjectToWorld|_Object2World|unity_WorldToObject|_World2Object|UNITY_MATRIX_M|UNITY_MATRIX_MV|UNITY_MATRIX_V)\s*,/g, 'rainweb_world('],
];

// Splits a file into tokens that still know their position, so programs can be cut out whole.
export function parseShader(text) {
  const programs = []; let common = '';
  let src = text.replace(/\r/g, '').replace(/(CGINCLUDE|HLSLINCLUDE)([\s\S]*?)(ENDCG|ENDHLSL)/g, (_, a, b) => { common += b; return ' '; });
  src = src.replace(/(CGPROGRAM|HLSLPROGRAM)([\s\S]*?)(ENDCG|ENDHLSL)/g, (_, a, b) => ` @${programs.push(b) - 1} `);
  src = src.replace(/\/\*[\s\S]*?\*\//g, ' ').replace(/\/\/[^\n]*/g, '');
  const t = src.match(/"[^"]*"|@\d+|[A-Za-z_][\w.]*|-?[\d.]+|[{}()[\],=]/g) ?? []; let p = 0;
  const name = t[1]?.replace(/"/g, ''); const shader = { name, defaults: {}, steps: [], fallback: null };
  const skip = () => { let d = 0; do { if (t[p] === '{') d++; else if (t[p] === '}') d--; p++; } while (d > 0 && p < t.length); };
  const properties = () => {
    p++; let d = 1; // past the opening brace
    while (p < t.length && d) {
      if (t[p] === '{') { d++; p++; continue; } if (t[p] === '}') { d--; p++; continue; }
      if (/^[A-Za-z_]\w*$/.test(t[p]) && t[p + 1] === '(') {
        const n = t[p]; p += 2; let depth = 1, kind = ''; while (depth && p < t.length) { if (t[p] === '(') depth++; else if (t[p] === ')') depth--; else if (!t[p].startsWith('"') && t[p] !== ',') kind ||= t[p]; p++; }
        if (t[p] === '=') { p++; if (t[p]?.startsWith('"')) shader.defaults[n] = { texture: t[p++].replace(/"/g, '') }; else if (t[p] === '(') { const v = []; while (t[p] !== ')') { if (/^-?[\d.]/.test(t[p])) v.push(+t[p]); p++; } p++; shader.defaults[n] = { value: v }; } else shader.defaults[n] = { value: [+t[p++]] }; }
        continue;
      }
      p++;
    }
  };
  const block = (state, inPass) => {
    p++; const s = { ...state }; let program = null;
    while (p < t.length && t[p] !== '}') {
      const w = t[p].toLowerCase();
      if (w === 'properties') { p++; properties(); }
      else if (w === 'subshader') { p++; if (shader.steps.length) skip(); else block(s); }
      else if (w === 'category') { p++; block(s); }
      else if (w === 'pass') { p++; block(s, true); }
      else if (w === 'grabpass') { p++; let n = '_GrabTexture', body = []; const from = p; skip(); body = t.slice(from + 1, p - 1); const q = body.find(x => x.startsWith('"')); if (q) n = q.replace(/"/g, ''); shader.steps.push({ grab: n, named: !!q }); }
      else if (w === 'usepass') { shader.steps.push({ use: t[p + 1].replace(/"/g, '') }); p += 2; }
      else if (w === 'fallback') { shader.fallback = t[p + 1]?.replace(/"/g, ''); p += 2; }
      else if (w === 'name') { s.name = t[p + 1].replace(/"/g, ''); p += 2; }
      else if (w === 'blend') { p++; if (/^\d+$/.test(t[p])) p++; if (/^off$/i.test(t[p])) { s.blend = null; p++; } else { const f = []; while (/^(One|Zero|SrcColor|SrcAlpha|DstColor|DstAlpha|OneMinus\w+)$/i.test(t[p]) || t[p] === ',') { if (t[p] !== ',') f.push(t[p]); p++; } s.blend = f; } }
      else if (w === 'blendop') { s.op = t[p + 1]; p += 2; }
      else if (w === 'cull') { s.cull = t[p + 1]; p += 2; }
      else if (w === 'colormask') { s.mask = t[p + 1]; p += 2; }
      else if (w === 'tags' || w === 'fog' || w === 'bindchannels' || w === 'stencil' || w === 'lod' || w === 'settexture') { p++; while (t[p] !== '{' && p < t.length && w !== 'lod') p++; if (w === 'lod') p++; else { const from = p; skip(); if (w === 'tags' && t.slice(from, p).some(x => /shadowcaster/i.test(x))) s.shadow = true; } }
      else if (t[p].startsWith('@')) { program = programs[+t[p].slice(1)]; p++; }
      else if (t[p] === '{') skip(); else p++;
    }
    // Passes without a program use the old fixed pipeline: texture times vertex colour.
    if (inPass && program === null && !s.shadow) program = PLAIN;
    p++; if (inPass && !s.shadow) shader.steps.push({ program: common + '\n' + program, blend: s.blend, op: s.op, cull: s.cull, mask: s.mask, name: s.name });
  };
  while (p < t.length && t[p] !== '{') p++; block({ blend: null });
  return shader;
}

// Turns one pass into a pair of GLSL programs, for the keywords that are switched on.
export function translatePass(program, keywords, include) {
  const entry = k => new RegExp(`#pragma\\s+${k}\\s+(\\w+)`).exec(program.replace(/\/\/[^\n]*/g, ''))?.[1] ?? (() => { throw new ShaderError(`no ${k} program`); })();
  const load = f => /^(UnityCG|UnityShaderVariables|HLSLSupport|UnityUI|AutoLight|Lighting|UnityInstancing)\.cginc$/i.test(f) ? '' : include(f);
  const defines = { ...DEFINES, ...Object.fromEntries(keywords.map(k => [k, 1])) };
  const r = preprocess(`${MACROS}\n${PRELUDE}\n${program}`, { defines, include: load });
  let text = r.text; for (const [a, b] of TEXT_FIXES) text = text.replace(a, b);
  const code = new Translator(text), v = code.vertex(entry('vertex'), { POSITION0: attribute('a_position', 4), TEXCOORD0: attribute('a_uv', 4), COLOR0: attribute('a_color', 4) }), f = code.fragment(entry('fragment'), v.links);
  const head = '#version 300 es\nprecision highp float; precision highp int; precision highp sampler2D;\n', body = code.body();
  // The vertex program must not see anything that only makes sense per pixel.
  const perPixel = /\b(dFdx|dFdy|fwidth)\(/g;
  return {
    vertex: `${head}layout(location=0) in vec3 a_xyz; layout(location=1) in vec2 a_st; layout(location=2) in vec4 a_rgba;\n#define a_position vec4(a_xyz, 1.0)\n#define a_uv vec4(a_st, 0.0, 0.0)\n#define a_color a_rgba\n${v.head}\n${body.replace(/\bdiscard;/g, ';').replace(/\bif \([^\n]*\) discard/g, '').replace(perPixel, '(')}${v.main}`,
    fragment: `${head}${f.head}\n${body}${f.main}`,
    uniforms: code.uniforms().map(g => ({ name: g.name, type: g.type, glsl: uniformName(g) })), keywords: r.keywords.flat().filter(k => !/^_+$/.test(k)),
  };
}
