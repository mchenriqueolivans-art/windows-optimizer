# Catálogo de ajustes — o que cada botão faz

Data: 23 Nov 2026. Complementa `2026-11-22-otimizador-modo-de-jogo-design.md`. Fontes: o que o NEX já aplica, o catálogo dos pacotes iGust (`C:\Users\Henrique\Videos\Black-Hole-Cup\analise-p3ninha\CATALOGO-PACOTES-IGUST.md`) e a captura do P3ninha (`...\analise-p3ninha\RELATORIO.md`). As escolhas abaixo são minhas, feitas a pedido do dono ("siga sem perguntar"); cada uma pode ser trocada.

## Regras que valem para todo ajuste

1. **Tem que ter volta.** Todo ajuste grava o valor anterior no diário antes de escrever, confere depois, e sabe restaurar. Sem isso, não entra.
2. **Só restaura o que ainda está como o app deixou.**
3. **Seguro para anti-cheat.** Nunca desligar VBS, HVCI, isolamento de núcleo, hypervisor, Secure Boot, TPM; nunca `testsigning`/`nointegritychecks`/`nx`; nunca prioridade forçada (IFEO) no Riot Client, no Vanguard ou em processo de anti-cheat (desde 3 Dez 2026, a pedido do dono, o jogo da Riot em si — VALORANT, League — recebe prioridade alta).
4. **Nunca:** desligar Defender, firewall, UAC ou SmartScreen; `FeatureSettingsOverride` (mitigações de CPU); remover apps do Windows; remover o pagefile; `netsh winsock reset` e `netsh int ip reset` (não têm volta); apagar arquivo fora de pasta temporária.
5. **Respeitar o hardware.** Notebook (tem bateria) recebe Alto desempenho e o "pacote de desempenho" (limitação de energia, PCIe na tomada, placa de rede, tick dinâmico — pedido do dono, 23 Nov 2026, notebook gamer precisa de FPS mesmo esquentando). Ficam só no desktop os ajustes que não dão FPS e cuidam da bateria/segurança do note: hibernação, tela/suspensão "nunca" e ULPS. Ajuste de NVIDIA só com placa NVIDIA; de AMD só com AMD.
6. **Falha de um item não derruba o resto**, e aparece no relatório. Nada é dado como aplicado sem conferência.
7. **Sem texto na tela.** O painel mostra só o nome curto da etapa e o progresso.

Exceções declaradas à regra 1 (aparecem no diário como "não restaurável", para o relatório ser honesto): arquivos temporários limpos; componentes instalados (Visual C++ 2005 a 2015-2022, DirectX), que ficam no PC.

## Botão 1 — Preparar (termina pedindo reinício)

