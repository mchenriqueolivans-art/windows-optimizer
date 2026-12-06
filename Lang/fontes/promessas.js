// Revisão do que o app promete (3 Dez 2026): Integridade sem "43 configurações secretas" e aviso do Windows Update
// na confirmação da etapa 1. Grava em extra/<lang>.json E direto em ../<lang>.json (a pasta out/ dos lotes não existe
// mais nesta máquina, então o merge.js não roda; os extras continuam guardados para quando rodar).
const fs = require('fs');
const path = require('path');
const T = {
  "Integridade (verificando os arquivos do Windows)": { en: "Integrity (checking Windows files)", es: "Integridad (verificando los archivos de Windows)", hi: "अखंडता (Windows की फ़ाइलों की जाँच हो रही है)", ja: "整合性 (Windows のファイルを確認中)", ko: "무결성(Windows 파일 확인 중)" },
  "O Windows Update fica pausado até você religar em Restauração.": { en: "Windows Update stays paused until you turn it back on in Restore.", es: "Windows Update queda en pausa hasta que lo vuelvas a activar en Restauración.", hi: "Windows Update तब तक रुका रहेगा जब तक आप उसे पुनर्स्थापना में फिर से चालू नहीं करते।", ja: "Windows Update は、「復元」で再びオンにするまで一時停止したままです。", ko: "Windows Update는 복원에서 다시 켤 때까지 일시 중지된 상태로 유지됩니다." },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  for (const file of [path.join(__dirname, 'extra', lang + '.json'), path.join(__dirname, '..', lang + '.json')]) {
    const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
    for (const [k, v] of Object.entries(T)) { if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k); cur[k] = v[lang]; }
    const compact = file.endsWith(path.join('fontes', 'extra', lang + '.json')) ? 1 : 0;
    fs.writeFileSync(file, JSON.stringify(cur, null, compact), 'utf8');
  }
}
console.log(Object.keys(T).length + ' textos');
