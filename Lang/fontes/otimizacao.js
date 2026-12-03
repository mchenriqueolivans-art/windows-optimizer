// Otimização inteligente (3 Dez 2026): correções de um clique do Diagnóstico, achados novos e ajustes sob medida.
// Junta em extra/<lang>.json. Depois: node merge.js en es hi ja ko
const fs = require('fs');
const T = {
  // ---- Achados novos ----
  "Gravação em segundo plano ligada": { en: "Background recording is on", es: "Grabación en segundo plano activada", hi: "बैकग्राउंड रिकॉर्डिंग चालू है", ja: "バックグラウンド録画がオンです", ko: "백그라운드 녹화가 켜져 있음" },
  "A Barra de Jogo do Windows grava os últimos minutos o tempo todo enquanto você joga. A placa de vídeo e o disco trabalham sem parar e isso custa FPS.": {
    en: "The Windows Game Bar keeps recording the last few minutes the whole time you play. The graphics card and the disk work non-stop, and that costs FPS.",
    es: "La Barra de juegos de Windows graba los últimos minutos todo el tiempo mientras juegas. La tarjeta de video y el disco trabajan sin parar y eso cuesta FPS.",
    hi: "आप जब तक खेलते हैं, Windows गेम बार पिछले कुछ मिनट लगातार रिकॉर्ड करता रहता है। ग्राफ़िक्स कार्ड और डिस्क बिना रुके काम करते हैं और इससे FPS घटता है।",
    ja: "Windows のゲーム バーがプレイ中ずっと直前の数分間を録画し続けています。グラフィックス カードとディスクが休みなく動き、FPS が下がります。",
    ko: "Windows 게임 바가 게임하는 내내 마지막 몇 분을 계속 녹화합니다. 그래픽 카드와 디스크가 쉬지 않고 일해서 FPS가 떨어집니다." },
  "Gravação em segundo plano": { en: "Background recording", es: "Grabación en segundo plano", hi: "बैकग्राउंड रिकॉर्डिंग", ja: "バックグラウンド録画", ko: "백그라운드 녹화" },
  "Desligada: a Barra de Jogo não grava o jogo sem você pedir.": {
    en: "Off: the Game Bar doesn't record your game unless you ask.", es: "Desactivada: la Barra de juegos no graba el juego sin que lo pidas.",
    hi: "बंद: आपके कहे बिना गेम बार गेम रिकॉर्ड नहीं करता।", ja: "オフ: 指示しない限り、ゲーム バーはゲームを録画しません。", ko: "꺼짐: 요청하지 않으면 게임 바가 게임을 녹화하지 않습니다." },
  "Abra Configurações › Jogos › Capturas e desligue \"Gravar o que aconteceu\".": {
    en: "Open Settings › Gaming › Captures and turn off \"Record what happened\".", es: "Abre Configuración › Juegos › Capturas y desactiva \"Grabar lo que pasó\".",
    hi: "सेटिंग्स › गेमिंग › कैप्चर खोलें और \"जो हुआ उसे रिकॉर्ड करें\" बंद करें।", ja: "設定 › ゲーム › キャプチャを開き、「直前の操作を録画する」をオフにします。", ko: "설정 › 게임 › 캡처를 열고 \"발생한 내용 녹화\"를 끕니다." },
  "Plano de energia em economia": { en: "Power plan on power saver", es: "Plan de energía en ahorro", hi: "पावर प्लान बचत मोड में", ja: "電源プランが省電力", ko: "전원 계획이 절전 모드" },
  "O Windows está no plano \"Economia de energia\": o processador e a placa de vídeo ficam limitados mesmo na tomada, e os jogos rodam com menos FPS.": {
    en: "Windows is on the \"Power saver\" plan: the processor and graphics card stay limited even when plugged in, and games run at lower FPS.",
    es: "Windows está en el plan \"Economizador\": el procesador y la tarjeta de video quedan limitados incluso enchufados, y los juegos corren con menos FPS.",
    hi: "Windows \"पावर सेवर\" प्लान पर है: प्लग इन होने पर भी प्रोसेसर और ग्राफ़िक्स कार्ड सीमित रहते हैं, और गेम कम FPS पर चलते हैं।",
    ja: "Windows が「省電力」プランになっています。電源につないでいてもプロセッサとグラフィックス カードが制限され、ゲームの FPS が下がります。",
    ko: "Windows가 \"절전\" 계획을 쓰고 있습니다. 전원에 연결해도 프로세서와 그래픽 카드가 제한되어 게임 FPS가 떨어집니다." },
  "Abra Painel de Controle › Opções de Energia e escolha \"Equilibrado\" (ou rode a otimização do Hermes).": {
    en: "Open Control Panel › Power Options and choose \"Balanced\" (or run the Hermes optimization).", es: "Abre Panel de control › Opciones de energía y elige \"Equilibrado\" (o ejecuta la optimización de Hermes).",
    hi: "कंट्रोल पैनल › पावर ऑप्शंस खोलें और \"संतुलित\" चुनें (या Hermes ऑप्टिमाइज़ेशन चलाएँ)।", ja: "コントロール パネル › 電源オプションを開き、「バランス」を選びます (または Hermes の最適化を実行します)。", ko: "제어판 › 전원 옵션을 열고 \"균형 조정\"을 고릅니다(또는 Hermes 최적화를 실행합니다)." },

  // ---- O que cada correção muda ----
  "O monitor passa para a maior taxa que ele aceita nesta resolução. A tela pode piscar uma vez.": {
    en: "The monitor switches to the highest refresh rate it accepts at this resolution. The screen may blink once.", es: "El monitor pasa a la tasa más alta que acepta en esta resolución. La pantalla puede parpadear una vez.",
    hi: "मॉनिटर इस रेज़ोल्यूशन पर सबसे ऊँचा रिफ़्रेश रेट ले लेगा। स्क्रीन एक बार झपक सकती है।", ja: "モニターをこの解像度で使える最高のリフレッシュ レートにします。画面が一度点滅することがあります。", ko: "모니터를 이 해상도에서 가능한 가장 높은 주사율로 바꿉니다. 화면이 한 번 깜박일 수 있습니다." },
  "Desliga \"Aprimorar precisão do ponteiro\": o mesmo movimento do mouse anda sempre a mesma distância.": {
    en: "Turns off \"Enhance pointer precision\": the same mouse movement always travels the same distance.", es: "Desactiva \"Mejorar la precisión del puntero\": el mismo movimiento del mouse recorre siempre la misma distancia.",
    hi: "\"पॉइंटर की सटीकता बढ़ाएँ\" बंद करता है: माउस की एक जैसी हरकत हमेशा उतनी ही दूरी तय करती है।", ja: "「ポインターの精度を高める」をオフにします。同じマウスの動きで常に同じ距離だけ動きます。", ko: "\"포인터 정확도 향상\"을 끕니다. 같은 마우스 움직임은 항상 같은 거리를 이동합니다." },
  "Desliga as Teclas de Filtragem: o teclado volta a aceitar toques rápidos e repetidos.": {
    en: "Turns off Filter Keys: the keyboard accepts fast and repeated presses again.", es: "Desactiva las Teclas filtro: el teclado vuelve a aceptar pulsaciones rápidas y repetidas.",
    hi: "फ़िल्टर कीज़ बंद करता है: कीबोर्ड फिर से तेज़ और बार-बार दबाने को स्वीकार करेगा।", ja: "フィルター キーをオフにします。キーボードが素早い連続入力を再び受け付けます。", ko: "필터 키를 끕니다. 키보드가 빠르고 반복된 입력을 다시 받아들입니다." },
  "Desliga os atalhos que abrem janelas no meio do jogo (Shift 5 vezes e segurar o Shift direito). As funções continuam disponíveis nas Configurações.": {
    en: "Turns off the shortcuts that open windows mid-game (Shift 5 times and holding the right Shift). The features stay available in Settings.",
    es: "Desactiva los atajos que abren ventanas en medio del juego (Shift 5 veces y mantener el Shift derecho). Las funciones siguen disponibles en Configuración.",
    hi: "गेम के बीच विंडो खोलने वाले शॉर्टकट बंद करता है (Shift 5 बार और दायाँ Shift दबाए रखना)। ये सुविधाएँ सेटिंग्स में मौजूद रहती हैं।",
    ja: "ゲーム中にウィンドウを開くショートカット (Shift 5 回、右 Shift の長押し) をオフにします。機能自体は設定から引き続き使えます。",
    ko: "게임 중에 창을 여는 단축키(Shift 5번, 오른쪽 Shift 길게 누르기)를 끕니다. 기능 자체는 설정에서 계속 쓸 수 있습니다." },
  "Desliga a gravação em segundo plano da Barra de Jogo. Gravar e capturar na hora (Win + Alt + R) continuam funcionando.": {
    en: "Turns off the Game Bar background recording. Recording and capturing on demand (Win + Alt + R) keep working.", es: "Desactiva la grabación en segundo plano de la Barra de juegos. Grabar y capturar al momento (Win + Alt + R) siguen funcionando.",
    hi: "गेम बार की बैकग्राउंड रिकॉर्डिंग बंद करता है। ज़रूरत पर रिकॉर्ड और कैप्चर (Win + Alt + R) काम करते रहेंगे।", ja: "ゲーム バーのバックグラウンド録画をオフにします。その場での録画やキャプチャ (Win + Alt + R) は引き続き使えます。", ko: "게임 바의 백그라운드 녹화를 끕니다. 필요할 때 녹화·캡처(Win + Alt + R)는 계속 됩니다." },
  "Troca o plano \"Economia de energia\" pelo \"Equilibrado\", o padrão do Windows.": {
    en: "Switches the \"Power saver\" plan to \"Balanced\", the Windows default.", es: "Cambia el plan \"Economizador\" por \"Equilibrado\", el predeterminado de Windows.",
    hi: "\"पावर सेवर\" प्लान को Windows के डिफ़ॉल्ट \"संतुलित\" से बदलता है।", ja: "「省電力」プランを Windows 標準の「バランス」に切り替えます。", ko: "\"절전\" 계획을 Windows 기본값인 \"균형 조정\"으로 바꿉니다." },
  "O valor de antes fica guardado: dá para desfazer em Restauração.": {
    en: "The previous value is saved: you can undo it in Restore.", es: "El valor anterior queda guardado: se puede deshacer en Restauración.",
    hi: "पहले वाला मान सहेजा रहता है: इसे रीस्टोर में वापस किया जा सकता है।", ja: "元の値は保存されます。「復元」で元に戻せます。", ko: "이전 값이 저장됩니다. 복원에서 되돌릴 수 있습니다." },
  "Modo teste: nada é alterado.": { en: "Test mode: nothing is changed.", es: "Modo de prueba: no se cambia nada.", hi: "टेस्ट मोड: कुछ भी नहीं बदला जाता।", ja: "テスト モード: 何も変更しません。", ko: "테스트 모드: 아무것도 바꾸지 않습니다." },
  "Não deu para guardar o valor de antes.": { en: "Couldn't save the previous value.", es: "No se pudo guardar el valor anterior.", hi: "पहले वाला मान सहेजा नहीं जा सका।", ja: "元の値を保存できませんでした。", ko: "이전 값을 저장하지 못했습니다." },

  // ---- Resultado ----
  "Corrigido": { en: "Fixed", es: "Corregido", hi: "ठीक किया गया", ja: "修正しました", ko: "수정됨" },
  "Não corrigido": { en: "Not fixed", es: "No corregido", hi: "ठीक नहीं हुआ", ja: "修正できませんでした", ko: "수정되지 않음" },
  "Correções desfeitas": { en: "Fixes undone", es: "Correcciones deshechas", hi: "सुधार वापस किए गए", ja: "修正を元に戻しました", ko: "수정을 되돌림" },
  "Desfazer correções": { en: "Undo fixes", es: "Deshacer correcciones", hi: "सुधार वापस करें", ja: "修正を元に戻す", ko: "수정 되돌리기" },
  "Desfazer correções do Diagnóstico": { en: "Undo Diagnostics fixes", es: "Deshacer correcciones del Diagnóstico", hi: "डायग्नोस्टिक्स के सुधार वापस करें", ja: "診断の修正を元に戻す", ko: "진단 수정 되돌리기" },
  "1 correção feita pelo Diagnóstico volta como estava.": { en: "1 fix made by Diagnostics goes back to how it was.", es: "1 corrección hecha por el Diagnóstico vuelve a como estaba.", hi: "डायग्नोस्टिक्स का 1 सुधार पहले जैसा हो जाएगा।", ja: "診断による 1 件の修正を元に戻します。", ko: "진단이 한 수정 1개를 원래대로 되돌립니다." },
  "{0} correções feitas pelo Diagnóstico voltam como estavam.": { en: "{0} fixes made by Diagnostics go back to how they were.", es: "{0} correcciones hechas por el Diagnóstico vuelven a como estaban.", hi: "डायग्नोस्टिक्स के {0} सुधार पहले जैसे हो जाएँगे।", ja: "診断による {0} 件の修正を元に戻します。", ko: "진단이 한 수정 {0}개를 원래대로 되돌립니다." },
  "Monitor, mouse, teclado, gravação e plano de energia voltam aos valores de antes das correções do Diagnóstico.": {
    en: "Monitor, mouse, keyboard, recording and power plan go back to the values from before the Diagnostics fixes.", es: "Monitor, mouse, teclado, grabación y plan de energía vuelven a los valores de antes de las correcciones del Diagnóstico.",
    hi: "मॉनिटर, माउस, कीबोर्ड, रिकॉर्डिंग और पावर प्लान डायग्नोस्टिक्स के सुधार से पहले वाले मानों पर लौट आएँगे।", ja: "モニター、マウス、キーボード、録画、電源プランを診断で修正する前の値に戻します。", ko: "모니터, 마우스, 키보드, 녹화, 전원 계획을 진단 수정 전 값으로 되돌립니다." },
  "O monitor já está na taxa máxima.": { en: "The monitor is already at its highest refresh rate.", es: "El monitor ya está en la tasa máxima.", hi: "मॉनिटर पहले से सबसे ऊँचे रिफ़्रेश रेट पर है।", ja: "モニターはすでに最高のリフレッシュ レートです。", ko: "모니터가 이미 최고 주사율입니다." },
  "O monitor não aceitou {0} Hz. Confira o cabo (DisplayPort ou HDMI 2.0+) e o driver de vídeo.": {
    en: "The monitor didn't accept {0} Hz. Check the cable (DisplayPort or HDMI 2.0+) and the graphics driver.", es: "El monitor no aceptó {0} Hz. Revisa el cable (DisplayPort o HDMI 2.0+) y el driver de video.",
    hi: "मॉनिटर ने {0} Hz स्वीकार नहीं किया। केबल (DisplayPort या HDMI 2.0+) और ग्राफ़िक्स ड्राइवर जाँचें।", ja: "モニターが {0} Hz を受け付けませんでした。ケーブル (DisplayPort または HDMI 2.0 以上) とグラフィックス ドライバーを確認してください。", ko: "모니터가 {0} Hz를 받아들이지 않았습니다. 케이블(DisplayPort 또는 HDMI 2.0+)과 그래픽 드라이버를 확인하세요." },
  "Monitor agora em {0} Hz (antes {1} Hz).": { en: "Monitor now at {0} Hz (was {1} Hz).", es: "Monitor ahora a {0} Hz (antes {1} Hz).", hi: "मॉनिटर अब {0} Hz पर है (पहले {1} Hz)।", ja: "モニターは {0} Hz になりました (以前は {1} Hz)。", ko: "모니터가 이제 {0} Hz입니다(이전 {1} Hz)." },
  "O Windows aceitou, mas o monitor continua em {0} Hz.": { en: "Windows accepted it, but the monitor is still at {0} Hz.", es: "Windows lo aceptó, pero el monitor sigue a {0} Hz.", hi: "Windows ने स्वीकार किया, पर मॉनिटर अब भी {0} Hz पर है।", ja: "Windows は受け付けましたが、モニターは {0} Hz のままです。", ko: "Windows는 받아들였지만 모니터는 여전히 {0} Hz입니다." },
  "Monitor de volta a {0} Hz.": { en: "Monitor back to {0} Hz.", es: "Monitor de vuelta a {0} Hz.", hi: "मॉनिटर वापस {0} Hz पर।", ja: "モニターを {0} Hz に戻しました。", ko: "모니터를 {0} Hz로 되돌렸습니다." },
  "O monitor não aceitou voltar à taxa de antes.": { en: "The monitor didn't accept going back to the previous rate.", es: "El monitor no aceptó volver a la tasa anterior.", hi: "मॉनिटर ने पहले वाले रेट पर लौटना स्वीकार नहीं किया।", ja: "モニターが以前のレートに戻すのを受け付けませんでした。", ko: "모니터가 이전 주사율로 돌아가는 것을 받아들이지 않았습니다." },
  "O Windows não deixou ler o mouse.": { en: "Windows didn't allow reading the mouse settings.", es: "Windows no permitió leer el mouse.", hi: "Windows ने माउस की सेटिंग पढ़ने नहीं दी।", ja: "Windows がマウスの設定を読み取らせませんでした。", ko: "Windows가 마우스 설정을 읽지 못하게 했습니다." },
  "A aceleração do mouse já estava desligada.": { en: "Mouse acceleration was already off.", es: "La aceleración del mouse ya estaba desactivada.", hi: "माउस एक्सेलेरेशन पहले से बंद था।", ja: "マウスの加速はすでにオフでした。", ko: "마우스 가속이 이미 꺼져 있었습니다." },
  "O Windows recusou a configuração do mouse.": { en: "Windows refused the mouse setting.", es: "Windows rechazó la configuración del mouse.", hi: "Windows ने माउस की सेटिंग अस्वीकार कर दी।", ja: "Windows がマウスの設定を拒否しました。", ko: "Windows가 마우스 설정을 거부했습니다." },
  "Aceleração do mouse desligada: a mira fica 1:1.": { en: "Mouse acceleration off: your aim is 1:1.", es: "Aceleración del mouse desactivada: la mira queda 1:1.", hi: "माउस एक्सेलेरेशन बंद: निशाना 1:1 रहेगा।", ja: "マウスの加速をオフにしました。エイムが 1:1 になります。", ko: "마우스 가속을 껐습니다. 조준이 1:1이 됩니다." },
  "O Windows não desligou a aceleração.": { en: "Windows didn't turn off acceleration.", es: "Windows no desactivó la aceleración.", hi: "Windows ने एक्सेलेरेशन बंद नहीं किया।", ja: "Windows が加速をオフにしませんでした。", ko: "Windows가 가속을 끄지 않았습니다." },
  "Aceleração do mouse de volta como estava.": { en: "Mouse acceleration back to how it was.", es: "Aceleración del mouse de vuelta como estaba.", hi: "माउस एक्सेलेरेशन पहले जैसा कर दिया गया।", ja: "マウスの加速を元に戻しました。", ko: "마우스 가속을 원래대로 되돌렸습니다." },
  "As Teclas de Filtragem já estavam desligadas.": { en: "Filter Keys were already off.", es: "Las Teclas filtro ya estaban desactivadas.", hi: "फ़िल्टर कीज़ पहले से बंद थीं।", ja: "フィルター キーはすでにオフでした。", ko: "필터 키가 이미 꺼져 있었습니다." },
  "Teclas de Filtragem desligadas: o teclado aceita toques rápidos de novo.": { en: "Filter Keys off: the keyboard accepts fast presses again.", es: "Teclas filtro desactivadas: el teclado acepta pulsaciones rápidas de nuevo.", hi: "फ़िल्टर कीज़ बंद: कीबोर्ड फिर से तेज़ दबाना स्वीकार करता है।", ja: "フィルター キーをオフにしました。素早い入力を再び受け付けます。", ko: "필터 키를 껐습니다. 키보드가 다시 빠른 입력을 받습니다." },
  "O Windows não desligou as Teclas de Filtragem.": { en: "Windows didn't turn off Filter Keys.", es: "Windows no desactivó las Teclas filtro.", hi: "Windows ने फ़िल्टर कीज़ बंद नहीं कीं।", ja: "Windows がフィルター キーをオフにしませんでした。", ko: "Windows가 필터 키를 끄지 않았습니다." },
  "Teclas de Filtragem de volta como estavam.": { en: "Filter Keys back to how they were.", es: "Teclas filtro de vuelta como estaban.", hi: "फ़िल्टर कीज़ पहले जैसी कर दी गईं।", ja: "フィルター キーを元に戻しました。", ko: "필터 키를 원래대로 되돌렸습니다." },
  "O Windows recusou as Teclas de Filtragem.": { en: "Windows refused the Filter Keys setting.", es: "Windows rechazó las Teclas filtro.", hi: "Windows ने फ़िल्टर कीज़ की सेटिंग अस्वीकार कर दी।", ja: "Windows がフィルター キーの設定を拒否しました。", ko: "Windows가 필터 키 설정을 거부했습니다." },
  "Os atalhos de acessibilidade já estavam desligados.": { en: "The accessibility shortcuts were already off.", es: "Los atajos de accesibilidad ya estaban desactivados.", hi: "एक्सेसिबिलिटी शॉर्टकट पहले से बंद थे।", ja: "アクセシビリティのショートカットはすでにオフでした。", ko: "접근성 단축키가 이미 꺼져 있었습니다." },
  "Atalhos desligados: Shift 5 vezes não abre mais janela no meio do jogo.": { en: "Shortcuts off: pressing Shift 5 times no longer opens a window mid-game.", es: "Atajos desactivados: Shift 5 veces ya no abre una ventana en medio del juego.", hi: "शॉर्टकट बंद: Shift 5 बार दबाने से अब गेम के बीच विंडो नहीं खुलेगी।", ja: "ショートカットをオフにしました。Shift を 5 回押してもゲーム中にウィンドウが開きません。", ko: "단축키를 껐습니다. Shift를 5번 눌러도 게임 중에 창이 열리지 않습니다." },
  "O Windows não desligou os atalhos.": { en: "Windows didn't turn off the shortcuts.", es: "Windows no desactivó los atajos.", hi: "Windows ने शॉर्टकट बंद नहीं किए।", ja: "Windows がショートカットをオフにしませんでした。", ko: "Windows가 단축키를 끄지 않았습니다." },
  "Atalhos de acessibilidade de volta como estavam.": { en: "Accessibility shortcuts back to how they were.", es: "Atajos de accesibilidad de vuelta como estaban.", hi: "एक्सेसिबिलिटी शॉर्टकट पहले जैसे कर दिए गए।", ja: "アクセシビリティのショートカットを元に戻しました。", ko: "접근성 단축키를 원래대로 되돌렸습니다." },
  "O Windows recusou os atalhos de acessibilidade.": { en: "Windows refused the accessibility shortcuts setting.", es: "Windows rechazó los atajos de accesibilidad.", hi: "Windows ने एक्सेसिबिलिटी शॉर्टकट की सेटिंग अस्वीकार कर दी।", ja: "Windows がアクセシビリティのショートカットの設定を拒否しました。", ko: "Windows가 접근성 단축키 설정을 거부했습니다." },
  "A gravação em segundo plano já estava desligada.": { en: "Background recording was already off.", es: "La grabación en segundo plano ya estaba desactivada.", hi: "बैकग्राउंड रिकॉर्डिंग पहले से बंद थी।", ja: "バックグラウンド録画はすでにオフでした。", ko: "백그라운드 녹화가 이미 꺼져 있었습니다." },
  "Gravação em segundo plano desligada: a placa de vídeo para de gravar o jogo o tempo todo.": { en: "Background recording off: the graphics card stops recording your game all the time.", es: "Grabación en segundo plano desactivada: la tarjeta de video deja de grabar el juego todo el tiempo.", hi: "बैकग्राउंड रिकॉर्डिंग बंद: ग्राफ़िक्स कार्ड अब लगातार गेम रिकॉर्ड नहीं करेगा।", ja: "バックグラウンド録画をオフにしました。グラフィックス カードが常時ゲームを録画しなくなります。", ko: "백그라운드 녹화를 껐습니다. 그래픽 카드가 더 이상 게임을 계속 녹화하지 않습니다." },
  "O Windows não gravou a mudança.": { en: "Windows didn't save the change.", es: "Windows no guardó el cambio.", hi: "Windows ने बदलाव सहेजा नहीं।", ja: "Windows が変更を保存しませんでした。", ko: "Windows가 변경 사항을 저장하지 않았습니다." },
  "Gravação em segundo plano de volta como estava.": { en: "Background recording back to how it was.", es: "Grabación en segundo plano de vuelta como estaba.", hi: "बैकग्राउंड रिकॉर्डिंग पहले जैसी कर दी गई।", ja: "バックグラウンド録画を元に戻しました。", ko: "백그라운드 녹화를 원래대로 되돌렸습니다." },
  "O Windows não deixou ler o plano de energia.": { en: "Windows didn't allow reading the power plan.", es: "Windows no permitió leer el plan de energía.", hi: "Windows ने पावर प्लान पढ़ने नहीं दिया।", ja: "Windows が電源プランを読み取らせませんでした。", ko: "Windows가 전원 계획을 읽지 못하게 했습니다." },
  "O plano de energia já não é o Economia de energia.": { en: "The power plan is no longer Power saver.", es: "El plan de energía ya no es Economizador.", hi: "पावर प्लान अब पावर सेवर नहीं है।", ja: "電源プランはすでに省電力ではありません。", ko: "전원 계획이 이미 절전이 아닙니다." },
  "O Windows recusou o plano Equilibrado.": { en: "Windows refused the Balanced plan.", es: "Windows rechazó el plan Equilibrado.", hi: "Windows ने संतुलित प्लान अस्वीकार कर दिया।", ja: "Windows がバランス プランを拒否しました。", ko: "Windows가 균형 조정 계획을 거부했습니다." },
  "Plano de energia agora: Equilibrado (antes: Economia de energia).": { en: "Power plan now: Balanced (was: Power saver).", es: "Plan de energía ahora: Equilibrado (antes: Economizador).", hi: "पावर प्लान अब: संतुलित (पहले: पावर सेवर)।", ja: "電源プランは「バランス」になりました (以前は「省電力」)。", ko: "전원 계획: 이제 균형 조정(이전: 절전)." },
  "O Windows não trocou o plano.": { en: "Windows didn't switch the plan.", es: "Windows no cambió el plan.", hi: "Windows ने प्लान नहीं बदला।", ja: "Windows がプランを切り替えませんでした。", ko: "Windows가 계획을 바꾸지 않았습니다." },
  "Plano de energia de volta como estava.": { en: "Power plan back to how it was.", es: "Plan de energía de vuelta como estaba.", hi: "पावर प्लान पहले जैसा कर दिया गया।", ja: "電源プランを元に戻しました。", ko: "전원 계획을 원래대로 되돌렸습니다." },
  "O Windows recusou o plano de energia de antes.": { en: "Windows refused the previous power plan.", es: "Windows rechazó el plan de energía anterior.", hi: "Windows ने पहले वाला पावर प्लान अस्वीकार कर दिया।", ja: "Windows が以前の電源プランを拒否しました。", ko: "Windows가 이전 전원 계획을 거부했습니다." },

  // ---- Sob medida ----
  "Ryzen X3D com dois CCDs: o driver da AMD usa o estacionamento de núcleos para levar o jogo aos núcleos com cache extra. Fica como está.": {
    en: "Ryzen X3D with two CCDs: the AMD driver uses core parking to steer games to the cores with extra cache. Left as is.",
    es: "Ryzen X3D con dos CCD: el driver de AMD usa el estacionamiento de núcleos para llevar el juego a los núcleos con caché extra. Se deja como está.",
    hi: "दो CCD वाला Ryzen X3D: AMD ड्राइवर कोर पार्किंग से गेम को अतिरिक्त कैश वाले कोर पर भेजता है। इसे वैसा ही छोड़ा गया।",
    ja: "CCD が 2 つの Ryzen X3D: AMD のドライバーはコア パーキングを使ってゲームを追加キャッシュ付きのコアに回します。そのままにします。",
    ko: "CCD가 2개인 Ryzen X3D: AMD 드라이버가 코어 파킹으로 게임을 추가 캐시가 있는 코어로 보냅니다. 그대로 둡니다." },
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