| # | Etapa | O que faz | Observação |
|---|---|---|---|
| 1.1 | Leitura inicial | Fotografia de tudo que o app sabe alterar + ficha do PC | Só na primeira vez |
| 1.2 | Ponto de restauração | `Checkpoint-Computer` "BLACK HOLE" | Se a Proteção do Sistema estiver desligada, registra e segue |
| 1.3 | Componentes | Instala só o que faltar: Visual C++ 2015-2022, 2013, 2012, 2010, 2008 e 2005 (x64 e x86) e DirectX, sempre o pacote oficial da Microsoft pelo winget, em instalação direta (`--force`: nunca vira atualização que desinstala o anterior; o pacote 2005 x86 do winget reconhece o 2005 x64 como se fosse ele); o DirectX vai pelo instalador exe (o pacote da loja não põe o d3dx9_43.dll no Windows); ativa .NET 3.5 e DirectPlay (DISM). Os Visual C++ 2005–2013 (desde 5 Dez 2026, a pedido do dono) são achados pelo nome em Programas e Recursos e qualquer versão instalada conta (o Hermes não troca o que o PC já tem), menos o 2008, que só conta a partir do 9.0.30729.6161 (as versões do 2008 convivem lado a lado; o 6161 entra ao lado da antiga): 2005–2010 pela entrada "Redistributable", 2012–2013 pelo par "Minimum Runtime" + "Additional Runtime" da mesma arquitetura. Depois de cada instalação, um componente que já estava e sumiu vira falha com o motivo, mostrado na tela. Se o winget passar do tempo (outra instalação segurando a vez dele), os componentes seguintes nem chamam o winget e dizem por quê. No modo de teste o relatório diz que os componentes "seriam instalados". O relatório e a confirmação da etapa mostram os componentes instalados à parte dos ajustes (ficam no PC) | Recursos do Windows voltam ao estado anterior; runtimes ficam |
| 1.4 | Limpeza | Temporários e caches de shader pela quarentena existente; cache de download do Windows Update com `wuauserv` e BITS parados antes e iniciados de novo depois (só os que estavam rodando) | Se um dos dois não parar, o cache não é apagado |
| 1.5 | Visual | Os quatro ajustes atuais (transparência, animações, sombras, atraso de inicialização) + perfil "efeitos mínimos" mantendo suavização de fonte e miniaturas | Não usar `VisualFXSetting=2` cru |
| 1.6 | Segundo plano e privacidade | Apps em segundo plano off **só na preferência do usuário** (`GlobalUserDisabled`; sem a política de máquina `LetAppsRunInBackground`); sugestões na busca off; Bing off só no Windows 10; botão do Copilot off só antes do 24H2; sugestões e anúncios off; telemetria mínima (`AllowTelemetry=1` só quando o atual é maior ou não existe; 0 fica 0); histórico de atividades off; tarefas de telemetria desativadas (as que existirem, inclusive `Microsoft Compatibility Appraiser Exp` do 24H2); `DiagTrack` e `dmwappushservice` para manual | S5, S7, S8, S9, P1, P3, P4, P6, V1 do catálogo |
| 1.7 | Notificações | Toasts off; avisos não críticos da Segurança do Windows silenciados (a proteção continua ligada). **Os avisos do firewall ficam ligados** (sem eles, um programa novo que recebe conexões seria bloqueado sem o pedido de "Permitir") | Se a proteção contra violação bloquear, registra como não aplicado |
| 1.8 | Energia | Plano de energia: **desktop → Desempenho máximo** (Ultimate, `e9a42b02…`, destravado com `-duplicatescheme` se faltar); **notebook → Alto desempenho** (`8c5e7fda…`). Só desktop: hibernação off, tela e suspensão na tomada = nunca. Cada índice é seguido de `powercfg /setactive SCHEME_CURRENT`; religar a hibernação devolve o tipo do arquivo (`/type reduced` ou `full`) | Decisão do dono (23 Nov 2026): notebook agora recebe o plano Alto desempenho (o plano vale para tomada e bateria). Os demais itens de energia continuam só desktop (marca em OLED, bateria) |
| 1.9 | Pagefile | Inicial = RAM; máximo = max(3× RAM, 16 GB), limitado para o disco do sistema ficar com pelo menos 15% livre; se nem o inicial cabe, mantém automático | Nunca remove, nunca fixa num tamanho só |
| 1.10 | DNS | Mede os provedores permitidos e aplica o mais rápido (IPv4) com o motor existente; limpa o cache DNS | Sem escolha manual |
| 1.11 | Windows Update | Sem atualização automática até o usuário religar: `wuauserv` fica (ou volta a ser) **Manual** e o bloqueio é pelas políticas documentadas `NoAutoUpdate=1` e `AUOptions=1` | "Religar" na conta desfaz este item e põe os padrões do Windows (abaixo). Decisão de 23 Nov 2026 a seguir |
| 1.12 | Integridade | `sfc /scannow` | Última etapa; mostra progresso |

### Decisão do Windows Update (auditoria I2/I3, 23 Nov 2026)

O dono quer "nenhuma atualização automática até eu religar". Desligar o `wuauserv` (e `UsoSvc`/`WaaSMedicSvc`) fazia isso, mas também parava a Microsoft Store, o app Xbox e as instalações do Game Pass (erro 0x80070422), o `DISM /Enable-Feature NetFx3` e o caminho principal das definições do Defender. Por isso:

