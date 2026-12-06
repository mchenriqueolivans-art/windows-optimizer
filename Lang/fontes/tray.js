// Aviso da bandeja com texto do dono (3 Dez 2026). Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Hermes está dando uma atenção especial ao seu PC": {
    en: "Hermes is giving your PC special attention",
    es: "Hermes le está dando una atención especial a tu PC",
    hi: "Hermes आपके PC पर खास ध्यान दे रहा है",
    ja: "Hermes があなたの PC を特別にケアしています",
    ko: "Hermes가 PC를 특별히 돌보고 있습니다" },
  "Fique tranquilo, estamos te protegendo. Clique no ícone da bandeja para abrir de novo.": {
    en: "Relax, we've got you protected. Click the tray icon to open it again.",
    es: "Tranquilo, te estamos protegiendo. Haz clic en el icono de la bandeja para abrirlo de nuevo.",
    hi: "निश्चिंत रहें, हम आपकी सुरक्षा कर रहे हैं। फिर से खोलने के लिए ट्रे आइकन पर क्लिक करें।",
    ja: "ご安心ください、私たちが守っています。もう一度開くにはトレイのアイコンをクリックしてください。",
    ko: "안심하세요, 저희가 보호하고 있습니다. 다시 열려면 트레이 아이콘을 클릭하세요." },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) {
    if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k);
    cur[k] = v[lang];
  }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
