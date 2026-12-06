# Translating the Hermes Optimizer interface

Hermes Optimizer is a Windows desktop app that optimizes gaming PCs. Its interface is in Brazilian Portuguese (pt-BR). The app shows the translation in place of the Portuguese text at the moment that text appears on screen. The owner's top priority is **correct translations with no typos**. Wrong or sloppy text is worse than slow work.

## Files
- Input: `chunks/chunk_01.json` … `chunk_12.json`. Each one is an array of `{ "k": "<Portuguese text>", "ctx": "<file: line of code or XAML element>" }`. `ctx` is only context for you.
- Output: `out/<lang>/chunk_NN.json`, one file per input batch. It is a JSON **object** `{ "<k exactly as in the input>": "<translation>" }` that contains ALL the `k` values of the batch and nothing else.
- Checker: `node validate.js <lang>` (or `node validate.js <lang> chunk_03` for a single batch). Run it after each batch. Fix every ERRO. Check every AVISO, too, because most of them are untranslated text.

Write the files as UTF-8 and validate that the JSON parses. Quotes and backslashes inside strings must be escaped (`\"`, `\\`, `\n`).

## Mandatory rules
1. **Placeholders** `{0}`, `{1}`… must stay exactly the same, the same number of times. You may change their order to fit the grammar. They are filled in at runtime with numbers, names or other already-translated pieces. Look at `ctx` to see what goes in each one. `{{` and `}}` are literal braces: keep them.
2. Keep line breaks (`\n`), leading/trailing spaces, and separators like ` · `, `…`, `—`, `:`, `/`.
3. **Text that is not Portuguese meant for the user** goes back **unchanged**: process/file names, code identifiers, technical values (e.g. "DWord", "PCIe 4.0", "TPM", "CUDA", "WHQL"), game/app/brand/hardware names ("League of Legends", "Steam", "NVIDIA", "Ryzen", "Discord"), and the brands **Hermes**, **Hermes Optimizer**, **BLACK HOLE**, **Anti-Cheat**, **Windows**, **Pix**, **Secure Boot**, **DNS**, **BIOS**, **XMP/EXPO**.
4. Text in ALL CAPS in Portuguese (buttons, labels) → ALL CAPS in English/Spanish. Hindi, Japanese and Korean have no capital letters: just translate.
5. Use Microsoft's official names in Windows for that language when they exist (e.g. Task Manager, Device Manager, Windows Update, power plan, notification area, Game Bar, Startup apps, Windows Security, Core isolation / Memory integrity, Virtualization-based Security).
6. Short tone of a modern app, clear for a layperson. Speak to the user like this:
   - en: "you", direct.
   - es: neutral Latin American Spanish, "tú", informal.
   - hi: Standard Hindi in Devanagari script, "आप". Keep common English technical terms in Devanagari or Latin as Indian Windows does (e.g. "PC", "Windows", "DNS", "गेम", "ऑप्टिमाइज़").
   - ja: polite (です/ます) in sentences; short labels and buttons without です. Natural Japanese, no spaces between words.
   - ko: polite (-합니다 / -하세요) in sentences; short labels and buttons as nouns or short verbs.
7. Short words: use `ctx` to choose the meaning. For example, "Tarde" in the schedule is "Afternoon"; "Alto" is high (priority/performance); "Nota" is "Score"; "Bandeja" is the notification area.
8. Do NOT invent content, do NOT add explanations, do NOT leave a translator's note. Fragments (e.g. "arquivo apagado", " pts") are pieces of sentences glued together by the code. Translate the fragment so it fits on its own and keep the spaces.
9. Number formatting and units stay as they are (MB, GB, ms, MHz, °C, %).
10. Be careful with typos and accents. Re-read each batch before saving it.

## Glossary (use these exact terms)
| pt-BR | en | es | hi | ja | ko |
|---|---|---|---|---|---|
| Dashboard | Dashboard | Panel | डैशबोर्ड | ダッシュボード | 대시보드 |
| Meu PC | My PC | Mi PC | मेरा PC | マイPC | 내 PC |
| Diagnóstico | Diagnostics | Diagnóstico | निदान | 診断 | 진단 |
| Inicialização (programas com o Windows) | Startup | Inicio | स्टार्टअप | スタートアップ | 시작 프로그램 |
| Manutenção / Manutenção Programada | Maintenance / Scheduled Maintenance | Mantenimiento / Mantenimiento programado | रखरखाव / शेड्यूल्ड रखरखाव | メンテナンス / 定期メンテナンス | 유지 관리 / 예약 유지 관리 |
| Configurações | Settings | Configuración | सेटिंग्स | 設定 | 설정 |
| Otimizar / Otimização | Optimize / Optimization | Optimizar / Optimización | ऑप्टिमाइज़ करें / ऑप्टिमाइज़ेशन | 最適化 | 최적화 |
| OTIMIZAR AGORA | OPTIMIZE NOW | OPTIMIZAR AHORA | अभी ऑप्टिमाइज़ करें | 今すぐ最適化 | 지금 최적화 |
| Modo de Jogo | Game Mode | Modo Juego | गेम मोड | ゲームモード | 게임 모드 |
| Desfazer | Undo | Deshacer | पूर्ववत करें | 元に戻す | 되돌리기 |
| Restaurar / Restauração | Restore | Restaurar / Restauración | पुनर्स्थापित करें / पुनर्स्थापना | 復元 | 복원 |
| arquivos temporários | temporary files | archivos temporales | अस्थायी फ़ाइलें | 一時ファイル | 임시 파일 |
| Desempenho | Performance | Rendimiento | प्रदर्शन | パフォーマンス | 성능 |
| Assinatura (plano pago) | Subscription | Suscripción | सदस्यता | サブスクリプション | 구독 |
| Conta | Account | Cuenta | खाता | アカウント | 계정 |
| placa de vídeo | graphics card | tarjeta gráfica | ग्राफ़िक्स कार्ड | グラフィックカード | 그래픽 카드 |
| processador | processor | procesador | प्रोसेसर | プロセッサー | 프로세서 |
| memória (RAM) | memory (RAM) | memoria (RAM) | मेमोरी (RAM) | メモリ (RAM) | 메모리(RAM) |
| plano de energia | power plan | plan de energía | पावर प्लान | 電源プラン | 전원 관리 옵션 |
| Nota (0–100) | Score | Puntuación | स्कोर | スコア | 점수 |
| Gerenciador de Tarefas | Task Manager | Administrador de tareas | टास्क मैनेजर | タスク マネージャー | 작업 관리자 |
| administrador | administrator | administrador | व्यवस्थापक | 管理者 | 관리자 |
| modo de teste | test mode | modo de prueba | टेस्ट मोड | テストモード | 테스트 모드 |
| Ligado / Desligado | On / Off | Activado / Desactivado | चालू / बंद | オン / オフ | 켜짐 / 꺼짐 |
| Ativar | Enable / Turn on | Activar | चालू करें | 有効にする | 켜기 |
| Em breve | Coming soon | Próximamente | जल्द आ रहा है | 近日公開 | 곧 제공 |
| Ativo (idioma ativo) | Active | Activo | सक्रिय | 使用中 | 사용 중 |

Days of the week (dom, seg, ter, qua, qui, sex, sáb / domingo…sábado) and the periods Manhã/Tarde/Noite: use each language's normal short and long forms (en Sun/Sunday; es dom/domingo; hi रवि/रविवार; ja 日/日曜日; ko 일/일요일).
