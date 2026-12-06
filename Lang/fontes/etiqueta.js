// Número da etiqueta do PC (Service Tag) em destaque no relatório (3 Dez 2026). Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Service Tag": { en: "Service Tag", es: "Service Tag", hi: "Service Tag", ja: "Service Tag", ko: "Service Tag" },
  "Número de série (S/N)": { en: "Serial number (S/N)", es: "Número de serie (S/N)", hi: "सीरियल नंबर (S/N)", ja: "シリアル番号 (S/N)", ko: "일련번호(S/N)" },
  "Está na etiqueta embaixo do notebook.": {
    en: "It's on the label under the laptop.", es: "Está en la etiqueta debajo del portátil.",
    hi: "यह लैपटॉप के नीचे लगे लेबल पर है।", ja: "ノートパソコンの底面のラベルに記載されています。", ko: "노트북 바닥의 라벨에 있습니다." },
  "Está na etiqueta do gabinete (atrás ou do lado).": {
    en: "It's on the label on the case (back or side).", es: "Está en la etiqueta de la caja (atrás o al costado).",
    hi: "यह कैबिनेट पर लगे लेबल पर है (पीछे या साइड में)।", ja: "本体ケースのラベル (背面か側面) に記載されています。", ko: "본체 케이스의 라벨(뒷면 또는 옆면)에 있습니다." },
  "Use no site de suporte do fabricante para ver as peças exatas e a garantia deste aparelho.": {
    en: "Use it on the manufacturer's support site to see the exact parts and warranty for this device.",
    es: "Úsalo en el sitio de soporte del fabricante para ver las piezas exactas y la garantía de este equipo.",
    hi: "इस डिवाइस के सही पार्ट्स और वारंटी देखने के लिए इसे निर्माता की सपोर्ट साइट पर डालें।",
    ja: "メーカーのサポートサイトで入力すると、この機器の正確な部品と保証を確認できます。",
    ko: "제조사 지원 사이트에 입력하면 이 기기의 정확한 부품과 보증을 볼 수 있습니다." },
  "Digite no suporte da {0} ({1}) para ver as peças exatas e a garantia deste aparelho.": {
    en: "Enter it on {0} support ({1}) to see the exact parts and warranty for this device.",
    es: "Escríbelo en el soporte de {0} ({1}) para ver las piezas exactas y la garantía de este equipo.",
    hi: "इस डिवाइस के सही पार्ट्स और वारंटी देखने के लिए इसे {0} सपोर्ट ({1}) पर डालें।",
    ja: "{0} のサポート ({1}) で入力すると、この機器の正確な部品と保証を確認できます。",
    ko: "{0} 지원({1})에 입력하면 이 기기의 정확한 부품과 보증을 볼 수 있습니다." },
  "Fora o número da etiqueta do PC, números de série e identificadores do hardware e da rede (nome do PC, MAC, IP, GUID) foram omitidos.": {
    en: "Apart from the PC's label number, serial numbers and hardware and network identifiers (PC name, MAC, IP, GUID) were left out.",
    es: "Salvo el número de la etiqueta del PC, se omitieron los números de serie y los identificadores del hardware y de la red (nombre del PC, MAC, IP, GUID).",
    hi: "PC के लेबल नंबर के अलावा, सीरियल नंबर और हार्डवेयर व नेटवर्क की पहचान (PC का नाम, MAC, IP, GUID) हटा दी गई है।",
    ja: "PC のラベル番号を除き、シリアル番号とハードウェア・ネットワークの識別子 (PC 名、MAC、IP、GUID) は省略しました。",
    ko: "PC 라벨 번호를 제외한 일련번호와 하드웨어·네트워크 식별자(PC 이름, MAC, IP, GUID)는 뺐습니다." },
  "Fora o número da etiqueta do PC, números de série e identificadores do hardware e da rede foram omitidos.": {
    en: "Apart from the PC's label number, serial numbers and hardware and network identifiers were left out.",
    es: "Salvo el número de la etiqueta del PC, se omitieron los números de serie y los identificadores del hardware y de la red.",
    hi: "PC के लेबल नंबर के अलावा, सीरियल नंबर और हार्डवेयर व नेटवर्क की पहचान हटा दी गई है।",
    ja: "PC のラベル番号を除き、シリアル番号とハードウェア・ネットワークの識別子は省略しました。",
    ko: "PC 라벨 번호를 제외한 일련번호와 하드웨어·네트워크 식별자는 뺐습니다." },
};
const holes = s => (s.match(/\{\d+\}/g) || []).sort().join();
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) {
    if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k);
    if (holes(k) !== holes(v[lang])) throw new Error('lacunas ' + lang + ': ' + k);
    cur[k] = v[lang];
  }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
