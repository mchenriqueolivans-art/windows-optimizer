// Prioridade do jogo (3 Dez 2026): Modo de Jogo sobe Normal → Acima do normal; etapa 2 pega o pacote inteiro e liga
// "jogos em janela" por jogo. Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Prioridade do jogo: Normal sobe para Acima do normal; Alta fica como está.": { en: "Game priority: Normal goes up to Above normal; High stays as it is.", es: "Prioridad del juego: Normal sube a Superior a lo normal; Alta se queda igual.", hi: "गेम की प्राथमिकता: सामान्य से सामान्य से ऊपर हो जाती है; उच्च वैसी ही रहती है।", ja: "ゲームの優先度: 通常は「通常以上」に上がり、「高」はそのままです。", ko: "게임 우선순위: 보통은 보통 초과로 올라가고, 높음은 그대로 유지됩니다." },
  "Quando o jogo abrir, a prioridade sobe para Acima do normal (se estiver Normal).": { en: "When the game opens, its priority goes up to Above normal (if it's Normal).", es: "Cuando el juego se abra, la prioridad sube a Superior a lo normal (si está en Normal).", hi: "गेम खुलने पर उसकी प्राथमिकता सामान्य से ऊपर हो जाएगी (अगर सामान्य है)।", ja: "ゲームが起動すると、優先度が「通常以上」に上がります (「通常」の場合)。", ko: "게임이 열리면 우선순위가 보통 초과로 올라갑니다(보통일 때)." },
  "Prioridade do jogo: Normal → Acima do normal.": { en: "Game priority: Normal → Above normal.", es: "Prioridad del juego: Normal → Superior a lo normal.", hi: "गेम की प्राथमिकता: सामान्य → सामान्य से ऊपर।", ja: "ゲームの優先度: 通常 → 通常以上。", ko: "게임 우선순위: 보통 → 보통 초과." },
  "Prioridade do jogo já estava alta: mantida.": { en: "Game priority was already high: kept.", es: "La prioridad del juego ya era alta: se mantuvo.", hi: "गेम की प्राथमिकता पहले से उच्च थी: वैसी ही रखी गई।", ja: "ゲームの優先度はすでに高く、そのままにしました。", ko: "게임 우선순위가 이미 높아서 그대로 두었습니다." },
  "O anti-cheat não deixou mudar a prioridade com o jogo aberto. A prioridade alta da etapa 2 vale quando o jogo abre.": { en: "The anti-cheat didn't allow changing the priority while the game is open. The high priority from step 2 applies when the game opens.", es: "El anti-cheat no dejó cambiar la prioridad con el juego abierto. La prioridad alta de la etapa 2 se aplica cuando el juego se abre.", hi: "गेम खुला होने पर एंटी-चीट ने प्राथमिकता बदलने नहीं दी। चरण 2 की उच्च प्राथमिकता गेम खुलते समय लागू होती है।", ja: "ゲーム起動中はアンチチートが優先度の変更を許可しませんでした。ステップ 2 の「高」優先度はゲーム起動時に適用されます。", ko: "게임이 열려 있는 동안 안티치트가 우선순위 변경을 막았습니다. 2단계의 높음 우선순위는 게임이 열릴 때 적용됩니다." },
  "Jogos em janela · {0}": { en: "Windowed games · {0}", es: "Juegos en ventana · {0}", hi: "विंडो में गेम · {0}", ja: "ウィンドウ表示のゲーム · {0}", ko: "창 모드 게임 · {0}" },
  "Cliente da Riot, anti-cheat, Java ou nome genérico: prioridade nunca é forçada.": { en: "Riot Client, anti-cheat, Java or generic name: priority is never forced.", es: "Cliente de Riot, anti-cheat, Java o nombre genérico: la prioridad nunca se fuerza.", hi: "Riot Client, एंटी-चीट, Java या सामान्य नाम: प्राथमिकता कभी ज़बरदस्ती नहीं बदली जाती।", ja: "Riot クライアント、アンチチート、Java、または一般的な名前: 優先度は強制しません。", ko: "Riot 클라이언트, 안티치트, Java 또는 일반적인 이름: 우선순위를 강제로 바꾸지 않습니다." },
  "Clique em Modo de Jogo, no menu ao lado.": { en: "Click Game Mode in the side menu.", es: "Haz clic en Modo Juego, en el menú lateral.", hi: "साइड मेनू में गेम मोड पर क्लिक करें।", ja: "サイドメニューの「ゲームモード」をクリックしてください。", ko: "옆 메뉴에서 게임 모드를 클릭하세요." },
  "As 2 etapas estão concluídas{0}. Clique em Modo de Jogo, no menu ao lado.": { en: "Both steps are complete{0}. Click Game Mode in the side menu.", es: "Las 2 etapas están completas{0}. Haz clic en Modo Juego, en el menú lateral.", hi: "दोनों चरण पूरे हो गए{0}। साइड मेनू में गेम मोड पर क्लिक करें।", ja: "2 つのステップが完了しました{0}。サイドメニューの「ゲームモード」をクリックしてください。", ko: "2단계가 모두 완료되었습니다{0}. 옆 메뉴에서 게임 모드를 클릭하세요." },
  "Escolhendo o jogo…": { en: "Choosing the game…", es: "Eligiendo el juego…", hi: "गेम चुना जा रहा है…", ja: "ゲームを選択中…", ko: "게임 선택 중…" },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) { if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k); cur[k] = v[lang]; }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
