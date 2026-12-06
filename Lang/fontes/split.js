// Divide entries.json em lotes chunk_NN.json (cerca de 240 textos cada).
const fs = require('fs');
const path = require('path');
const dir = __dirname;
const entries = JSON.parse(fs.readFileSync(path.join(dir, 'entries.json'), 'utf8'));
const size = 240;
const chunks = path.join(dir, 'chunks');
fs.rmSync(chunks, { recursive: true, force: true });
fs.mkdirSync(chunks);
let n = 0;
for (let i = 0; i < entries.length; i += size) {
  n++;
  const name = 'chunk_' + String(n).padStart(2, '0') + '.json';
  fs.writeFileSync(path.join(chunks, name), JSON.stringify(entries.slice(i, i + size), null, 1), 'utf8');
}
console.log(entries.length + ' textos em ' + n + ' lotes');
