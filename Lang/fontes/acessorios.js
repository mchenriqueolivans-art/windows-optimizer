// Acessórios e upgrades (3 Dez 2026). Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Acessórios e upgrades recomendados": { en: "Recommended accessories and upgrades", es: "Accesorios y mejoras recomendados", hi: "सुझाए गए एक्सेसरीज़ और अपग्रेड", ja: "おすすめのアクセサリーとアップグレード", ko: "추천 액세서리 및 업그레이드" },
  "Escolhidos pelo que o Hermes encontrou neste PC.": { en: "Chosen based on what Hermes found on this PC.", es: "Elegidos según lo que Hermes encontró en este PC.", hi: "Hermes ने इस PC में जो पाया, उसके आधार पर चुने गए।", ja: "Hermes がこの PC で見つけた内容をもとに選んでいます。", ko: "Hermes가 이 PC에서 찾은 내용을 바탕으로 골랐습니다." },
  "Neles o processador e o vídeo vêm soldados na placa-mãe. Abaixo está o que dá para melhorar neste notebook.": {
    en: "In laptops the processor and graphics are soldered to the motherboard. Below is what you can upgrade on this laptop.",
    es: "En ellos, el procesador y el vídeo vienen soldados a la placa base. Abajo está lo que se puede mejorar en este portátil.",
    hi: "लैपटॉप में प्रोसेसर और ग्राफ़िक्स मदरबोर्ड पर सोल्डर होते हैं। नीचे बताया गया है कि इस लैपटॉप में क्या बेहतर किया जा सकता है।",
    ja: "ノート PC ではプロセッサーとグラフィックスがマザーボードにはんだ付けされています。この PC で改善できる点を下に示します。",
    ko: "노트북은 프로세서와 그래픽이 메인보드에 납땜되어 있습니다. 이 노트북에서 개선할 수 있는 것은 아래와 같습니다." },
  "Base cooler turbo para notebook gamer": { en: "Turbo cooling pad for gaming laptops", es: "Base refrigerante turbo para portátil gamer", hi: "गेमिंग लैपटॉप के लिए टर्बो कूलिंग पैड", ja: "ゲーミングノート PC 用ターボ冷却台", ko: "게이밍 노트북용 터보 쿨링 패드" },
  "Para notebook": { en: "For laptops", es: "Para portátil", hi: "लैपटॉप के लिए", ja: "ノート PC 向け", ko: "노트북용" },
  "Notebook com placa de vídeo dedicada esquenta em jogos e reduz a velocidade para se proteger. A base com ventoinha turbo ajuda a manter o FPS.": {
    en: "A laptop with a dedicated graphics card heats up in games and slows down to protect itself. A turbo-fan cooling pad helps keep your FPS up.",
    es: "Un portátil con tarjeta gráfica dedicada se calienta en los juegos y baja la velocidad para protegerse. La base con ventilador turbo ayuda a mantener los FPS.",
    hi: "डेडिकेटेड ग्राफ़िक्स कार्ड वाला लैपटॉप गेम में गर्म होता है और खुद को बचाने के लिए स्पीड घटा देता है। टर्बो फ़ैन वाला कूलिंग पैड FPS बनाए रखने में मदद करता है।",
    ja: "専用グラフィックカード搭載のノート PC はゲーム中に熱くなり、保護のために速度を落とします。ターボファン付きの冷却台で FPS を保ちやすくなります。",
    ko: "전용 그래픽 카드가 있는 노트북은 게임 중 뜨거워져서 스스로를 보호하려고 속도를 낮춥니다. 터보 팬 쿨링 패드가 FPS 유지에 도움이 됩니다." },
  "Ajuda o notebook a ficar mais frio em uso pesado, sem reduzir a velocidade para se proteger.": {
    en: "Helps the laptop stay cooler under heavy use, without slowing down to protect itself.",
    es: "Ayuda a que el portátil se mantenga más fresco con uso intenso, sin bajar la velocidad para protegerse.",
    hi: "भारी इस्तेमाल में लैपटॉप को ठंडा रखने में मदद करता है, ताकि वह खुद को बचाने के लिए स्पीड न घटाए।",
    ja: "負荷の高い作業でもノート PC を冷やし、保護のための速度低下を防ぎます。",
    ko: "무거운 작업에서도 노트북을 더 시원하게 유지해, 보호를 위해 속도를 낮추지 않도록 돕습니다." },
  "Escolha uma do tamanho da tela do seu notebook.": { en: "Pick one that matches your laptop's screen size.", es: "Elige una del tamaño de la pantalla de tu portátil.", hi: "अपने लैपटॉप की स्क्रीन के साइज़ वाला चुनें।", ja: "お使いのノート PC の画面サイズに合うものを選んでください。", ko: "노트북 화면 크기에 맞는 제품을 고르세요." },
  "notebook": { en: "laptop", es: "portátil", hi: "लैपटॉप", ja: "ノート PC", ko: "노트북" },
  "desktop": { en: "desktop", es: "sobremesa", hi: "डेस्कटॉप", ja: "デスクトップ", ko: "데스크톱" },
  "Memória {0} GB {1} ({2})": { en: "{0} GB {1} memory ({2})", es: "Memoria {0} GB {1} ({2})", hi: "{0} GB {1} मेमोरी ({2})", ja: "メモリー {0} GB {1} ({2})", ko: "메모리 {0}GB {1} ({2})" },
  "Kit 2x8 GB {0} ({1})": { en: "2x8 GB {0} kit ({1})", es: "Kit 2x8 GB {0} ({1})", hi: "2x8 GB {0} किट ({1})", ja: "2x8 GB {0} キット ({1})", ko: "2x8GB {0} 키트 ({1})" },
  "Memória RAM": { en: "RAM", es: "Memoria RAM", hi: "RAM मेमोरी", ja: "メモリー (RAM)", ko: "RAM 메모리" },
  "Só um pente de memória instalado. Com outro igual, a memória trabalha em dual channel (mais FPS em jogos) e o PC vai para {0} GB.": {
    en: "Only one memory module is installed. With a matching second one, the memory runs in dual channel (more FPS in games) and the PC goes to {0} GB.",
    es: "Solo hay un módulo de memoria instalado. Con otro igual, la memoria trabaja en dual channel (más FPS en juegos) y el PC pasa a {0} GB.",
    hi: "सिर्फ़ एक मेमोरी मॉड्यूल लगा है। वैसा ही दूसरा लगाने पर मेमोरी dual channel में चलेगी (गेम में ज़्यादा FPS) और PC में {0} GB हो जाएगी।",
    ja: "メモリーが 1 枚しか取り付けられていません。同じものをもう 1 枚追加するとデュアルチャネルで動作し (ゲームの FPS が向上)、合計 {0} GB になります。",
    ko: "메모리 모듈이 하나만 설치되어 있습니다. 같은 모듈을 하나 더 꽂으면 듀얼 채널로 동작하고(게임 FPS 향상) 총 {0}GB가 됩니다." },
  "Confira no manual do notebook se há slot livre e se a memória não é soldada.": {
    en: "Check the laptop's manual for a free slot and that the memory isn't soldered.",
    es: "Comprueba en el manual del portátil si hay una ranura libre y si la memoria no está soldada.",
    hi: "लैपटॉप के मैनुअल में देखें कि कोई स्लॉट खाली है और मेमोरी सोल्डर नहीं है।",
    ja: "ノート PC のマニュアルで、空きスロットがあり、メモリーがはんだ付けでないことを確認してください。",
    ko: "노트북 설명서에서 빈 슬롯이 있는지, 메모리가 납땜형이 아닌지 확인하세요." },
  "Compre igual ao que já está instalado: mesmo tipo, tamanho e velocidade.": {
    en: "Buy one matching the installed module: same type, size and speed.",
    es: "Compra uno igual al que ya está instalado: mismo tipo, tamaño y velocidad.",
    hi: "पहले से लगे मॉड्यूल जैसा ही खरीदें: वही टाइप, साइज़ और स्पीड।",
    ja: "取り付け済みのものと同じ種類・容量・速度のものを購入してください。",
    ko: "이미 설치된 것과 같은 종류, 용량, 속도로 구매하세요." },
  "O PC tem {0} GB de memória. Para jogar e usar Discord e navegador juntos, o recomendado hoje é 16 GB.": {
    en: "This PC has {0} GB of memory. To game while running Discord and a browser, 16 GB is the current recommendation.",
    es: "El PC tiene {0} GB de memoria. Para jugar y usar Discord y el navegador a la vez, hoy se recomiendan 16 GB.",
    hi: "इस PC में {0} GB मेमोरी है। गेम के साथ Discord और ब्राउज़र एक साथ चलाने के लिए आजकल 16 GB की सलाह दी जाती है।",
    ja: "この PC のメモリーは {0} GB です。ゲームと Discord、ブラウザーを同時に使うなら、今は 16 GB が推奨です。",
    ko: "이 PC의 메모리는 {0}GB입니다. 게임과 Discord, 브라우저를 함께 쓰려면 요즘은 16GB를 권장합니다." },
  "Troque os pentes atuais pelo kit (mesmo tipo de memória).": {
    en: "Replace the current modules with the kit (same memory type).", es: "Cambia los módulos actuales por el kit (mismo tipo de memoria).",
    hi: "मौजूदा मॉड्यूल की जगह यह किट लगाएँ (वही मेमोरी टाइप)।", ja: "今のメモリーをこのキットに交換してください (同じ種類のメモリー)。", ko: "지금 모듈을 이 키트로 교체하세요(같은 메모리 종류)." },
  "SSD de 1 TB": { en: "1 TB SSD", es: "SSD de 1 TB", hi: "1 TB SSD", ja: "1 TB SSD", ko: "1TB SSD" },
  "SSD extra de 1 TB": { en: "Extra 1 TB SSD", es: "SSD adicional de 1 TB", hi: "अतिरिक्त 1 TB SSD", ja: "追加の 1 TB SSD", ko: "추가 1TB SSD" },
  "Armazenamento": { en: "Storage", es: "Almacenamiento", hi: "स्टोरेज", ja: "ストレージ", ko: "저장 장치" },
  "O Windows está num HD mecânico. Um SSD faz o PC ligar e os jogos abrirem muito mais rápido.": {
    en: "Windows is on a mechanical hard drive. An SSD makes the PC boot and games load much faster.",
    es: "Windows está en un disco duro mecánico. Un SSD hace que el PC arranque y los juegos abran mucho más rápido.",
    hi: "Windows मैकेनिकल हार्ड ड्राइव पर है। SSD से PC और गेम बहुत तेज़ी से खुलते हैं।",
    ja: "Windows が HDD に入っています。SSD にすると PC の起動もゲームの読み込みもずっと速くなります。",
    ko: "Windows가 하드디스크(HDD)에 있습니다. SSD로 바꾸면 PC 부팅과 게임 로딩이 훨씬 빨라집니다." },
  "Notebook com HD costuma aceitar SSD SATA de 2,5\"; confira no manual.": {
    en: "Laptops with a hard drive usually take a 2.5\" SATA SSD; check the manual.",
    es: "Los portátiles con disco duro suelen admitir un SSD SATA de 2,5\"; consulta el manual.",
    hi: "हार्ड ड्राइव वाले लैपटॉप में आम तौर पर 2.5\" SATA SSD लगता है; मैनुअल देखें।",
    ja: "HDD 搭載のノート PC は通常 2.5 インチ SATA SSD に対応しています。マニュアルを確認してください。",
    ko: "HDD가 달린 노트북은 보통 2.5인치 SATA SSD를 지원합니다. 설명서를 확인하세요." },
  "Se a placa-mãe tiver slot M.2, prefira um SSD NVMe (bem mais rápido).": {
    en: "If the motherboard has an M.2 slot, go for an NVMe SSD (much faster).",
    es: "Si la placa base tiene ranura M.2, elige un SSD NVMe (mucho más rápido).",
    hi: "अगर मदरबोर्ड में M.2 स्लॉट है, तो NVMe SSD लें (काफ़ी तेज़)।",
    ja: "マザーボードに M.2 スロットがあれば、NVMe SSD がおすすめです (はるかに高速)。",
    ko: "메인보드에 M.2 슬롯이 있다면 NVMe SSD를 고르세요(훨씬 빠릅니다)." },
  "O disco C: está com menos de 15% livre. Um SSD extra dá espaço para os jogos sem apagar nada.": {
    en: "Drive C: has less than 15% free. An extra SSD gives your games room without deleting anything.",
    es: "El disco C: tiene menos del 15% libre. Un SSD adicional da espacio para los juegos sin borrar nada.",
    hi: "C: ड्राइव में 15% से कम जगह खाली है। अतिरिक्त SSD से बिना कुछ मिटाए गेम के लिए जगह मिलेगी।",
    ja: "C: ドライブの空き容量が 15% 未満です。SSD を追加すれば、何も削除せずにゲーム用の空きを確保できます。",
    ko: "C: 드라이브의 여유 공간이 15% 미만입니다. SSD를 추가하면 아무것도 지우지 않고 게임 공간을 확보할 수 있습니다." },
  "Confira no manual se o notebook tem um segundo slot M.2.": {
    en: "Check the manual to see if the laptop has a second M.2 slot.", es: "Comprueba en el manual si el portátil tiene una segunda ranura M.2.",
    hi: "मैनुअल में देखें कि लैपटॉप में दूसरा M.2 स्लॉट है या नहीं।", ja: "ノート PC に 2 つ目の M.2 スロットがあるか、マニュアルで確認してください。", ko: "노트북에 두 번째 M.2 슬롯이 있는지 설명서에서 확인하세요." },
  "Monitor gamer 1440p 165 Hz": { en: "1440p 165 Hz gaming monitor", es: "Monitor gamer 1440p 165 Hz", hi: "1440p 165 Hz गेमिंग मॉनिटर", ja: "1440p 165 Hz ゲーミングモニター", ko: "1440p 165Hz 게이밍 모니터" },
  "Monitor gamer 144 Hz": { en: "144 Hz gaming monitor", es: "Monitor gamer 144 Hz", hi: "144 Hz गेमिंग मॉनिटर", ja: "144 Hz ゲーミングモニター", ko: "144Hz 게이밍 모니터" },
  "Monitor": { en: "Monitor", es: "Monitor", hi: "मॉनिटर", ja: "モニター", ko: "모니터" },
  "Seu monitor vai até {0} Hz. Com a sua placa de vídeo, um de 144 Hz ou mais deixa o jogo bem mais fluido.": {
    en: "Your monitor goes up to {0} Hz. With your graphics card, a 144 Hz or faster one makes games much smoother.",
    es: "Tu monitor llega a {0} Hz. Con tu tarjeta gráfica, uno de 144 Hz o más hace el juego mucho más fluido.",
    hi: "आपका मॉनिटर {0} Hz तक जाता है। आपके ग्राफ़िक्स कार्ड के साथ 144 Hz या उससे ज़्यादा वाला मॉनिटर गेम को काफ़ी स्मूद बना देगा।",
    ja: "お使いのモニターは最大 {0} Hz です。今のグラフィックカードなら、144 Hz 以上のモニターでゲームがずっと滑らかになります。",
    ko: "모니터가 최대 {0}Hz입니다. 지금 그래픽 카드라면 144Hz 이상 모니터로 게임이 훨씬 부드러워집니다." },
  "Liga na saída HDMI ou USB-C do notebook (confira se ela passa vídeo).": {
    en: "Connect it to the laptop's HDMI or USB-C port (check that it carries video).",
    es: "Se conecta a la salida HDMI o USB-C del portátil (comprueba que transmita vídeo).",
    hi: "इसे लैपटॉप के HDMI या USB-C पोर्ट से जोड़ें (देख लें कि उससे वीडियो आता है)।",
    ja: "ノート PC の HDMI または USB-C 端子に接続します (映像出力に対応しているか確認してください)。",
    ko: "노트북의 HDMI 또는 USB-C 포트에 연결합니다(영상 출력을 지원하는지 확인하세요)." },
  "Microfone USB": { en: "USB microphone", es: "Micrófono USB", hi: "USB माइक्रोफ़ोन", ja: "USB マイク", ko: "USB 마이크" },
  "Microfone": { en: "Microphone", es: "Micrófono", hi: "माइक्रोफ़ोन", ja: "マイク", ko: "마이크" },
  "O Windows não encontrou nenhum microfone neste PC.": {
    en: "Windows didn't find any microphone on this PC.", es: "Windows no encontró ningún micrófono en este PC.",
    hi: "Windows को इस PC में कोई माइक्रोफ़ोन नहीं मिला।", ja: "Windows はこの PC でマイクを見つけられませんでした。", ko: "Windows가 이 PC에서 마이크를 찾지 못했습니다." },
  "Só encontramos o microfone embutido do notebook. Um microfone USB tira o barulho da ventoinha e do teclado nas calls.": {
    en: "We only found the laptop's built-in microphone. A USB microphone cuts out fan and keyboard noise on calls.",
    es: "Solo encontramos el micrófono integrado del portátil. Un micrófono USB quita el ruido del ventilador y del teclado en las llamadas.",
    hi: "हमें सिर्फ़ लैपटॉप का बिल्ट-इन माइक्रोफ़ोन मिला। USB माइक्रोफ़ोन कॉल में फ़ैन और कीबोर्ड का शोर हटा देता है।",
    ja: "見つかったのはノート PC 内蔵のマイクだけです。USB マイクなら、通話中のファンやキーボードの音を抑えられます。",
    ko: "노트북 내장 마이크만 찾았습니다. USB 마이크를 쓰면 통화 중 팬과 키보드 소음이 줄어듭니다." },
  "Não encontramos microfone USB ou Bluetooth. Um microfone USB deixa a sua voz bem mais limpa nas calls.": {
    en: "We didn't find a USB or Bluetooth microphone. A USB microphone makes your voice much clearer on calls.",
    es: "No encontramos micrófono USB ni Bluetooth. Un micrófono USB hace que tu voz suene mucho más limpia en las llamadas.",
    hi: "हमें कोई USB या Bluetooth माइक्रोफ़ोन नहीं मिला। USB माइक्रोफ़ोन से कॉल में आपकी आवाज़ काफ़ी साफ़ आती है।",
    ja: "USB や Bluetooth のマイクは見つかりませんでした。USB マイクなら、通話の声がずっとクリアになります。",
    ko: "USB나 블루투스 마이크를 찾지 못했습니다. USB 마이크를 쓰면 통화할 때 목소리가 훨씬 깨끗해집니다." },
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
