// VALORANT no Diagnóstico (Fase 1, 5 Dez 2026): só leitura — trava de FPS, VSync e níveis de gráfico da conta ativa.
// Grava em extra/<lang>.json E direto em ../<lang>.json (o merge.js não roda sem a pasta out/).
const fs = require('fs');
const path = require('path');
const T = {
  "Trava de FPS no VALORANT": { en: "FPS cap in VALORANT", es: "Límite de FPS en VALORANT", hi: "VALORANT में FPS सीमा", ja: "VALORANT の FPS 上限", ko: "VALORANT FPS 제한" },
  "O VALORANT está limitado a {0} FPS e a tela mostra até {1} Hz. Enquanto a trava existir, o jogo não passa de {0} FPS, mesmo otimizado. Se foi de propósito (calor ou bateria do notebook), pode deixar.": {
    en: "VALORANT is capped at {0} FPS and the screen shows up to {1} Hz. While the cap is on, the game won't go above {0} FPS, even when optimized. If you set it on purpose (laptop heat or battery), you can keep it.",
    es: "VALORANT está limitado a {0} FPS y la pantalla muestra hasta {1} Hz. Mientras el límite exista, el juego no pasa de {0} FPS, aunque esté optimizado. Si fue a propósito (calor o batería del portátil), puedes dejarlo.",
    hi: "VALORANT {0} FPS पर सीमित है और स्क्रीन {1} Hz तक दिखाती है। जब तक यह सीमा है, ऑप्टिमाइज़ करने के बाद भी गेम {0} FPS से ऊपर नहीं जाएगा। अगर आपने इसे जानबूझकर लगाया है (लैपटॉप की गर्मी या बैटरी), तो इसे रहने दें।",
    ja: "VALORANT は {0} FPS に制限されていて、画面は最大 {1} Hz です。上限がある間は、最適化してもゲームは {0} FPS を超えません。意図的に設定した場合 (ノート PC の発熱やバッテリー) は、そのままで構いません。",
    ko: "VALORANT가 {0} FPS로 제한되어 있고 화면은 최대 {1} Hz까지 표시합니다. 제한이 있는 동안에는 최적화해도 게임이 {0} FPS를 넘지 않습니다. 일부러 설정했다면(노트북 발열이나 배터리) 그대로 두어도 됩니다." },
  "1) No VALORANT, abra Configurações › Vídeo › Geral. 2) Na opção que limita o FPS sempre, desligue ou suba o limite (por exemplo, para {0}). 3) Saia do jogo pelo menu para ele salvar.": {
    en: "1) In VALORANT, open Settings › Video › General. 2) In the option that always limits FPS, turn it off or raise the limit (for example, to {0}). 3) Quit the game from the menu so it saves.",
    es: "1) En VALORANT, abre Configuración › Video › General. 2) En la opción que limita los FPS siempre, desactívala o sube el límite (por ejemplo, a {0}). 3) Sal del juego desde el menú para que se guarde.",
    hi: "1) VALORANT में Settings › Video › General खोलें। 2) जो विकल्प FPS को हमेशा सीमित करता है, उसे बंद करें या सीमा बढ़ाएँ (जैसे {0})। 3) सेव होने के लिए गेम को मेनू से बंद करें।",
    ja: "1) VALORANT で 設定 › ビデオ › 一般 を開きます。2) FPS を常に制限するオプションをオフにするか、上限を上げます (例: {0})。3) 保存されるように、メニューからゲームを終了します。",
    ko: "1) VALORANT에서 설정 › 비디오 › 일반을 엽니다. 2) FPS를 항상 제한하는 옵션을 끄거나 제한을 올립니다(예: {0}). 3) 저장되도록 메뉴에서 게임을 종료합니다." },
  "VSync ligado no VALORANT": { en: "VSync on in VALORANT", es: "VSync activado en VALORANT", hi: "VALORANT में VSync चालू है", ja: "VALORANT で VSync がオン", ko: "VALORANT에서 VSync 켜짐" },
  "A sincronização vertical (VSync) está ligada: ela segura o FPS na taxa da tela e aumenta o atraso entre o clique e a imagem.": {
    en: "Vertical sync (VSync) is on: it holds FPS at the screen's refresh rate and adds delay between your click and the image.",
    es: "La sincronización vertical (VSync) está activada: fija los FPS en la frecuencia de la pantalla y aumenta el retraso entre el clic y la imagen.",
    hi: "वर्टिकल सिंक (VSync) चालू है: यह FPS को स्क्रीन की रिफ्रेश रेट पर रोकता है और क्लिक और तस्वीर के बीच की देरी बढ़ाता है।",
    ja: "垂直同期 (VSync) がオンです。FPS を画面のリフレッシュレートに抑え、クリックから映像までの遅延が増えます。",
    ko: "수직 동기화(VSync)가 켜져 있습니다. FPS를 화면 주사율에 묶고 클릭과 화면 사이의 지연을 늘립니다." },
  "1) No VALORANT, abra Configurações › Vídeo › Qualidade dos gráficos. 2) Desligue a sincronização vertical (VSync). 3) Saia do jogo pelo menu para ele salvar.": {
    en: "1) In VALORANT, open Settings › Video › Graphics Quality. 2) Turn off vertical sync (VSync). 3) Quit the game from the menu so it saves.",
    es: "1) En VALORANT, abre Configuración › Video › Calidad de gráficos. 2) Desactiva la sincronización vertical (VSync). 3) Sal del juego desde el menú para que se guarde.",
    hi: "1) VALORANT में Settings › Video › Graphics Quality खोलें। 2) वर्टिकल सिंक (VSync) बंद करें। 3) सेव होने के लिए गेम को मेनू से बंद करें।",
    ja: "1) VALORANT で 設定 › ビデオ › グラフィック品質 を開きます。2) 垂直同期 (VSync) をオフにします。3) 保存されるように、メニューからゲームを終了します。",
    ko: "1) VALORANT에서 설정 › 비디오 › 그래픽 품질을 엽니다. 2) 수직 동기화(VSync)를 끕니다. 3) 저장되도록 메뉴에서 게임을 종료합니다." },
  "Gráficos do VALORANT": { en: "VALORANT graphics", es: "Gráficos de VALORANT", hi: "VALORANT ग्राफ़िक्स", ja: "VALORANT のグラフィック", ko: "VALORANT 그래픽" },
  "Grupos de gráfico: {0} em baixo, {1} em médio, {2} em alto ou mais.": {
    en: "Graphics groups: {0} on low, {1} on medium, {2} on high or above.",
    es: "Grupos de gráficos: {0} en bajo, {1} en medio, {2} en alto o más.",
    hi: "ग्राफ़िक्स समूह: {0} लो पर, {1} मीडियम पर, {2} हाई या उससे ऊपर।",
    ja: "グラフィックのグループ: 低 {0}、中 {1}、高以上 {2}。",
    ko: "그래픽 그룹: 낮음 {0}개, 중간 {1}개, 높음 이상 {2}개." },
  "Conta usada por último ({0} neste PC). O Hermes só lê; nada muda no jogo.": {
    en: "Account used last ({0} on this PC). Hermes only reads; nothing changes in the game.",
    es: "Cuenta usada por última vez ({0} en este PC). Hermes solo lee; nada cambia en el juego.",
    hi: "आख़िरी बार इस्तेमाल हुआ अकाउंट (इस PC पर {0})। Hermes सिर्फ़ पढ़ता है; गेम में कुछ नहीं बदलता।",
    ja: "最後に使ったアカウント (この PC に {0} 個)。Hermes は読み取るだけで、ゲームは何も変わりません。",
    ko: "마지막으로 사용한 계정(이 PC에 {0}개). Hermes는 읽기만 하며 게임에서 바뀌는 것은 없습니다." },
  "O Hermes só lê este arquivo; nada muda no jogo.": {
    en: "Hermes only reads this file; nothing changes in the game.",
    es: "Hermes solo lee este archivo; nada cambia en el juego.",
    hi: "Hermes सिर्फ़ यह फ़ाइल पढ़ता है; गेम में कुछ नहीं बदलता।",
    ja: "Hermes はこのファイルを読み取るだけです。ゲームは何も変わりません。",
    ko: "Hermes는 이 파일을 읽기만 합니다. 게임에서 바뀌는 것은 없습니다." },
  "Configurações do VALORANT travadas": { en: "VALORANT settings locked", es: "Configuración de VALORANT bloqueada", hi: "VALORANT सेटिंग्स लॉक हैं", ja: "VALORANT の設定がロックされています", ko: "VALORANT 설정 잠김" },
  "O arquivo de configurações da conta está como somente leitura: o jogo não consegue salvar nele o que você muda no menu. Tem jogador que trava de propósito para nada mudar; se foi o seu caso, pode deixar.": {
    en: "The account's settings file is read-only: the game can't save the changes you make in the menu to it. Some players lock it on purpose so nothing changes; if that was you, you can keep it.",
    es: "El archivo de configuración de la cuenta es de solo lectura: el juego no puede guardar en él lo que cambias en el menú. Hay jugadores que lo bloquean a propósito para que nada cambie; si fue tu caso, puedes dejarlo.",
    hi: "अकाउंट की सेटिंग्स फ़ाइल सिर्फ़ पढ़ने के लिए है: मेनू में किए गए बदलाव गेम इसमें सेव नहीं कर पाता। कुछ खिलाड़ी इसे जानबूझकर लॉक करते हैं ताकि कुछ न बदले; अगर आपने ऐसा किया है, तो इसे रहने दें।",
    ja: "アカウントの設定ファイルが読み取り専用です。メニューで変更した内容をゲームが保存できません。何も変わらないように意図的にロックするプレイヤーもいます。あなたがそうした場合は、そのままで構いません。",
    ko: "계정의 설정 파일이 읽기 전용입니다. 메뉴에서 바꾼 내용을 게임이 저장할 수 없습니다. 아무것도 바뀌지 않도록 일부러 잠그는 플레이어도 있습니다. 직접 그렇게 했다면 그대로 두어도 됩니다." },
  "1) Abra a pasta %LOCALAPPDATA%\\VALORANT\\Saved\\Config e entre na pasta da sua conta › WindowsClient. 2) Clique com o botão direito em GameUserSettings.ini › Propriedades. 3) Desmarque \"Somente leitura\" e clique em OK.": {
    en: "1) Open the folder %LOCALAPPDATA%\\VALORANT\\Saved\\Config and go into your account's folder › WindowsClient. 2) Right-click GameUserSettings.ini › Properties. 3) Uncheck \"Read-only\" and click OK.",
    es: "1) Abre la carpeta %LOCALAPPDATA%\\VALORANT\\Saved\\Config y entra en la carpeta de tu cuenta › WindowsClient. 2) Haz clic derecho en GameUserSettings.ini › Propiedades. 3) Desmarca \"Solo lectura\" y haz clic en Aceptar.",
    hi: "1) %LOCALAPPDATA%\\VALORANT\\Saved\\Config फ़ोल्डर खोलें और अपने अकाउंट के फ़ोल्डर › WindowsClient में जाएँ। 2) GameUserSettings.ini पर राइट-क्लिक करें › Properties। 3) \"Read-only\" का निशान हटाएँ और OK पर क्लिक करें।",
    ja: "1) %LOCALAPPDATA%\\VALORANT\\Saved\\Config フォルダーを開き、自分のアカウントのフォルダー › WindowsClient に入ります。2) GameUserSettings.ini を右クリック › プロパティ。3) 「読み取り専用」のチェックを外して OK をクリックします。",
    ko: "1) %LOCALAPPDATA%\\VALORANT\\Saved\\Config 폴더를 열고 내 계정 폴더 › WindowsClient로 들어갑니다. 2) GameUserSettings.ini를 마우스 오른쪽 버튼으로 클릭 › 속성. 3) \"읽기 전용\" 체크를 해제하고 확인을 클릭합니다." },
};
// Trocados depois da revisão de 5 Dez 2026 (linhas cortadas na lista "conferido").
const REMOVED = ["Lido da conta usada por último ({0} contas neste PC).", "O arquivo de configurações está como somente leitura: o jogo não consegue salvar nele o que você muda no menu.", "O Hermes só lê este arquivo; nada foi mudado no jogo."];
// Primeira gravação deste passo saiu sem as barras do caminho.
for (const lang of ["en", "es", "hi", "ja", "ko"]) for (const f of [path.join(__dirname, "extra", lang + ".json"), path.join(__dirname, "..", lang + ".json")]) {
  const cur = JSON.parse(fs.readFileSync(f, "utf8"));
  for (const k of Object.keys(cur)) if (k.includes("%LOCALAPPDATA%VALORANTSavedConfig")) delete cur[k];
  fs.writeFileSync(f, JSON.stringify(cur, null, f.endsWith(path.join("fontes", "extra", lang + ".json")) ? 1 : 0), "utf8");
}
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
