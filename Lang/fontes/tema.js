// Tema Singularity (3 Dez 2026): dica da logo. Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Ativar o tema Singularity": {
    en: "Turn on the Singularity theme", es: "Activar el tema Singularity", hi: "Singularity थीम चालू करें",
    ja: "Singularity テーマに切り替える", ko: "Singularity 테마 켜기" },
  "Voltar ao tema Hermes": {
    en: "Back to the Hermes theme", es: "Volver al tema Hermes", hi: "Hermes थीम पर वापस जाएं",
    ja: "Hermes テーマに戻す", ko: "Hermes 테마로 돌아가기" },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) { if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k); cur[k] = v[lang]; }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
