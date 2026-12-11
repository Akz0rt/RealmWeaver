// Эталон деревьев над пологом из прототипа docs/forest-mountains-prototype.html.
//
// Берёт маску леса, которую выгрузил стенд (dotnet run -- forest-dump → forest-trees-input.json),
// кладёт её в прототип как тип клеток и гоняет НАСТОЯЩИЕ функции прототипа (hash, edtTo,
// sampleF, computeFields, placeTrees). Пишет forest-trees-golden.json; стенд сверяется с ним.
//
// Одно сознательное отличие: D леса (Dany) зажат в 64 ед. — так устроен точный пересчёт под
// кистью в ForestWorld (DCap). Всё остальное — прототип как есть.
//
// Запуск из корня репозитория:  node Tools/mountain-harness/forest-golden.mjs
import { readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const html = readFileSync(join(here, '..', '..', 'docs', 'forest-mountains-prototype.html'), 'utf8');
const input = JSON.parse(readFileSync(join(here, 'forest-trees-input.json'), 'utf8'));

function cut(from, to) {
  const a = html.indexOf(from);
  const b = html.indexOf(to, a + 1);
  if (a < 0 || b < 0) throw new Error('не нашёл кусок: ' + from);
  return html.slice(a, b);
}

const src = [
  cut('const WORLD=480', 'const $=id=>'),
  'const P={Hc:5,TL:1.1,TLr:0.8,Brush:16};',
  cut('/* хэши:', '/* ---------- поля расстояний'),
  cut('/* ---------- поля расстояний', 'function computeFields(){'),
  cut('function computeFields(){', '/* текстура карты').replace('edtTo(Dany);', 'edtTo(Dany);for(let k=0;k<Dany.length;k++)Dany[k]=Math.min(Dany[k],64);'),
  `return {type, run(){ computeFields(); placeTrees(); }, get trees(){return trees}, N};`,
].join('\n');

const proto = new Function(src)();
if (input.N !== proto.N) throw new Error('размер растра не совпал');
proto.type.set(input.forest);
proto.run();
const out = proto.trees.map(t => ({ id: t.id, x: t.x, y: t.y, t: t.t, H: t.H, W: t.W }));
writeFileSync(join(here, 'forest-trees-golden.json'), JSON.stringify({ trees: out }));
console.log(`деревьев: ${out.length}`);