- **Fica:** `wuauserv` em Manual (o Windows o inicia quando a Store, o Xbox ou o Defender pedem); `NoAutoUpdate=1` e `AUOptions=1` (documentados em MS Learn, `waas-wu-settings`): o Windows não baixa nem instala sozinho, e atualizar à mão em Configurações continua possível.
- **Sai:** `UsoSvc` e `WaaSMedicSvc` desativados (não documentado; o `WaaSMedicSvc` é protegido e repara o WU), `DoNotConnectToWindowsUpdateInternetLocations` (só vale com servidor WSUS) e `SetDisableUXWUAccess` (escondia o botão de atualizar à mão). Os alvos continuam na lista permitida, para diários de versões anteriores voltarem.
- **Limite conhecido:** no Windows Home as políticas não são garantidas pela Microsoft; o app não força nada além delas.
- **Religar** (`WindowsUpdateReenable`): depois de devolver o que o app gravou, põe os padrões do Windows — `wuauserv` Manual, `UsoSvc` automático com atraso, `WaaSMedicSvc` Manual —, apaga a pausa em `HKLM\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings` (`Pause*`), remove as políticas que o app sabe gravar e **avisa** das políticas de Windows Update que o app não gravou (WSUS, drivers, versão alvo), sem mexer nelas. Cada mudança passa pelo diário antes de ser gravada: desinstalar devolve o PC exatamente como estava. Serviço que recusar (o `WaaSMedicSvc` é protegido) é relatado e não impede o resto.

## Botão 2 — Otimizar (depois do primeiro reinício; termina pedindo reinício)

| # | Etapa | O que faz | Observação |
|---|---|---|---|
| 2.1 | Jogos | Modo de Jogo on; Game DVR off + extras (`AllowGameDVR=0`, `AppCaptureEnabled=0`, `HistoricalCaptureEnabled=0`, `ShowStartupPanel=0`); **Barra de jogo off por completo** (`UseNexusForGameBarEnabled=0`: o botão Xbox do controle e o Win+G não abrem mais o overlay — decisão do dono, 23 Nov 2026; não toca no driver do controle `XboxGipSvc` nem no Game Pass); otimizações de tela cheia (`GameDVR_FSEBehaviorMode=2`, `GameDVR_HonorUserFSEBehaviorMode=1`); HAGS on se suportado; otimização de jogos em janela; aceleração do mouse off; **teclas de aderência/filtro/alternância off** (StickyKeys/Keyboard Response/ToggleKeys `Flags` — desliga só o atalho que abre a caixa no meio do jogo; volta no Desfazer) | J1–J4, J9 + os atuais |
| 2.2 | Prioridade | MMCSS Games (`GPU Priority=8`, `Priority=6`, `Scheduling Category=High`, `SFIO Priority=High`); `SystemResponsiveness=10`; `NetworkThrottlingIndex=0xFFFFFFFF`; **`NoLazyMode=1`** (MMCSS sem soneca); `Win32PrioritySeparation=38` | J5–J7, R5 |
| 2.3 | Jogos instalados | `IFEO\<exe>\PerfOptions\CpuPriorityClass=3` para os jogos encontrados | Pacote inteiro do jogo (ex.: `VALORANT.exe` + `VALORANT-Win64-Shipping.exe`); exclui Riot Client, Vanguard, anti-cheat, `java.exe`/`javaw.exe`; liga "jogos em janela" por jogo |
| 2.4 | Vídeo | `TdrDelay=5`, `TdrDdiDelay=5` (padrão 2 s; 5 s dá folga a engasgos longos como compilação de shader, e uma GPU travada de verdade congela a tela no máximo 5 s, não 10); NVIDIA: `NvTelemetryContainer` para manual; AMD: ULPS off só em desktop com duas ou mais placas AMD | Por fabricante; ULPS em notebook impediria a GPU dedicada de dormir |
| 2.5 | Energia fina | Suspensão seletiva de USB off (tomada); desktop **e notebook** (pacote de desempenho): `PowerThrottlingOff=1`, PCIe ASPM off (só na tomada), economia de energia da placa de rede off (`PnPCapabilities=24`), menos nas placas com Wake-on-LAN ligado (`*WakeOnMagicPacket`/`*WakeOnPattern`); **subgrupo Processador (só na tomada): Core Parking min=100 (núcleos sempre acordados), modo de boost = agressivo (2), EPP = 0 (desempenho)** | E3–E5, R4; DC (bateria) nunca é tocado |
| 2.6 | Rede | Por interface ativa: `TcpAckFrequency=1`; `DefaultTTL=64`; `TcpTimedWaitDelay=30`. Saíram `TCPNoDelay` e `TcpDelAckTicks` (não lidos desde o Vista) e `MaxUserPort` (trocado pelo `netsh int ipv4 set dynamicport`); continuam na lista permitida para diários antigos | Sem reset de Winsock |
| 2.7 | Serviços | Para manual (nunca desativado): `MapsBroker`, `WMPNetworkSvc`, `Fax`, `RetailDemo`, `PhoneSvc`, `WalletService`, `XblAuthManager`, `XblGameSave`, `XboxNetApiSvc`, `XboxGipSvc` | Só os que existirem |
| 2.8 | Boot | Remove `useplatformclock` se estiver forçado; desktop **e notebook** (pacote de desempenho): `disabledynamictick yes` | Valor anterior no diário; nada além disso no BCD. Aplicar **e restaurar** só com BitLocker confirmado desligado; ligado ou desconhecido, a restauração fica no diário para outra tentativa e aparece no relatório |
| 2.9 | Logs de eventos | Exporta cada log para a pasta do app e só então limpa | Pula o log cuja cópia falhar; pula tudo se a cópia passar de 300 MB |
| 2.10 | Conferência | Relê cada item, monta o relatório | |

