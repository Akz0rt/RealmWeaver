// Эталон расстановки v2 из прототипа docs/mountains-v2-prototype.html.
//
// Вынимает из HTML НАСТОЯЩИЕ функции прототипа (hash, vnoise, peakNoise, computeD, computeT,
// thickness, acrossX, place, stamp, line, sample), ставит параметры из JSON техзадания — а не
// значения ползунков по умолчанию — строит пример sample() и пишет golden-v2.json.
// Стенду node после этого не нужен: он читает готовый файл.
//
// Запуск из корня репозитория:  node Tools/mountain-harness/proto-golden.mjs
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const html = readFileSync(join(here, '..', '..', 'docs', 'mountains-v2-prototype.html'), 'utf8');

function cut(from, to) {
  const a = html.indexOf(from);
  const b = html.indexOf(to, a + 1);
  if (a < 0 || b < 0) throw new Error('не нашёл кусок: ' + from);
  return html.slice(a, b);
}

const src = [
  'const WORLD=480, h=2, N=WORLD/h, NP=N+2, R=7, ANISO=1.6;',
  'const relief=new Uint8Array(N*N), water=new Uint8Array(N*N);',
  'let D=new Float32Array(NP*NP), maxD=0;',
  'const P={}; const TM={}; let mode=0;',
  cut('/* ---------- хэш', '/* ---------- шаблоны гор'),
  cut('function stamp(', 'function pushUndo'),
  cut('function sample(){', '/* ---------- техзадание'),
  `return {P, run(){ sample(); computeD(); computeT(); place(); },
          get cands(){return cands}, get mountains(){return mountains},
          relief, water, hash, peakNoise, sampleD, thickness, acrossX, NP, h,
          get maxD(){return maxD}};`,
].join('\n');

const proto = new Function(src)();

// Параметры — из JSON техзадания (раздел «Параметры из прототипа»).
Object.assign(proto.P, {
  K: 0.25, Pk: 1.6, Pg: 0.8, Pw: 0.65, Rmin: 0.25, Rmax: 1.9, Sig: 0.4,
  Amp: 0.25, Per: 40, Gap: 0, G: 0.45, H: 1.9, Px: 0.2, Seed: 37, Brush: 10,
});
proto.run();

// Маска как её видит computeD: рельеф и не вода, в рамке NP×NP с полем в одну ячейку.
const NP = proto.NP, N = NP - 2;
const bits = new Uint8Array(Math.ceil(NP * NP / 8));
for (let j = 0; j < N; j++) for (let i = 0; i < N; i++) {
  const c = j * N + i;
  if (proto.relief[c] && !proto.water[c]) {
    const k = (j + 1) * NP + i + 1;
    bits[k >> 3] |= 1 << (k & 7);
  }
}

const hashes = [];
for (const [i, j, s] of [[0, 0, 0], [1, 2, 3], [-5, 7, 37], [123, -456, 38], [100000, 3, 39],
                         [-2147483648, 2147483647, 37], [77, 77, 3737], [5, -1, 0]])
  hashes.push({ i, j, s, v: proto.hash(i, j, s) });

const noise = [];
for (const [x, y] of [[0, 0], [12.5, 7.25], [-30, 41], [239.9, 480], [1000.1, -3.3], [55.5, 55.5]])
  noise.push({ x, y, v: proto.peakNoise(x, y) });

const p8 = v => +v.toPrecision(8);
const num = v => (Number.isFinite(v) ? p8(v) : null);
const out = {
  note: 'Снято с docs/mountains-v2-prototype.html скриптом proto-golden.mjs. Не править руками.',
  params: proto.P,
  grid: { np: NP, cell: proto.h, originCells: -1 },
  maskBase64: Buffer.from(bits).toString('base64'),
  maxD: proto.maxD,
  hashes, noise,
  candidates: proto.cands.map(c => ({
    id: c.id, x: p8(c.x), y: p8(c.y), r: p8(c.r), d: p8(c.d), tx: p8(c.tx), pr: p8(c.pr), hwCap: num(c.hwCap), pri: p8(c.pri),
  })),
  mountains: proto.mountains.map(m => ({
    id: m.id, x: p8(m.x), y: p8(m.y), r: p8(m.r), tier: m.tier, v: m.v, hw: p8(m.hw), hh: p8(m.hh), by: p8(m.by),
  })),
};
writeFileSync(join(here, 'golden-v2.json'), JSON.stringify(out));
console.log(`кандидатов ${out.candidates.length}, гор ${out.mountains.length}, maxD ${out.maxD.toFixed(2)}`);
