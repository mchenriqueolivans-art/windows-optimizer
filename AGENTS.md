# NEX Performance - regras permanentes de trabalho

Este arquivo orienta qualquer agente ou desenvolvedor que continuar o projeto.

## Missao do produto

Construir um aplicativo Windows confiavel para diagnostico, otimizacao reversivel e preparacao para jogos. O codigo e o visual do RESET EXPLODE sao a fundacao principal; o fluxo de otimizacao, Anti-Cheat e demais modulos do NEX Optimizer entram como funcoes adicionais dentro dessa base.

## Como trabalhar neste PC

- Trabalhar somente dentro de `C:\Users\Henrique\Pictures\teste\NEX-Performance`, salvo pedido explicito do usuario.
- Tratar `ResetExplode` e `NEXT-Optimizer` como fontes de referencia; nao alterar esses projetos originais durante a construcao deste aplicativo.
- Preservar a estrutura visual, os componentes, os graficos e a telemetria do RESET. Nao redesenhar o produto do zero sem pedido explicito.
- Adicionar ou remover funcoes de forma cirurgica sobre a base do RESET, mantendo o aplicativo executavel a cada marco.
- Antes de editar, verificar o diretorio atual, a raiz Git e o estado do repositorio.
- Preservar alteracoes existentes do usuario e nunca usar comandos destrutivos como `git reset --hard`.
- Nao copiar credenciais, bancos, `.env`, tokens ou configuracoes privadas dos projetos de origem.
- Toda informacao exibida como real deve vir do Windows ou de uma medicao local. Nunca inventar FPS, temperatura, pontuacao, compatibilidade ou ganho de desempenho.
- Alteracoes no Windows devem ser documentadas, reversiveis e guardar o valor original antes da primeira mudanca.
- Nao desativar Defender, UAC, Secure Boot ou protecoes de Anti-Cheat em nome de desempenho.
- Integridade de Memoria (HVCI) e desligada na Etapa 1 (botao 1) por decisao do dono em 11/12/2026, com o valor anterior salvo e volta pelo Desfazer. Nao tratar como violacao nas auditorias.
- Windows Update pode ser bloqueado pelo fluxo de otimizacao (decisao do dono em 22/11/2026), sempre com o estado anterior salvo, botao "Religar" visivel e lembrete de que esta desligado.
- O aplicativo so reinicia o Windows depois de um clique em "Reiniciar agora"; o aviso oferece "Adiar 10 minutos" e nunca aparece por cima de um jogo aberto.
- Funcoes experimentais, de overclock ou dependentes de hardware devem ficar fora do fluxo principal e mostrar compatibilidade antes de habilitar controles.
- Se sensores estiverem indisponiveis, mostrar `Indisponivel`; nunca usar zero, traco ou valor padrao como se fosse uma leitura valida.
- Antes de declarar uma tarefa concluida, compilar e executar os testes relevantes. Para mudancas visuais, abrir o aplicativo e verificar a tela.
- Manter o aplicativo aberto ao final de cada marco visual para o usuario acompanhar.

## Arquitetura de produto