## Modo de Jogo (uma vez por inicialização)

Fecha programas pelo planejador (mantém jogo escolhido com launcher e anti-cheat, navegador padrão, Discord em call, OBS em live), desliga WSL e máquinas virtuais de forma limpa, libera memória (só a lista em espera) e limpa o cache DNS. Não reabre nada depois. Não altera registro.

Ajustes da auditoria (23 Nov 2026, I9 e segurança):

- **Memória:** só `MemoryPurgeStandbyList`. O "enxugar o working set de todos" saiu: abria cada processo (inclusive o jogo e o anti-cheat) com acesso total e causava engasgo e estalo de áudio logo depois.
- **Programação sem janela** (node, python, java, dotnet...): continua fechando (regra do dono), mas **fica aberta** se tiver porta TCP em escuta (bot, servidor local, Jupyter) ou se não deu para ler a tabela de portas, e se roda num terminal que a pessoa tem aberto (ancestral com janela, fora o Explorer, ou console visível).
- **Chamadas:** Teams, Zoom, Skype, WhatsApp, Telegram, Signal e Slack seguem a mesma regra do Discord (microfone em uso = em chamada; dúvida = desconhecido); em chamada ou desconhecido, ficam abertos.
- **Protegidos novos:** TeamSpeak (`ts3client*`, `teamspeak*`) e Mumble (`mumble*`).
- **Atualizadores** `squirrel`, `Update.exe` e `driverbooster*`: com janela só recebem o pedido de fechar; sem janela ficam. Nunca são forçados (atualização pela metade corrompe o Discord ou deixa um driver incompleto).
- **Steam de outra loja:** só WM_CLOSE na janela, nunca forçada. O app (elevado) não inicia mais `steam.exe -shutdown`, porque a pasta da Steam é gravável por qualquer usuário.
- **Hyper-V:** salvo pelo WMI (`root\virtualization\v2`, `Msvm_ComputerSystem.RequestStateChange(6)`), sem PowerShell elevado.

## Conta

- **Religar Windows Update:** desfaz o item 1.11 e põe os padrões do Windows (ver "Decisão do Windows Update").
- **Desfazer otimização:** restaura tudo pelo diário e mantém o app instalado; o ciclo volta ao botão 1.
- **Desinstalar:** restaura tudo, remove a tarefa agendada e os arquivos do app.

## De fora, e por quê

Debloat (sem volta); desligar VBS/HVCI/hypervisor (quebra Vanguard, tira segurança); serviços em lote do iGust (derruba Bluetooth, impressão, relógio); desligar indexação, SysMain, Prefetch e compressão de memória (pioram máquinas comuns); HAGS off (contrário ao que aplicamos); MPO off (correção pontual, não ajuste geral); timers do BCD sem ganho comprovado; Mouse Keys; esvaziar lixeira e histórico; reset de Winsock e de IP.
