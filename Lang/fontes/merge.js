// Junta out/<lang>/chunk_*.json em <app>/Lang/<lang>.json (português → tradução), mais os extras escritos à mão.
// node merge.js <lang> [<lang>...]
const fs = require('fs');
const path = require('path');
const dir = __dirname;
const app = 'C:/Users/Henrique/Pictures/teste/NEX-Performance/Lang';
fs.mkdirSync(app, { recursive: true });
for (const lang of process.argv.slice(2)) {
  const map = {};
  const outDir = path.join(dir, 'out', lang);
  let n = 0;
  for (const f of fs.readdirSync(outDir).filter(f => /^chunk_\d+\.json$/.test(f)).sort()) {
    Object.assign(map, JSON.parse(fs.readFileSync(path.join(outDir, f), 'utf8')));
    n++;
  }
  const extraFile = path.join(dir, 'extra', lang + '.json');
  if (fs.existsSync(extraFile)) Object.assign(map, JSON.parse(fs.readFileSync(extraFile, 'utf8')));
  // Só o que muda: texto igual ao original não precisa estar no dicionário.
  const slim = {};
  for (const [k, v] of Object.entries(map)) if (typeof v === 'string' && v !== k) slim[k] = v;
  fs.writeFileSync(path.join(app, lang + '.json'), JSON.stringify(slim, null, 0), 'utf8');
  console.log(`${lang}: ${n} lotes, ${Object.keys(slim).length} textos`);
}