- `Visao geral`: hardware e indicadores reais, recomendacoes explicaveis e acesso ao proximo passo.
- `Otimizar`: unica entrada do fluxo. Antes da conclusao mostra diagnostico e preparacao segura; depois de uma conclusao verificada muda o rotulo para `Modo de Jogo` e exibe a sessao temporaria na mesma pagina. Um botao por vez: Preparar, reinicio, Otimizar, reinicio, Modo de Jogo. O Modo de Jogo ativa uma vez por inicializacao.
- `Anti-Cheat`: somente leitura e diagnostico de TPM, Secure Boot, integridade e servicos reconhecidos.
- `Defender`: modulo reservado para a funcao exclusiva que sera definida pelo usuario.
- Removidos do aplicativo (22/11/2026): Biblioteca, FPS estimado, Gargalo, Overlay, Benchmark, Stress test, Overclock, Instalar apps, Drivers, Integracao (iluminacao RGB) e o grupo RESET MAKER inteiro (Portas COM e Drivers seriais, com a pasta `Drivers\` de pacotes de driver de terceiros). Nao ha mais paginas nem codigo dessas funcoes; nao recria-las sem pedido explicito.
- Menu atual (itens simples, sem grupos recolhiveis): Visao geral, Otimizar, Anti-Cheat, Defender, separador, Meu PC, Inicializacao.
- `Teste de Dispositivo` (`PageDevices`, 16/12/2026): Teste de Som (tons esquerda/direita/grave/agudo), Teste de Voz (barra de volume, ouvir a propria voz, gravar 5 s e analisar), Teste de Teclado (ABNT2 na tela, tempo apertada, maximo de teclas juntas) e Teste de Rede (veio de Meu PC). Audio pelo winmm (`AudioTest.cs`), sem biblioteca de fora; nada e gravado. Microfone e teclado desligam ao sair da pagina.
- `Meu PC` (`PageMyPc`) e uma pagina unica com rolagem vertical e cinco secoes nesta ordem: Sistema (`SecSystem`), Placa de video (`SecGpu`), Discos (`SecDisks`), Energia (`SecEnergy`); a Rede (`SecNet`) mudou para Teste de Dispositivo em 16/12/2026. Nao voltar a separar em paginas sem pedido explicito. Ao abrir a pagina, `RefreshMyPc` rele Discos e Energia; Sistema e Placa de video chegam prontos de `LoadHardwareAsync`; Rede so roda no botao TESTAR. A pagina nao cria temporizador proprio. Os atalhos "VER" da Visao geral abrem a pagina ja na secao (`OpenMyPcSection`).
- A pagina Sensores e a lista "SENSORES AO VIVO" da placa de video foram removidas (22/11/2026); nao recria-las sem pedido explicito. `SensorMonitor` (LibreHardwareMonitor) continua, lido uma vez por segundo pelo temporizador geral da janela, para alimentar o grafico e a tabela da Visao geral, o rodape do menu (temperatura e carga de CPU/GPU), o aviso de sensores da CPU, a saude dos discos, a energia e o relatorio exportado.
- `UsbCleaner.cs` ficou somente com a listagem de dispositivos (`UsbDevice` + `List`), usada pelos avisos de dispositivo USB conectado/desconectado; nao limpa nem altera nada. `AppSettings.ComDbBackup` e mantido sem tela para nao apagar do `settings.json` um backup de numeros COM ja gravado pelo antigo RESET MAKER.
- Motor de jogos: `GameLibrary.cs` e `Vdf.cs` (deteccao de jogos instalados) alimentam a escolha do jogo do Modo de Jogo (`GamePickerWindow.cs`, lembrada em `AppSettings.GameModeGameKey`); o botao MODO DE JOGO (`MainWindow.GameMode.cs`) planeja com `GameModePlanner` e executa com `GameModeExecutor`, depois libera memoria e limpa o cache de DNS; no modo de teste so planeja e mostra o que fecharia. `GameLauncher.cs` e `GamePreferenceRestoreService.cs` continuam sem tela.
- Conta: "Desfazer otimizacao" restaura tudo pelo diario (`RestoreRuntime.RestoreAll`) e volta o ciclo ao botao 1; "Religar" restaura so o Windows Update (`WindowsUpdateRestoreScope`); DESINSTALAR chama `BlackHole.exe --uninstall` (desligado no modo de teste e sem administrador). O desinstalador usa `RestoreAllAdapter`; a tarefa de logon, quando o app sumiu e tudo voltou, roda `--uninstall --quiet`.

## Criterios de qualidade

- Interface em portugues primeiro, responsiva para 1366x768 ou superior.
- Tema escuro, alto contraste, tipografia legivel e estados claros.
- Botoes devem dizer a acao real que executam.
- Cada alteracao persistente precisa de restauracao individual ou global.
- A validade de sete dias deve ser baseada na ultima otimizacao concluida com sucesso, nao apenas no clique do botao.
- O Modo de Jogo deve restaurar configuracoes temporarias quando a sessao terminar ou o app for aberto novamente apos interrupcao.

