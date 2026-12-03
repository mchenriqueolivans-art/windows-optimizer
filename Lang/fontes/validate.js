// Confere as traduções de um idioma: node validate.js <lang> [chunk_NN]
// Erros (precisam ser corrigidos): lote faltando, texto faltando, vazio, marcador {n} diferente, quebra de linha
// diferente, JSON inválido, caractere estragado. Avisos: parece não traduzido.
const fs = require('fs');
const path = require('path');
const lang = process.argv[2];
const only = process.argv[3];
const dir = __dirname;
const chunkDir = path.join(dir, 'chunks');
const outDir = path.join(dir, 'out', lang);
const script = { hi: /[ऀ-ॿ]/, ja: /[぀-ヿ一-鿿]/, ko: /[가-힯]/ }[lang];
const ptWords = /[ãõç]|\b(não|você|seu|sua|para|com|sem|está|são|ação|arquivo|jogo|agora|ainda|mais|quando)\b/i;
let errors = 0, warnings = 0;

const holes = s => (s.match(/\{\d+\}/g) || []).sort().join(',');
const newlines = s => (s.match(/\n/g) || []).length;

for (const file of fs.readdirSync(chunkDir).filter(f => f.endsWith('.json')).sort()) {
  if (only && !file.startsWith(only)) continue;
  const entries = JSON.parse(fs.readFileSync(path.join(chunkDir, file), 'utf8'));
  const outFile = path.join(outDir, file);
  if (!fs.existsSync(outFile)) { console.log(`ERRO ${file}: arquivo de saída não existe`); errors++; continue; }
  let map;
  try { map = JSON.parse(fs.readFileSync(outFile, 'utf8')); }
  catch (e) { console.log(`ERRO ${file}: JSON inválido: ${e.message}`); errors++; continue; }
  for (const { k } of entries) {
    const v = map[k];
    const tag = `${file} ${JSON.stringify(k).slice(0, 90)}`;
    if (typeof v !== 'string') { console.log(`ERRO faltando: ${tag}`); errors++; continue; }
    if (v.trim() === '' && k.trim() !== '') { console.log(`ERRO vazio: ${tag}`); errors++; continue; }
    if (holes(k) !== holes(v)) { console.log(`ERRO marcadores ${holes(k)} -> ${holes(v)}: ${tag}`); errors++; }
    if (newlines(k) !== newlines(v)) { console.log(`ERRO quebras de linha ${newlines(k)} -> ${newlines(v)}: ${tag}`); errors++; }
    if (/�/.test(v)) { console.log(`ERRO caractere estragado: ${tag}`); errors++; }
    if (/^\s/.test(k) !== /^\s/.test(v) || /\s$/.test(k) !== /\s$/.test(v)) { console.log(`ERRO espaço no começo/fim diferente: ${tag}`); errors++; }
    if (ptWords.test(k) && (v === k || ptWords.test(v))) { console.log(`AVISO parece não traduzido: ${tag} => ${JSON.stringify(v).slice(0, 80)}`); warnings++; }
    else if (script && ptWords.test(k) && !script.test(v)) { console.log(`AVISO sem a escrita do idioma: ${tag}`); warnings++; }
  }
  const extra = Object.keys(map).filter(key => !entries.some(e => e.k === key));
  if (extra.length) { console.log(`ERRO ${file}: ${extra.length} chave(s) que não existem no lote (ex.: ${JSON.stringify(extra[0]).slice(0, 80)})`); errors++; }
}
console.log(`\n${lang}: ${errors} erro(s), ${warnings} aviso(s)`);
process.exitCode = errors ? 1 : 0;
