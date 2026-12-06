// Componentes do passo 1.3 (5 Dez 2026): Visual C++ 2005–2013 que faltarem, relatório e confirmação da etapa 1.
// Grava em extra/<lang>.json E direto em ../<lang>.json (o merge.js não roda sem a pasta out/).
const fs = require('fs');
const path = require('path');
const T = {
  "1 componente instalado (fica no PC; o Desfazer não remove).": { en: "1 component installed (it stays on the PC; Undo doesn't remove it).", es: "1 componente instalado (queda en el PC; Deshacer no lo quita).", hi: "1 कंपोनेंट इंस्टॉल हुआ (यह PC पर रहेगा; पूर्ववत करें इसे नहीं हटाता)।", ja: "1 個のコンポーネントをインストールしました (PC に残り、「元に戻す」では削除されません)。", ko: "구성 요소 1개를 설치했습니다(PC에 남으며 되돌리기로 제거되지 않습니다)." },
  "{0} componentes instalados (ficam no PC; o Desfazer não remove).": { en: "{0} components installed (they stay on the PC; Undo doesn't remove them).", es: "{0} componentes instalados (quedan en el PC; Deshacer no los quita).", hi: "{0} कंपोनेंट इंस्टॉल हुए (ये PC पर रहेंगे; पूर्ववत करें इन्हें नहीं हटाता)।", ja: "{0} 個のコンポーネントをインストールしました (PC に残り、「元に戻す」では削除されません)。", ko: "구성 요소 {0}개를 설치했습니다(PC에 남으며 되돌리기로 제거되지 않습니다)." },
  "1 componente não instalado.": { en: "1 component not installed.", es: "1 componente no instalado.", hi: "1 कंपोनेंट इंस्टॉल नहीं हुआ।", ja: "1 個のコンポーネントはインストールしていません。", ko: "구성 요소 1개를 설치하지 않았습니다." },
  "{0} componentes não instalados.": { en: "{0} components not installed.", es: "{0} componentes no instalados.", hi: "{0} कंपोनेंट इंस्टॉल नहीं हुए।", ja: "{0} 個のコンポーネントはインストールしていません。", ko: "구성 요소 {0}개를 설치하지 않았습니다." },
  "Componentes que faltarem (Visual C++ e DirectX) são instalados e ficam no PC.": { en: "Missing components (Visual C++ and DirectX) are installed and stay on the PC.", es: "Los componentes que falten (Visual C++ y DirectX) se instalan y quedan en el PC.", hi: "जो कंपोनेंट मौजूद नहीं हैं (Visual C++ और DirectX), वे इंस्टॉल होते हैं और PC पर रहते हैं।", ja: "不足しているコンポーネント (Visual C++ と DirectX) はインストールされ、PC に残ります。", ko: "없는 구성 요소(Visual C++ 및 DirectX)는 설치되며 PC에 남습니다." },
  "Sumiu depois que o winget instalou {0}; para reinstalar, desfaça em Restauração e rode a etapa 1 de novo.": { en: "It disappeared after winget installed {0}; to reinstall it, undo in Restore and run step 1 again.", es: "Desapareció después de que winget instaló {0}; para reinstalarlo, deshaz en Restauración y ejecuta la etapa 1 de nuevo.", hi: "winget के {0} इंस्टॉल करने के बाद यह गायब हो गया; इसे फिर से इंस्टॉल करने के लिए पुनर्स्थापना में पूर्ववत करें और चरण 1 दोबारा चलाएँ।", ja: "winget が {0} をインストールした後に消えました。再インストールするには、「復元」で元に戻してからステップ 1 をもう一度実行してください。", ko: "winget이 {0}을(를) 설치한 뒤 사라졌습니다. 다시 설치하려면 복원에서 되돌린 다음 1단계를 다시 실행하세요." },
  "O winget não respondeu a tempo; o componente não foi instalado.": { en: "winget didn't respond in time; the component was not installed.", es: "winget no respondió a tiempo; el componente no se instaló.", hi: "winget ने समय पर जवाब नहीं दिया; कंपोनेंट इंस्टॉल नहीं हुआ।", ja: "winget が時間内に応答しませんでした。コンポーネントはインストールされていません。", ko: "winget이 제시간에 응답하지 않았습니다. 구성 요소가 설치되지 않았습니다." },
  "1 componente seria instalado.": { en: "1 component would be installed.", es: "1 componente se instalaría.", hi: "1 कंपोनेंट इंस्टॉल किया जाता।", ja: "1 個のコンポーネントがインストールされる予定です。", ko: "구성 요소 1개가 설치될 예정입니다." },
  "{0} componentes seriam instalados.": { en: "{0} components would be installed.", es: "{0} componentes se instalarían.", hi: "{0} कंपोनेंट इंस्टॉल किए जाते।", ja: "{0} 個のコンポーネントがインストールされる予定です。", ko: "구성 요소 {0}개가 설치될 예정입니다." },
};
// Textos trocados nesta rodada (o remédio antigo não existia na tela depois da etapa 1).
const REMOVED = ["Sumiu depois que o winget instalou {0}; rode a etapa 1 de novo para reinstalar."];
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  for (const file of [path.join(__dirname, 'extra', lang + '.json'), path.join(__dirname, '..', lang + '.json')]) {
    const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
    for (const k of REMOVED) delete cur[k];
    for (const [k, v] of Object.entries(T)) { if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k); cur[k] = v[lang]; }
    const compact = file.endsWith(path.join('fontes', 'extra', lang + '.json')) ? 1 : 0;
    fs.writeFileSync(file, JSON.stringify(cur, null, compact), 'utf8');
  }
}
console.log(Object.keys(T).length + ' textos');
