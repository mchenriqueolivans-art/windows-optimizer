// Login do Hermes pelo Discord (3 Dez 2026). Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Entre na sua conta": { en: "Sign in to your account", es: "Inicia sesión en tu cuenta", hi: "अपने खाते में साइन इन करें", ja: "アカウントにサインイン", ko: "계정에 로그인" },
  "Use o mesmo Discord da compra no site da BLACK HOLE. É só uma vez: o login fica salvo neste PC.": {
    en: "Use the same Discord you bought with on the BLACK HOLE site. Just once: the login stays saved on this PC.",
    es: "Usa el mismo Discord de la compra en el sitio de BLACK HOLE. Es solo una vez: el inicio de sesión queda guardado en este PC.",
    hi: "BLACK HOLE साइट पर खरीदारी वाले उसी Discord का उपयोग करें। सिर्फ़ एक बार: लॉगिन इस PC पर सेव रहता है।",
    ja: "BLACK HOLE のサイトで購入したときと同じ Discord を使ってください。一度だけで、ログインはこの PC に保存されます。",
    ko: "BLACK HOLE 사이트에서 구매할 때 쓴 Discord로 로그인하세요. 한 번만 하면 이 PC에 로그인이 저장됩니다." },
  "ENTRAR COM DISCORD": { en: "SIGN IN WITH DISCORD", es: "ENTRAR CON DISCORD", hi: "DISCORD से साइन इन करें", ja: "DISCORD でサインイン", ko: "DISCORD로 로그인" },
  "Conferindo sua licença…": { en: "Checking your license…", es: "Comprobando tu licencia…", hi: "आपका लाइसेंस जाँचा जा रहा है…", ja: "ライセンスを確認中…", ko: "라이선스 확인 중…" },
  "Um instante.": { en: "One moment.", es: "Un momento.", hi: "एक पल।", ja: "少々お待ちください。", ko: "잠시만요." },
  "CONFERINDO…": { en: "CHECKING…", es: "COMPROBANDO…", hi: "जाँच जारी…", ja: "確認中…", ko: "확인 중…" },
  "ENTRAR COM OUTRA CONTA": { en: "USE ANOTHER ACCOUNT", es: "ENTRAR CON OTRA CUENTA", hi: "दूसरे खाते से साइन इन करें", ja: "別のアカウントでサインイン", ko: "다른 계정으로 로그인" },
  "Termine no navegador": { en: "Finish in your browser", es: "Termina en el navegador", hi: "ब्राउज़र में पूरा करें", ja: "ブラウザーで続けてください", ko: "브라우저에서 마무리하세요" },
  "Abrimos o site da BLACK HOLE. Entre com o Discord e clique em Conectar ao Hermes.": {
    en: "We opened the BLACK HOLE site. Sign in with Discord and click Connect to Hermes.",
    es: "Abrimos el sitio de BLACK HOLE. Entra con Discord y haz clic en Conectar a Hermes.",
    hi: "हमने BLACK HOLE साइट खोल दी है। Discord से साइन इन करें और Hermes से कनेक्ट करें पर क्लिक करें।",
    ja: "BLACK HOLE のサイトを開きました。Discord でサインインして「Hermes に接続」をクリックしてください。",
    ko: "BLACK HOLE 사이트를 열었습니다. Discord로 로그인하고 Hermes에 연결을 누르세요." },
  "ABRIR O SITE DE NOVO": { en: "OPEN THE SITE AGAIN", es: "ABRIR EL SITIO DE NUEVO", hi: "साइट फिर से खोलें", ja: "サイトをもう一度開く", ko: "사이트 다시 열기" },
  "CANCELAR": { en: "CANCEL", es: "CANCELAR", hi: "रद्द करें", ja: "キャンセル", ko: "취소" },
  "O tempo acabou": { en: "Time ran out", es: "Se acabó el tiempo", hi: "समय समाप्त हो गया", ja: "時間切れです", ko: "시간이 초과되었습니다" },
  "Não recebemos o login em 5 minutos. Tente de novo.": {
    en: "We didn't receive the login within 5 minutes. Try again.", es: "No recibimos el inicio de sesión en 5 minutos. Inténtalo de nuevo.",
    hi: "5 मिनट में लॉगिन नहीं मिला। फिर से कोशिश करें।", ja: "5 分以内にログインを受け取れませんでした。もう一度お試しください。", ko: "5분 안에 로그인을 받지 못했습니다. 다시 시도하세요." },
  "Ligando sua conta a este PC.": { en: "Linking your account to this PC.", es: "Vinculando tu cuenta a este PC.", hi: "आपका खाता इस PC से जोड़ा जा रहा है।", ja: "アカウントをこの PC に紐付けています。", ko: "계정을 이 PC에 연결하는 중입니다." },
  "Não deu certo": { en: "That didn't work", es: "No funcionó", hi: "यह नहीं हो सका", ja: "うまくいきませんでした", ko: "잘 되지 않았습니다" },
  "Resposta incompleta do site. Tente de novo.": { en: "Incomplete reply from the site. Try again.", es: "Respuesta incompleta del sitio. Inténtalo de nuevo.", hi: "साइट से अधूरा जवाब मिला। फिर से कोशिश करें।", ja: "サイトからの応答が不完全です。もう一度お試しください。", ko: "사이트 응답이 불완전합니다. 다시 시도하세요." },
  "Não deu para salvar": { en: "Couldn't save", es: "No se pudo guardar", hi: "सेव नहीं हो सका", ja: "保存できませんでした", ko: "저장하지 못했습니다" },
  "O login não pôde ser guardado neste PC.": { en: "The login couldn't be stored on this PC.", es: "No se pudo guardar el inicio de sesión en este PC.", hi: "लॉगिन इस PC पर सेव नहीं हो सका।", ja: "この PC にログインを保存できませんでした。", ko: "이 PC에 로그인을 저장할 수 없었습니다." },
  "TENTAR DE NOVO": { en: "TRY AGAIN", es: "INTENTAR DE NUEVO", hi: "फिर से कोशिश करें", ja: "もう一度試す", ko: "다시 시도" },
  "Sua sessão foi encerrada. Entre de novo com o Discord.": { en: "Your session ended. Sign in again with Discord.", es: "Tu sesión terminó. Vuelve a entrar con Discord.", hi: "आपका सत्र समाप्त हो गया। Discord से फिर से साइन इन करें।", ja: "セッションが終了しました。Discord でもう一度サインインしてください。", ko: "세션이 종료되었습니다. Discord로 다시 로그인하세요." },
  "O login expirou": { en: "The login expired", es: "El inicio de sesión caducó", hi: "लॉगिन की समय-सीमा खत्म हो गई", ja: "ログインの有効期限が切れました", ko: "로그인이 만료되었습니다" },
  "Passou tempo demais entre o site e o app. É só entrar de novo.": {
    en: "Too much time passed between the site and the app. Just sign in again.", es: "Pasó demasiado tiempo entre el sitio y la app. Solo vuelve a entrar.",
    hi: "साइट और ऐप के बीच बहुत समय लग गया। बस फिर से साइन इन करें।", ja: "サイトとアプリの間で時間がかかりすぎました。もう一度サインインしてください。", ko: "사이트와 앱 사이에 시간이 너무 지났습니다. 다시 로그인하면 됩니다." },
  "Sem conexão com o site": { en: "Can't reach the site", es: "Sin conexión con el sitio", hi: "साइट से कनेक्शन नहीं है", ja: "サイトに接続できません", ko: "사이트에 연결할 수 없습니다" },
  "Tente de novo em instantes.": { en: "Try again in a moment.", es: "Inténtalo de nuevo en unos instantes.", hi: "थोड़ी देर में फिर से कोशिश करें।", ja: "しばらくしてからもう一度お試しください。", ko: "잠시 후 다시 시도하세요." },
  "Sem conexão com o site. Confira a internet e tente de novo.": { en: "Can't reach the site. Check your internet and try again.", es: "Sin conexión con el sitio. Revisa internet e inténtalo de nuevo.", hi: "साइट से कनेक्शन नहीं है। इंटरनेट जाँचें और फिर से कोशिश करें।", ja: "サイトに接続できません。インターネットを確認してもう一度お試しください。", ko: "사이트에 연결할 수 없습니다. 인터넷을 확인하고 다시 시도하세요." },
  "O site não respondeu. Tente de novo em instantes.": { en: "The site didn't respond. Try again in a moment.", es: "El sitio no respondió. Inténtalo de nuevo en unos instantes.", hi: "साइट ने जवाब नहीं दिया। थोड़ी देर में फिर से कोशिश करें।", ja: "サイトが応答しませんでした。しばらくしてからもう一度お試しください。", ko: "사이트가 응답하지 않았습니다. 잠시 후 다시 시도하세요." },
  "Resposta inesperada do site.": { en: "Unexpected reply from the site.", es: "Respuesta inesperada del sitio.", hi: "साइट से अप्रत्याशित जवाब।", ja: "サイトから予期しない応答がありました。", ko: "사이트에서 예상치 못한 응답이 왔습니다." },
  "Resposta incompleta do site.": { en: "Incomplete reply from the site.", es: "Respuesta incompleta del sitio.", hi: "साइट से अधूरा जवाब।", ja: "サイトからの応答が不完全です。", ko: "사이트 응답이 불완전합니다." },
  "Outro computador": { en: "Another computer", es: "Otro ordenador", hi: "दूसरा कंप्यूटर", ja: "別のコンピューター", ko: "다른 컴퓨터" },
  "Conta ligada a outro PC": { en: "Account linked to another PC", es: "Cuenta vinculada a otro PC", hi: "खाता दूसरे PC से जुड़ा है", ja: "アカウントは別の PC に紐付いています", ko: "계정이 다른 PC에 연결되어 있습니다" },
  "A licença vale para 1 PC por vez. Você pode passar para este PC agora (1 troca a cada 30 dias).": {
    en: "The license works on 1 PC at a time. You can move it to this PC now (1 switch every 30 days).",
    es: "La licencia vale para 1 PC a la vez. Puedes pasarla a este PC ahora (1 cambio cada 30 días).",
    hi: "लाइसेंस एक समय में 1 PC पर चलता है। आप इसे अभी इस PC पर ला सकते हैं (हर 30 दिन में 1 बदलाव)।",
    ja: "ライセンスは一度に 1 台の PC で使えます。今すぐこの PC に移せます（30 日ごとに 1 回）。",
    ko: "라이선스는 한 번에 PC 1대에서만 쓸 수 있습니다. 지금 이 PC로 옮길 수 있습니다(30일마다 1회)." },
  "USAR ESTE PC": { en: "USE THIS PC", es: "USAR ESTE PC", hi: "यह PC इस्तेमाल करें", ja: "この PC を使う", ko: "이 PC 사용" },
  "PC DA LICENÇA": { en: "LICENSED PC", es: "PC DE LA LICENCIA", hi: "लाइसेंस वाला PC", ja: "ライセンスの PC", ko: "라이선스 PC" },
  "A licença está em outro PC. Entre de novo com o Discord para passar para este.": {
    en: "The license is on another PC. Sign in again with Discord to move it to this one.", es: "La licencia está en otro PC. Vuelve a entrar con Discord para pasarla a este.",
    hi: "लाइसेंस दूसरे PC पर है। इसे इस PC पर लाने के लिए Discord से फिर से साइन इन करें।", ja: "ライセンスは別の PC にあります。この PC に移すには Discord でもう一度サインインしてください。", ko: "라이선스가 다른 PC에 있습니다. 이 PC로 옮기려면 Discord로 다시 로그인하세요." },
  "A licença vale para 1 PC por vez e a troca deste mês já foi usada. Precisa de ajuda? Fale com a BLACK HOLE no Discord.": {
    en: "The license works on 1 PC at a time and this month's switch was already used. Need help? Talk to BLACK HOLE on Discord.",
    es: "La licencia vale para 1 PC a la vez y el cambio de este mes ya se usó. ¿Necesitas ayuda? Habla con BLACK HOLE en Discord.",
    hi: "लाइसेंस एक समय में 1 PC पर चलता है और इस महीने का बदलाव इस्तेमाल हो चुका है। मदद चाहिए? Discord पर BLACK HOLE से बात करें।",
    ja: "ライセンスは一度に 1 台の PC で使え、今月の切り替えはすでに使用済みです。お困りの場合は Discord で BLACK HOLE に連絡してください。",
    ko: "라이선스는 한 번에 PC 1대에서만 쓸 수 있고 이번 달 변경은 이미 사용했습니다. 도움이 필요하면 Discord에서 BLACK HOLE에 문의하세요." },
  "Próxima troca liberada em": { en: "Next switch available on", es: "Próximo cambio disponible el", hi: "अगला बदलाव उपलब्ध होगा", ja: "次の切り替えが可能になる日:", ko: "다음 변경 가능일:" },
  "Sem licença ativa": { en: "No active license", es: "Sin licencia activa", hi: "कोई सक्रिय लाइसेंस नहीं", ja: "有効なライセンスがありません", ko: "활성 라이선스 없음" },
  "Esta conta não tem o Hermes ativo.": { en: "This account doesn't have Hermes active.", es: "Esta cuenta no tiene Hermes activo.", hi: "इस खाते में Hermes सक्रिय नहीं है।", ja: "このアカウントでは Hermes が有効になっていません。", ko: "이 계정은 Hermes가 활성화되어 있지 않습니다." },
  "Esta conta não tem plano do Hermes.": { en: "This account has no Hermes plan.", es: "Esta cuenta no tiene plan de Hermes.", hi: "इस खाते में Hermes प्लान नहीं है।", ja: "このアカウントには Hermes のプランがありません。", ko: "이 계정에는 Hermes 플랜이 없습니다." },
  "O seu plano do Hermes venceu.": { en: "Your Hermes plan has expired.", es: "Tu plan de Hermes venció.", hi: "आपका Hermes प्लान समाप्त हो गया है।", ja: "Hermes のプランの期限が切れました。", ko: "Hermes 플랜이 만료되었습니다." },
  "Licença revogada pela organização.": { en: "License revoked by the organization.", es: "Licencia revocada por la organización.", hi: "संगठन ने लाइसेंस रद्द कर दिया।", ja: "ライセンスは運営によって取り消されました。", ko: "운영진이 라이선스를 취소했습니다." },
  "VER PLANOS": { en: "SEE PLANS", es: "VER PLANES", hi: "प्लान देखें", ja: "プランを見る", ko: "플랜 보기" },
  "CONTA": { en: "ACCOUNT", es: "CUENTA", hi: "खाता", ja: "アカウント", ko: "계정" },
  "Assinou agora? Clique em Entrar com outra conta e entre de novo.": {
    en: "Just subscribed? Click Use another account and sign in again.", es: "¿Acabas de suscribirte? Haz clic en Entrar con otra cuenta y vuelve a entrar.",
    hi: "अभी सब्सक्राइब किया? दूसरे खाते से साइन इन करें पर क्लिक करें और फिर से साइन इन करें।", ja: "購入したばかりですか？「別のアカウントでサインイン」を押して、もう一度サインインしてください。", ko: "방금 구독했나요? 다른 계정으로 로그인을 눌러 다시 로그인하세요." },
  "Acesso da equipe BLACK HOLE.": { en: "BLACK HOLE team access.", es: "Acceso del equipo BLACK HOLE.", hi: "BLACK HOLE टीम की पहुँच।", ja: "BLACK HOLE チームのアクセス。", ko: "BLACK HOLE 팀 접근 권한." },
  "Licença ativa até": { en: "License active until", es: "Licencia activa hasta el", hi: "लाइसेंस सक्रिय है, तारीख तक:", ja: "ライセンス有効期限:", ko: "라이선스 유효 기한:" },
  "Licença ativa.": { en: "License active.", es: "Licencia activa.", hi: "लाइसेंस सक्रिय है।", ja: "ライセンスは有効です。", ko: "라이선스가 활성 상태입니다." },
  "Bem-vindo!": { en: "Welcome!", es: "¡Bienvenido!", hi: "स्वागत है!", ja: "ようこそ！", ko: "환영합니다!" },
  "ABRINDO…": { en: "OPENING…", es: "ABRIENDO…", hi: "खुल रहा है…", ja: "起動中…", ko: "여는 중…" },
  "Login pelo site da BLACK HOLE · 1 PC por conta": { en: "Login through the BLACK HOLE site · 1 PC per account", es: "Inicio de sesión por el sitio de BLACK HOLE · 1 PC por cuenta", hi: "BLACK HOLE साइट से लॉगिन · हर खाते पर 1 PC", ja: "BLACK HOLE のサイトでログイン · 1 アカウントにつき PC 1 台", ko: "BLACK HOLE 사이트로 로그인 · 계정당 PC 1대" },
  "Pronto!": { en: "Done!", es: "¡Listo!", hi: "हो गया!", ja: "完了！", ko: "완료!" },
  "Pode fechar esta aba e voltar para o Hermes.": { en: "You can close this tab and go back to Hermes.", es: "Puedes cerrar esta pestaña y volver a Hermes.", hi: "आप यह टैब बंद करके Hermes पर वापस जा सकते हैं।", ja: "このタブを閉じて Hermes に戻ってください。", ko: "이 탭을 닫고 Hermes로 돌아가세요." },
  "Este link não é do login atual. Volte para o Hermes e clique em Entrar com Discord.": {
    en: "This link isn't from the current login. Go back to Hermes and click Sign in with Discord.", es: "Este enlace no es del inicio de sesión actual. Vuelve a Hermes y haz clic en Entrar con Discord.",
    hi: "यह लिंक मौजूदा लॉगिन का नहीं है। Hermes पर वापस जाएँ और Discord से साइन इन करें पर क्लिक करें।", ja: "このリンクは現在のログインのものではありません。Hermes に戻って「Discord でサインイン」をクリックしてください。", ko: "이 링크는 현재 로그인의 것이 아닙니다. Hermes로 돌아가 Discord로 로그인을 누르세요." },
  "A licença desta conta não está mais ativa.": { en: "This account's license is no longer active.", es: "La licencia de esta cuenta ya no está activa.", hi: "इस खाते का लाइसेंस अब सक्रिय नहीं है।", ja: "このアカウントのライセンスは有効ではなくなりました。", ko: "이 계정의 라이선스가 더 이상 활성 상태가 아닙니다." },
  "Esta conta foi ligada a outro PC.": { en: "This account was linked to another PC.", es: "Esta cuenta se vinculó a otro PC.", hi: "यह खाता दूसरे PC से जोड़ दिया गया।", ja: "このアカウントは別の PC に紐付けられました。", ko: "이 계정이 다른 PC에 연결되었습니다." },
  "Faz dias que o Hermes não consegue conferir a licença. Conecte à internet e entre de novo.": {
    en: "Hermes hasn't been able to check the license for days. Connect to the internet and sign in again.", es: "Hace días que Hermes no puede comprobar la licencia. Conéctate a internet y vuelve a entrar.",
    hi: "कई दिनों से Hermes लाइसेंस नहीं जाँच पाया है। इंटरनेट से जुड़ें और फिर से साइन इन करें।", ja: "Hermes が数日間ライセンスを確認できていません。インターネットに接続して、もう一度サインインしてください。", ko: "Hermes가 며칠 동안 라이선스를 확인하지 못했습니다. 인터넷에 연결하고 다시 로그인하세요." },
  "Licença": { en: "License", es: "Licencia", hi: "लाइसेंस", ja: "ライセンス", ko: "라이선스" },
  "Termine a etapa em andamento; depois o Hermes vai pedir o login de novo.": {
    en: "Finish the step in progress; then Hermes will ask you to sign in again.", es: "Termina la etapa en curso; después Hermes pedirá iniciar sesión de nuevo.",
    hi: "चल रहा चरण पूरा करें; फिर Hermes दोबारा लॉगिन माँगेगा।", ja: "実行中のステップを終えてください。その後 Hermes が再ログインを求めます。", ko: "진행 중인 단계를 마치세요. 그다음 Hermes가 다시 로그인을 요청합니다." },
  "Sair da conta?": { en: "Sign out?", es: "¿Cerrar sesión?", hi: "खाते से साइन आउट करें?", ja: "サインアウトしますか？", ko: "로그아웃할까요?" },
  "O login some deste PC e o Hermes pede o Discord de novo. A licença continua ligada a este PC.": {
    en: "The login is removed from this PC and Hermes asks for Discord again. The license stays linked to this PC.",
    es: "El inicio de sesión se borra de este PC y Hermes vuelve a pedir Discord. La licencia sigue vinculada a este PC.",
    hi: "लॉगिन इस PC से हट जाएगा और Hermes फिर से Discord माँगेगा। लाइसेंस इसी PC से जुड़ा रहेगा।",
    ja: "この PC からログインが消え、Hermes は再び Discord を求めます。ライセンスはこの PC に紐付いたままです。",
    ko: "이 PC에서 로그인이 지워지고 Hermes가 다시 Discord를 요청합니다. 라이선스는 이 PC에 계속 연결됩니다." },
  "Você saiu da conta. Entre de novo para usar o Hermes.": { en: "You signed out. Sign in again to use Hermes.", es: "Cerraste sesión. Vuelve a entrar para usar Hermes.", hi: "आपने साइन आउट किया। Hermes इस्तेमाल करने के लिए फिर से साइन इन करें।", ja: "サインアウトしました。Hermes を使うにはもう一度サインインしてください。", ko: "로그아웃했습니다. Hermes를 사용하려면 다시 로그인하세요." },
  "Este PC": { en: "This PC", es: "Este PC", hi: "यह PC", ja: "この PC", ko: "이 PC" },
  "SAIR DA CONTA": { en: "SIGN OUT", es: "CERRAR SESIÓN", hi: "साइन आउट", ja: "サインアウト", ko: "로그아웃" },
  "Sair da conta": { en: "Sign out", es: "Cerrar sesión", hi: "साइन आउट", ja: "サインアウト", ko: "로그아웃" },
  "Equipe BLACK HOLE": { en: "BLACK HOLE team", es: "Equipo BLACK HOLE", hi: "BLACK HOLE टीम", ja: "BLACK HOLE チーム", ko: "BLACK HOLE 팀" },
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
