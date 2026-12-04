// Hermes só abre como administrador (4 Dez 2026): avisos da abertura com o Windows (tarefa agendada).
// Grava em extra/<lang>.json E direto em ../<lang>.json (o merge.js não roda sem a pasta out/).
const fs = require('fs');
const path = require('path');
const T = {
  "Abra o Hermes como administrador para ele abrir com o Windows.": { en: "Open Hermes as administrator so it can start with Windows.", es: "Abre Hermes como administrador para que se inicie con Windows.", hi: "Windows के साथ शुरू होने के लिए Hermes को व्यवस्थापक के रूप में खोलें।", ja: "Windows と一緒に起動するには、Hermes を管理者として開いてください。", ko: "Windows와 함께 시작되도록 Hermes를 관리자 권한으로 여세요." },
  "O Windows não informou a conta para a abertura automática.": { en: "Windows did not report the account for automatic startup.", es: "Windows no informó la cuenta para el inicio automático.", hi: "Windows ने स्वचालित शुरुआत के लिए खाता नहीं बताया।", ja: "Windows が自動起動用のアカウントを返しませんでした。", ko: "Windows가 자동 시작에 사용할 계정을 알려 주지 않았습니다." },
  "Só a versão instalada do Hermes abre com o Windows.": { en: "Only the installed version of Hermes starts with Windows.", es: "Solo la versión instalada de Hermes se inicia con Windows.", hi: "केवल इंस्टॉल किया गया Hermes ही Windows के साथ शुरू होता है।", ja: "Windows と一緒に起動するのはインストール済みの Hermes だけです。", ko: "설치된 Hermes만 Windows와 함께 시작됩니다." },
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
