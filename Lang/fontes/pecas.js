// Textos novos das Peças recomendadas (3 Dez 2026) + frases do monitor. Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "PEÇAS RECOMENDADAS": { en: "RECOMMENDED PARTS", es: "PIEZAS RECOMENDADAS", hi: "सुझाए गए पार्ट्स", ja: "おすすめパーツ", ko: "추천 부품" },
  "Compara o seu processador com a sua placa de vídeo e mostra as trocas que encaixam neste PC.": {
    en: "Compares your processor with your graphics card and shows the upgrades that fit this PC.",
    es: "Compara tu procesador con tu tarjeta gráfica y muestra los cambios que encajan en este PC.",
    hi: "आपके प्रोसेसर की तुलना आपके ग्राफ़िक्स कार्ड से करता है और वे अपग्रेड दिखाता है जो इस PC में फिट होते हैं।",
    ja: "プロセッサーとグラフィックカードを比較し、この PC に合うアップグレードを表示します。",
    ko: "프로세서와 그래픽 카드를 비교해 이 PC에 맞는 업그레이드를 보여 줍니다." },
  "GARGALO NO PROCESSADOR": { en: "PROCESSOR BOTTLENECK", es: "CUELLO DE BOTELLA EN EL PROCESADOR", hi: "प्रोसेसर में बॉटलनेक", ja: "プロセッサーがボトルネック", ko: "프로세서 병목" },
  "A PLACA DE VÍDEO É O LIMITE": { en: "THE GRAPHICS CARD IS THE LIMIT", es: "LA TARJETA GRÁFICA ES EL LÍMITE", hi: "ग्राफ़िक्स कार्ड ही सीमा है", ja: "グラフィックカードが上限", ko: "그래픽 카드가 한계" },
  "SEM PLACA DE VÍDEO DEDICADA": { en: "NO DEDICATED GRAPHICS CARD", es: "SIN TARJETA GRÁFICA DEDICADA", hi: "कोई डेडिकेटेड ग्राफ़िक्स कार्ड नहीं", ja: "専用グラフィックカードなし", ko: "전용 그래픽 카드 없음" },
  "EQUILIBRADO": { en: "BALANCED", es: "EQUILIBRADO", hi: "संतुलित", ja: "バランス良好", ko: "균형 잡힘" },
  "NOTEBOOK": { en: "LAPTOP", es: "PORTÁTIL", hi: "लैपटॉप", ja: "ノート PC", ko: "노트북" },
  "SEM ESTIMATIVA": { en: "NO ESTIMATE", es: "SIN ESTIMACIÓN", hi: "कोई अनुमान नहीं", ja: "推定なし", ko: "추정 없음" },
  "PROCESSADOR": { en: "PROCESSOR", es: "PROCESADOR", hi: "प्रोसेसर", ja: "プロセッサー", ko: "프로세서" },
  "PLACA DE VÍDEO": { en: "GRAPHICS CARD", es: "TARJETA GRÁFICA", hi: "ग्राफ़िक्स कार्ड", ja: "グラフィックカード", ko: "그래픽 카드" },
  "Processadores recomendados (CPU)": { en: "Recommended processors (CPU)", es: "Procesadores recomendados (CPU)", hi: "सुझाए गए प्रोसेसर (CPU)", ja: "おすすめのプロセッサー (CPU)", ko: "추천 프로세서 (CPU)" },
  "Para acompanhar a sua placa de vídeo.": { en: "To keep up with your graphics card.", es: "Para acompañar a tu tarjeta gráfica.", hi: "आपके ग्राफ़िक्स कार्ड के साथ तालमेल के लिए।", ja: "お使いのグラフィックカードに見合うもの。", ko: "그래픽 카드 성능에 맞추기 위해." },
  "Placas de vídeo recomendadas (GPU)": { en: "Recommended graphics cards (GPU)", es: "Tarjetas gráficas recomendadas (GPU)", hi: "सुझाए गए ग्राफ़िक्स कार्ड (GPU)", ja: "おすすめのグラフィックカード (GPU)", ko: "추천 그래픽 카드 (GPU)" },
  "Que o seu processador aguenta sem gargalo.": { en: "That your processor can handle without a bottleneck.", es: "Que tu procesador soporta sin cuello de botella.", hi: "जिन्हें आपका प्रोसेसर बिना बॉटलनेक के संभाल सकता है।", ja: "お使いのプロセッサーでボトルネックなく使えるもの。", ko: "프로세서가 병목 없이 감당할 수 있는 제품." },
  "VER NAS LOJAS": { en: "SEE IN STORES", es: "VER EN TIENDAS", hi: "स्टोर में देखें", ja: "ストアで見る", ko: "매장에서 보기" },
  "Abrir busca ↗": { en: "Open search ↗", es: "Abrir búsqueda ↗", hi: "खोज खोलें ↗", ja: "検索を開く ↗", ko: "검색 열기 ↗" },
  "ONDE COMPRAR": { en: "WHERE TO BUY", es: "DÓNDE COMPRAR", hi: "कहाँ से खरीदें", ja: "購入先", ko: "구매처" },
  "Escolha a loja: a busca já abre com o nome da peça.": {
    en: "Choose a store: the search opens with the part's name already filled in.",
    es: "Elige la tienda: la búsqueda se abre con el nombre de la pieza.",
    hi: "स्टोर चुनें: खोज पार्ट के नाम के साथ ही खुलेगी।",
    ja: "ストアを選んでください。パーツ名を入れた状態で検索が開きます。",
    ko: "매장을 고르세요. 부품 이름이 입력된 상태로 검색이 열립니다." },
  "Links de lojas parceiras: o Hermes pode receber uma comissão, sem mudar o preço para você.": {
    en: "Partner store links: Hermes may earn a commission, at no extra cost to you.",
    es: "Enlaces de tiendas asociadas: Hermes puede recibir una comisión, sin cambiar el precio para ti.",
    hi: "पार्टनर स्टोर के लिंक: Hermes को कमीशन मिल सकता है, आपके लिए कीमत वही रहती है।",
    ja: "提携ストアのリンクです。Hermes が手数料を受け取る場合がありますが、価格は変わりません。",
    ko: "제휴 매장 링크입니다. Hermes가 수수료를 받을 수 있지만 가격은 그대로입니다." },
  "Estimativa feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo.": {
    en: "Estimate based on public averages from game benchmarks. Real results vary from game to game.",
    es: "Estimación hecha con promedios públicos de pruebas en juegos. El resultado real cambia de un juego a otro.",
    hi: "यह अनुमान गेम बेंचमार्क के सार्वजनिक औसत पर आधारित है। असली नतीजा हर गेम में अलग होता है।",
    ja: "ゲームベンチマークの公開平均に基づく推定です。実際の結果はゲームごとに異なります。",
    ko: "게임 벤치마크의 공개 평균을 바탕으로 한 추정치입니다. 실제 결과는 게임마다 다릅니다." },
  "Estimativa para a resolução do seu monitor ({0}), feita com médias públicas de testes em jogos. O resultado real muda de jogo para jogo.": {
    en: "Estimate for your monitor's resolution ({0}), based on public averages from game benchmarks. Real results vary from game to game.",
    es: "Estimación para la resolución de tu monitor ({0}), hecha con promedios públicos de pruebas en juegos. El resultado real cambia de un juego a otro.",
    hi: "आपके मॉनिटर के रिज़ॉल्यूशन ({0}) के लिए अनुमान, गेम बेंचमार्क के सार्वजनिक औसत पर आधारित। असली नतीजा हर गेम में अलग होता है।",
    ja: "お使いのモニターの解像度 ({0}) での推定で、ゲームベンチマークの公開平均に基づいています。実際の結果はゲームごとに異なります。",
    ko: "모니터 해상도({0}) 기준 추정치이며, 게임 벤치마크의 공개 평균을 바탕으로 했습니다. 실제 결과는 게임마다 다릅니다." },
  "Opção de entrada": { en: "Entry option", es: "Opción de entrada", hi: "शुरुआती विकल्प", ja: "エントリー向け", ko: "입문형" },
  "Equilíbrio ideal": { en: "Ideal balance", es: "Equilibrio ideal", hi: "आदर्श संतुलन", ja: "理想のバランス", ko: "이상적인 균형" },
  "Máximo desempenho": { en: "Maximum performance", es: "Máximo rendimiento", hi: "अधिकतम परफ़ॉर्मेंस", ja: "最高性能", ko: "최고 성능" },
  "Melhor no seu soquete": { en: "Best for your socket", es: "El mejor para tu socket", hi: "आपके सॉकेट के लिए सबसे अच्छा", ja: "お使いのソケットで最上位", ko: "현재 소켓 최고 사양" },
  "Plataforma nova": { en: "New platform", es: "Plataforma nueva", hi: "नया प्लेटफ़ॉर्म", ja: "新しいプラットフォーム", ko: "새 플랫폼" },
  "Bom custo-benefício": { en: "Good value", es: "Buena relación calidad-precio", hi: "पैसे के हिसाब से बढ़िया", ja: "コスパ良好", ko: "가성비 좋음" },
  "Mesmo soquete {0}: troca só o processador": {
    en: "Same {0} socket: swap only the processor", es: "Mismo socket {0}: cambias solo el procesador",
    hi: "वही {0} सॉकेट: सिर्फ़ प्रोसेसर बदलें", ja: "同じ {0} ソケット: プロセッサーだけを交換", ko: "같은 {0} 소켓: 프로세서만 교체" },
  "Precisa de placa-mãe AM5 e memória DDR5": {
    en: "Needs an AM5 motherboard and DDR5 memory", es: "Necesita placa base AM5 y memoria DDR5",
    hi: "AM5 मदरबोर्ड और DDR5 मेमोरी चाहिए", ja: "AM5 マザーボードと DDR5 メモリーが必要", ko: "AM5 메인보드와 DDR5 메모리가 필요합니다" },
  "Seu processador aguenta esta placa sem gargalo": {
    en: "Your processor can handle this card without a bottleneck", es: "Tu procesador soporta esta tarjeta sin cuello de botella",
    hi: "आपका प्रोसेसर इस कार्ड को बिना बॉटलनेक के संभाल सकता है", ja: "お使いのプロセッサーでボトルネックなく使えます", ko: "프로세서가 이 카드를 병목 없이 감당합니다" },
  "Confira no site da sua placa-mãe se ela aceita este processador (às vezes pede atualizar a BIOS).": {
    en: "Check on your motherboard's website that it supports this processor (it sometimes needs a BIOS update).",
    es: "Comprueba en la web de tu placa base si admite este procesador (a veces hay que actualizar la BIOS).",
    hi: "अपने मदरबोर्ड की वेबसाइट पर देखें कि वह यह प्रोसेसर सपोर्ट करता है या नहीं (कभी-कभी BIOS अपडेट करना पड़ता है)।",
    ja: "マザーボードの Web サイトで、このプロセッサーに対応しているか確認してください (BIOS の更新が必要な場合があります)。",
    ko: "메인보드 웹사이트에서 이 프로세서를 지원하는지 확인하세요(BIOS 업데이트가 필요할 때도 있습니다)." },
  "Confira no site da sua placa-mãe ({0}) se ela aceita este processador (às vezes pede atualizar a BIOS).": {
    en: "Check on your motherboard's website ({0}) that it supports this processor (it sometimes needs a BIOS update).",
    es: "Comprueba en la web de tu placa base ({0}) si admite este procesador (a veces hay que actualizar la BIOS).",
    hi: "अपने मदरबोर्ड ({0}) की वेबसाइट पर देखें कि वह यह प्रोसेसर सपोर्ट करता है या नहीं (कभी-कभी BIOS अपडेट करना पड़ता है)।",
    ja: "マザーボード ({0}) の Web サイトで、このプロセッサーに対応しているか確認してください (BIOS の更新が必要な場合があります)。",
    ko: "메인보드({0}) 웹사이트에서 이 프로세서를 지원하는지 확인하세요(BIOS 업데이트가 필요할 때도 있습니다)." },
  "Fonte recomendada pelo fabricante: {0}.": {
    en: "Power supply recommended by the manufacturer: {0}.", es: "Fuente recomendada por el fabricante: {0}.",
    hi: "निर्माता द्वारा सुझाई गई पावर सप्लाई: {0}।", ja: "メーカー推奨の電源: {0}。", ko: "제조사 권장 파워: {0}." },
  "Cerca de {0}x o FPS (estimado)": { en: "About {0}x the FPS (estimated)", es: "Cerca de {0}x los FPS (estimado)", hi: "लगभग {0} गुना FPS (अनुमानित)", ja: "FPS 約 {0} 倍 (推定)", ko: "FPS 약 {0}배 (추정)" },
  "+{0}% de FPS (estimado)": { en: "+{0}% FPS (estimated)", es: "+{0}% de FPS (estimado)", hi: "+{0}% FPS (अनुमानित)", ja: "FPS +{0}% (推定)", ko: "FPS +{0}% (추정)" },
  "Notebook: processador e placa de vídeo não são trocáveis": {
    en: "Laptop: the processor and graphics card can't be replaced", es: "Portátil: el procesador y la tarjeta gráfica no se pueden cambiar",
    hi: "लैपटॉप: प्रोसेसर और ग्राफ़िक्स कार्ड बदले नहीं जा सकते", ja: "ノート PC: プロセッサーとグラフィックカードは交換できません", ko: "노트북: 프로세서와 그래픽 카드는 교체할 수 없습니다" },
  "Neles o processador e o vídeo vêm soldados na placa-mãe. O que costuma dar para melhorar é a memória RAM e o SSD (confira no manual do seu modelo).": {
    en: "In laptops the processor and graphics are soldered to the motherboard. What you can usually upgrade is the RAM and the SSD (check your model's manual).",
    es: "En ellos, el procesador y el vídeo vienen soldados a la placa base. Lo que suele poder mejorarse es la memoria RAM y el SSD (consulta el manual de tu modelo).",
    hi: "लैपटॉप में प्रोसेसर और ग्राफ़िक्स मदरबोर्ड पर सोल्डर होते हैं। आम तौर पर RAM और SSD अपग्रेड किए जा सकते हैं (अपने मॉडल का मैनुअल देखें)।",
    ja: "ノート PC ではプロセッサーとグラフィックスがマザーボードにはんだ付けされています。通常アップグレードできるのはメモリー (RAM) と SSD です (お使いのモデルのマニュアルを確認してください)。",
    ko: "노트북은 프로세서와 그래픽이 메인보드에 납땜되어 있습니다. 보통 업그레이드할 수 있는 것은 RAM과 SSD입니다(모델 설명서를 확인하세요)." },
  "Sem estimativa para este processador": { en: "No estimate for this processor", es: "Sin estimación para este procesador", hi: "इस प्रोसेसर के लिए कोई अनुमान नहीं", ja: "このプロセッサーの推定はありません", ko: "이 프로세서는 추정할 수 없습니다" },
  "O Windows não informou o nome do processador.": {
    en: "Windows didn't report the processor's name.", es: "Windows no informó el nombre del procesador.",
    hi: "Windows ने प्रोसेसर का नाम नहीं बताया।", ja: "Windows がプロセッサー名を報告しませんでした。", ko: "Windows가 프로세서 이름을 알려 주지 않았습니다." },
  "O {0} ainda não está na tabela do Hermes, então não calculamos nada para não chutar.": {
    en: "The {0} isn't in the Hermes table yet, so we didn't calculate anything rather than guess.",
    es: "El {0} todavía no está en la tabla de Hermes, así que no calculamos nada para no adivinar.",
    hi: "{0} अभी Hermes की तालिका में नहीं है, इसलिए अंदाज़ा लगाने के बजाय हमने कुछ नहीं गिना।",
    ja: "{0} はまだ Hermes の表にないため、推測を避けて計算していません。",
    ko: "{0}은(는) 아직 Hermes 표에 없어서, 추측하지 않으려고 계산하지 않았습니다." },
  "A {0} ainda não está na tabela do Hermes, então não calculamos nada para não chutar.": {
    en: "The {0} isn't in the Hermes table yet, so we didn't calculate anything rather than guess.",
    es: "La {0} todavía no está en la tabla de Hermes, así que no calculamos nada para no adivinar.",
    hi: "{0} अभी Hermes की तालिका में नहीं है, इसलिए अंदाज़ा लगाने के बजाय हमने कुछ नहीं गिना।",
    ja: "{0} はまだ Hermes の表にないため、推測を避けて計算していません。",
    ko: "{0}은(는) 아직 Hermes 표에 없어서, 추측하지 않으려고 계산하지 않았습니다." },
  "Seu PC usa o vídeo integrado do processador": {
    en: "Your PC uses the processor's integrated graphics", es: "Tu PC usa los gráficos integrados del procesador",
    hi: "आपका PC प्रोसेसर के इंटीग्रेटेड ग्राफ़िक्स का इस्तेमाल करता है", ja: "この PC はプロセッサー内蔵のグラフィックスを使っています", ko: "이 PC는 프로세서 내장 그래픽을 사용합니다" },
  "Para jogos, uma placa de vídeo dedicada é o maior salto que dá para fazer. As opções abaixo são as que o seu processador aguenta sem gargalo.": {
    en: "For gaming, a dedicated graphics card is the biggest upgrade you can make. The options below are the ones your processor can handle without a bottleneck.",
    es: "Para jugar, una tarjeta gráfica dedicada es el mayor salto que puedes dar. Las opciones de abajo son las que tu procesador soporta sin cuello de botella.",
    hi: "गेमिंग के लिए डेडिकेटेड ग्राफ़िक्स कार्ड सबसे बड़ा अपग्रेड है। नीचे दिए विकल्प वे हैं जिन्हें आपका प्रोसेसर बिना बॉटलनेक के संभाल सकता है।",
    ja: "ゲームでは、専用グラフィックカードが最も大きな性能向上になります。以下は、お使いのプロセッサーでボトルネックなく使える選択肢です。",
    ko: "게임에서는 전용 그래픽 카드가 가장 큰 업그레이드입니다. 아래는 프로세서가 병목 없이 감당할 수 있는 선택지입니다." },
  "Primeiro a placa de vídeo: trocar o processador agora quase não muda o FPS.": {
    en: "Graphics card first: changing the processor now would barely change your FPS.",
    es: "Primero la tarjeta gráfica: cambiar el procesador ahora casi no cambia los FPS.",
    hi: "पहले ग्राफ़िक्स कार्ड: अभी प्रोसेसर बदलने से FPS में लगभग कोई फ़र्क़ नहीं पड़ेगा।",
    ja: "まずはグラフィックカードから。今プロセッサーを替えても FPS はほとんど変わりません。",
    ko: "그래픽 카드가 먼저입니다. 지금 프로세서를 바꿔도 FPS는 거의 달라지지 않습니다." },
  "Nenhuma placa da tabela combina com este processador.": {
    en: "No card in the table is a good match for this processor.", es: "Ninguna tarjeta de la tabla combina con este procesador.",
    hi: "तालिका का कोई भी कार्ड इस प्रोसेसर से मेल नहीं खाता।", ja: "表の中に、このプロセッサーに合うカードはありません。", ko: "표에 이 프로세서와 맞는 카드가 없습니다." },
  "Sem estimativa para esta placa de vídeo": { en: "No estimate for this graphics card", es: "Sin estimación para esta tarjeta gráfica", hi: "इस ग्राफ़िक्स कार्ड के लिए कोई अनुमान नहीं", ja: "このグラフィックカードの推定はありません", ko: "이 그래픽 카드는 추정할 수 없습니다" },
  "O Windows não informou a placa de vídeo.": {
    en: "Windows didn't report the graphics card.", es: "Windows no informó la tarjeta gráfica.",
    hi: "Windows ने ग्राफ़िक्स कार्ड की जानकारी नहीं दी।", ja: "Windows がグラフィックカードを報告しませんでした。", ko: "Windows가 그래픽 카드를 알려 주지 않았습니다." },
  "Seu processador está segurando a placa de vídeo em cerca de {0}%": {
    en: "Your processor is holding back your graphics card by about {0}%",
    es: "Tu procesador está frenando a la tarjeta gráfica en un {0}% aproximadamente",
    hi: "आपका प्रोसेसर ग्राफ़िक्स कार्ड को लगभग {0}% तक रोक रहा है",
    ja: "プロセッサーがグラフィックカードの性能を約 {0}% 抑えています",
    ko: "프로세서가 그래픽 카드 성능을 약 {0}% 붙잡고 있습니다" },
  "Em jogos, a placa de vídeo fica esperando o processador e não entrega tudo o que pode.": {
    en: "In games, the graphics card waits on the processor and doesn't deliver everything it can.",
    es: "En los juegos, la tarjeta gráfica se queda esperando al procesador y no rinde todo lo que puede.",
    hi: "गेम में ग्राफ़िक्स कार्ड प्रोसेसर का इंतज़ार करता रहता है और पूरी क्षमता नहीं दे पाता।",
    ja: "ゲームでは、グラフィックカードがプロセッサーを待つことになり、本来の性能を出し切れません。",
    ko: "게임에서 그래픽 카드가 프로세서를 기다리느라 제 성능을 다 내지 못합니다." },
  "Nenhum processador da tabela encaixa neste PC.": {
    en: "No processor in the table fits this PC.", es: "Ningún procesador de la tabla encaja en este PC.",
    hi: "तालिका का कोई भी प्रोसेसर इस PC में फिट नहीं होता।", ja: "表の中に、この PC に合うプロセッサーはありません。", ko: "표에 이 PC에 맞는 프로세서가 없습니다." },
  "Antes de trocar a placa de vídeo, o processador precisa acompanhar a que você já tem.": {
    en: "Before changing the graphics card, the processor needs to keep up with the one you already have.",
    es: "Antes de cambiar la tarjeta gráfica, el procesador tiene que estar a la altura de la que ya tienes.",
    hi: "ग्राफ़िक्स कार्ड बदलने से पहले, प्रोसेसर को आपके मौजूदा कार्ड के साथ तालमेल बिठाना होगा।",
    ja: "グラフィックカードを替える前に、今のカードにプロセッサーが追いつく必要があります。",
    ko: "그래픽 카드를 바꾸기 전에 프로세서가 지금 카드를 따라잡아야 합니다." },
  "Seu processador aguenta uma placa de vídeo mais de 3x mais forte": {
    en: "Your processor can handle a graphics card more than 3x as powerful",
    es: "Tu procesador soporta una tarjeta gráfica más de 3 veces más potente",
    hi: "आपका प्रोसेसर 3 गुना से ज़्यादा ताक़तवर ग्राफ़िक्स कार्ड संभाल सकता है",
    ja: "お使いのプロセッサーなら 3 倍以上強力なグラフィックカードを使えます",
    ko: "프로세서가 3배 이상 강력한 그래픽 카드도 감당할 수 있습니다" },
  "Seu processador aguenta uma placa de vídeo cerca de {0}% mais forte": {
    en: "Your processor can handle a graphics card about {0}% more powerful",
    es: "Tu procesador soporta una tarjeta gráfica un {0}% más potente aproximadamente",
    hi: "आपका प्रोसेसर लगभग {0}% ज़्यादा ताक़तवर ग्राफ़िक्स कार्ड संभाल सकता है",
    ja: "お使いのプロセッサーなら約 {0}% 強力なグラフィックカードを使えます",
    ko: "프로세서가 약 {0}% 더 강력한 그래픽 카드도 감당할 수 있습니다" },
  "Aqui quem limita o FPS é a placa de vídeo. Trocar só ela já dá um bom salto.": {
    en: "Here the graphics card is what limits your FPS. Replacing just the card already gives a good jump.",
    es: "Aquí lo que limita los FPS es la tarjeta gráfica. Cambiar solo la tarjeta ya da un buen salto.",
    hi: "यहाँ FPS को ग्राफ़िक्स कार्ड सीमित कर रहा है। सिर्फ़ कार्ड बदलने से ही अच्छा सुधार मिलेगा।",
    ja: "この PC で FPS を制限しているのはグラフィックカードです。カードを替えるだけで大きく向上します。",
    ko: "여기서는 그래픽 카드가 FPS를 제한합니다. 카드만 바꿔도 크게 좋아집니다." },
  "Seu processador já acompanha a sua placa de vídeo.": {
    en: "Your processor already keeps up with your graphics card.", es: "Tu procesador ya está a la altura de tu tarjeta gráfica.",
    hi: "आपका प्रोसेसर पहले से ही आपके ग्राफ़िक्स कार्ड के साथ तालमेल रखता है।", ja: "お使いのプロセッサーはすでにグラフィックカードに見合っています。", ko: "프로세서가 이미 그래픽 카드와 잘 맞습니다." },
  "Processador e placa de vídeo estão equilibrados": {
    en: "Processor and graphics card are well balanced", es: "El procesador y la tarjeta gráfica están equilibrados",
    hi: "प्रोसेसर और ग्राफ़िक्स कार्ड संतुलित हैं", ja: "プロセッサーとグラフィックカードのバランスは良好です", ko: "프로세서와 그래픽 카드가 균형을 이루고 있습니다" },
  "Nenhum dos dois segura o outro de forma relevante. Para subir de nível, troque os dois juntos.": {
    en: "Neither one holds the other back in a meaningful way. To move up a level, upgrade both together.",
    es: "Ninguno de los dos frena al otro de forma relevante. Para subir de nivel, cambia los dos juntos.",
    hi: "दोनों में से कोई भी दूसरे को खास तौर पर नहीं रोकता। अगले लेवल के लिए दोनों को साथ में बदलें।",
    ja: "どちらももう一方の足を大きく引っ張ってはいません。さらに上を目指すなら、両方を一緒に交換してください。",
    ko: "어느 쪽도 다른 쪽을 크게 붙잡지 않습니다. 한 단계 올리려면 둘을 함께 바꾸세요." },
  "Sua placa de vídeo já usa quase tudo que o processador entrega.": {
    en: "Your graphics card already uses almost everything the processor can deliver.",
    es: "Tu tarjeta gráfica ya aprovecha casi todo lo que entrega el procesador.",
    hi: "आपका ग्राफ़िक्स कार्ड पहले से ही प्रोसेसर की लगभग पूरी क्षमता इस्तेमाल करता है।",
    ja: "お使いのグラフィックカードは、すでにプロセッサーの性能をほぼ使い切っています。",
    ko: "그래픽 카드가 이미 프로세서 성능을 거의 다 쓰고 있습니다." },
  "LGA1151 (8ª/9ª geração)": { en: "LGA1151 (8th/9th gen)", es: "LGA1151 (8.ª/9.ª generación)", hi: "LGA1151 (8वीं/9वीं पीढ़ी)", ja: "LGA1151 (第 8/9 世代)", ko: "LGA1151 (8/9세대)" },
  "{0} Hz em {1} x {2}, o máximo que ele aceita nessa resolução.": {
    en: "{0} Hz at {1} x {2}, the maximum it supports at this resolution.",
    es: "{0} Hz a {1} x {2}, el máximo que admite en esta resolución.",
    hi: "{1} x {2} पर {0} Hz, इस रिज़ॉल्यूशन पर इसकी अधिकतम सीमा।",
    ja: "{1} x {2} で {0} Hz。この解像度で対応する最大値です。",
    ko: "{1} x {2}에서 {0}Hz, 이 해상도에서 지원하는 최대치입니다." },
  "{0} Hz em {1} x {2}.": { en: "{0} Hz at {1} x {2}.", es: "{0} Hz a {1} x {2}.", hi: "{1} x {2} पर {0} Hz।", ja: "{1} x {2} で {0} Hz。", ko: "{1} x {2}에서 {0}Hz." },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) {
    if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k);
    const holes = s => (s.match(/\{\d+\}/g) || []).sort().join();
    if (holes(k) !== holes(v[lang])) throw new Error('lacunas ' + lang + ': ' + k);
    cur[k] = v[lang];
  }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
