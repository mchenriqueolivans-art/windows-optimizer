// Atualização automática (3 Dez 2026): botão ATUALIZAR AGORA, download, instalação e aviso de atualizado.
// Junta em extra/<lang>.json.
const fs = require('fs');
const T = {
  "Atualização disponível": { en: "Update available", es: "Actualización disponible", hi: "अपडेट उपलब्ध है", ja: "アップデートがあります", ko: "업데이트 가능" },
  "Versão {0} pronta. Clique em ATUALIZAR AGORA.": { en: "Version {0} is ready. Click UPDATE NOW.", es: "La versión {0} está lista. Haz clic en ACTUALIZAR AHORA.", hi: "वर्ज़न {0} तैयार है। अभी अपडेट करें पर क्लिक करें।", ja: "バージョン {0} の準備ができました。「今すぐ更新」をクリックしてください。", ko: "버전 {0}이(가) 준비되었습니다. 지금 업데이트를 클릭하세요." },
  "ATUALIZANDO": { en: "UPDATING", es: "ACTUALIZANDO", hi: "अपडेट हो रहा है", ja: "更新中", ko: "업데이트 중" },
  "ATUALIZAR AGORA": { en: "UPDATE NOW", es: "ACTUALIZAR AHORA", hi: "अभी अपडेट करें", ja: "今すぐ更新", ko: "지금 업데이트" },
  "Versão {0} disponível · o app fecha e abre sozinho": { en: "Version {0} available · the app closes and reopens by itself", es: "Versión {0} disponible · la app se cierra y se abre sola", hi: "वर्ज़न {0} उपलब्ध · ऐप अपने आप बंद होकर फिर खुलेगा", ja: "バージョン {0} が利用可能 · アプリは自動で閉じて再起動します", ko: "버전 {0} 사용 가능 · 앱이 알아서 닫혔다가 다시 열립니다" },
  "Modo teste": { en: "Test mode", es: "Modo de prueba", hi: "टेस्ट मोड", ja: "テストモード", ko: "테스트 모드" },
  "A versão {0} seria baixada e instalada. Nada foi alterado.": { en: "Version {0} would be downloaded and installed. Nothing was changed.", es: "La versión {0} se descargaría e instalaría. No se cambió nada.", hi: "वर्ज़न {0} डाउनलोड और इंस्टॉल होता। कुछ भी नहीं बदला गया।", ja: "バージョン {0} がダウンロードされてインストールされます。何も変更していません。", ko: "버전 {0}이(가) 다운로드되어 설치될 예정입니다. 아무것도 바뀌지 않았습니다." },
  "Uma etapa está em andamento. Atualize depois que ela terminar.": { en: "A step is in progress. Update after it finishes.", es: "Hay una etapa en curso. Actualiza cuando termine.", hi: "एक चरण चल रहा है। उसके खत्म होने के बाद अपडेट करें।", ja: "ステップを実行中です。終わってから更新してください。", ko: "단계가 진행 중입니다. 끝난 뒤에 업데이트하세요." },
  "Versão {0} ({1} MB). O Hermes baixa a versão nova, fecha, instala por cima e abre sozinho. Configurações, login e o histórico do Desfazer continuam; os arquivos da versão antiga são apagados.": { en: "Version {0} ({1} MB). Hermes downloads the new version, closes, installs over the current one and reopens by itself. Settings, login and the Undo history stay; the old version's files are deleted.", es: "Versión {0} ({1} MB). Hermes descarga la versión nueva, se cierra, la instala encima y se abre solo. La configuración, la sesión y el historial de Deshacer se mantienen; los archivos de la versión anterior se borran.", hi: "वर्ज़न {0} ({1} MB)। Hermes नया वर्ज़न डाउनलोड करेगा, बंद होगा, उसके ऊपर इंस्टॉल करेगा और अपने आप खुल जाएगा। सेटिंग्स, लॉगिन और Undo का इतिहास बने रहेंगे; पुराने वर्ज़न की फ़ाइलें मिटा दी जाएँगी।", ja: "バージョン {0} ({1} MB)。Hermes が新しいバージョンをダウンロードし、閉じて上書きインストールし、自動で再起動します。設定、ログイン、元に戻す履歴はそのまま残り、古いバージョンのファイルは削除されます。", ko: "버전 {0} ({1} MB). Hermes가 새 버전을 내려받고, 닫힌 뒤 덮어서 설치하고 알아서 다시 열립니다. 설정, 로그인, 되돌리기 기록은 그대로이며 이전 버전의 파일은 삭제됩니다." },
  "Novidades:": { en: "What's new:", es: "Novedades:", hi: "नया क्या है:", ja: "新機能:", ko: "새로운 점:" },
  "Atualizar o Hermes?": { en: "Update Hermes?", es: "¿Actualizar Hermes?", hi: "Hermes अपडेट करें?", ja: "Hermes を更新しますか?", ko: "Hermes를 업데이트할까요?" },
  "ATUALIZAR": { en: "UPDATE", es: "ACTUALIZAR", hi: "अपडेट करें", ja: "更新", ko: "업데이트" },
  "AGORA NÃO": { en: "NOT NOW", es: "AHORA NO", hi: "अभी नहीं", ja: "今はしない", ko: "나중에" },
  "Instalando…": { en: "Installing…", es: "Instalando…", hi: "इंस्टॉल हो रहा है…", ja: "インストール中…", ko: "설치 중…" },
  "O download demorou demais.": { en: "The download took too long.", es: "La descarga tardó demasiado.", hi: "डाउनलोड में बहुत ज़्यादा समय लगा।", ja: "ダウンロードに時間がかかりすぎました。", ko: "다운로드가 너무 오래 걸렸습니다." },
  "Não deu para atualizar": { en: "Couldn't update", es: "No se pudo actualizar", hi: "अपडेट नहीं हो सका", ja: "更新できませんでした", ko: "업데이트하지 못했습니다" },
  "O Hermes instalado não foi alterado.": { en: "The installed Hermes was not changed.", es: "El Hermes instalado no se modificó.", hi: "इंस्टॉल किया हुआ Hermes नहीं बदला गया।", ja: "インストール済みの Hermes は変更されていません。", ko: "설치된 Hermes는 바뀌지 않았습니다." },
  "Baixando a atualização… {0}%": { en: "Downloading the update… {0}%", es: "Descargando la actualización… {0}%", hi: "अपडेट डाउनलोड हो रहा है… {0}%", ja: "アップデートをダウンロード中… {0}%", ko: "업데이트 내려받는 중… {0}%" },
  "Hermes atualizado": { en: "Hermes updated", es: "Hermes actualizado", hi: "Hermes अपडेट हो गया", ja: "Hermes を更新しました", ko: "Hermes 업데이트 완료" },
  "Versão {0} instalada. Os arquivos da versão antiga foram apagados.": { en: "Version {0} installed. The old version's files were deleted.", es: "Versión {0} instalada. Se borraron los archivos de la versión anterior.", hi: "वर्ज़न {0} इंस्टॉल हो गया। पुराने वर्ज़न की फ़ाइलें मिटा दी गईं।", ja: "バージョン {0} をインストールしました。古いバージョンのファイルは削除しました。", ko: "버전 {0}이(가) 설치되었습니다. 이전 버전의 파일은 삭제했습니다." },
  "A atualização não terminou.": { en: "The update didn't finish.", es: "La actualización no terminó.", hi: "अपडेट पूरा नहीं हुआ।", ja: "アップデートが完了しませんでした。", ko: "업데이트가 끝나지 않았습니다." },
};
for (const lang of ['en', 'es', 'hi', 'ja', 'ko']) {
  const file = 'extra/' + lang + '.json';
  const cur = JSON.parse(fs.readFileSync(file, 'utf8'));
  for (const [k, v] of Object.entries(T)) { if (!v[lang]) throw new Error('faltou ' + lang + ': ' + k); if (cur[k] && cur[k] !== v[lang]) console.log('já existia: ' + k + ' → ' + cur[k]); else cur[k] = v[lang]; }
  fs.writeFileSync(file, JSON.stringify(cur, null, 1), 'utf8');
}
console.log(Object.keys(T).length + ' textos');
