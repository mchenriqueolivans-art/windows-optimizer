# Catálogo de ajustes — o que cada botão faz

Data: 23 Nov 2026. Complementa `2026-11-22-otimizador-modo-de-jogo-design.md`. Fontes: o que o NEX já aplica, o catálogo dos pacotes iGust (`C:\Users\Henrique\Videos\Black-Hole-Cup\analise-p3ninha\CATALOGO-PACOTES-IGUST.md`) e a captura do P3ninha (`...\analise-p3ninha\RELATORIO.md`). As escolhas abaixo são minhas, feitas a pedido do dono ("siga sem perguntar"); cada uma pode ser trocada.

## Regras que valem para todo ajuste

1. **Tem que ter volta.** Todo ajuste grava o valor anterior no diário antes de escrever, confere depois, e sabe restaurar. Sem isso, não entra.
2. **Só restaura o que ainda está como o app deixou.**
3. **Seguro para anti-cheat.** Nunca desligar VBS, HVCI, isolamento de núcleo, hypervisor, Secure Boot, TPM; nunca `testsigning`/`nointegritychecks`/`nx`; nunca prioridade forçada (IFEO) em jogo da Riot ou em processo de anti-cheat.
4. **Nunca:** desligar Defender, firewall, UAC ou SmartScreen; `FeatureSettingsOverride` (mitigações de CPU); remover apps do Windows; remover o pagefile; `netsh winsock reset` e `netsh int ip reset` (não têm volta); apagar arquivo fora de pasta temporária.
5. **Respeitar o hardware.** Notebook (tem bateria) não recebe plano de energia forçado nem os ajustes marcados "só desktop". Ajuste de NVIDIA só com placa NVIDIA; de AMD só com AMD.
6. **Falha de um item não derruba o resto**, e aparece no relatório. Nada é dado como aplicado sem conferência.
7. **Sem texto na tela.** O painel mostra só o nome curto da etapa e o progresso.

Exceções declaradas à regra 1 (aparecem no diário como "não restaurável", para o relatório ser honesto): arquivos temporários limpos; componentes instalados (Visual C++, DirectX), que ficam no PC.

## Botão 1 — Preparar (termina pedindo reinício)

| # | Etapa | O que faz | Observação |
|---|---|---|---|
| 1.1 | Leitura inicial | Fotografia de tudo que o app sabe alterar + ficha do PC | Só na primeira vez |
| 1.2 | Ponto de restauração | `Checkpoint-Computer` "BLACK HOLE" | Se a Proteção do Sistema estiver desligada, registra e segue |
| 1.3 | Componentes | Instala o que faltar: Visual C++ 2015-2022 x64/x86, DirectX (via winget); ativa .NET 3.5 e DirectPlay (DISM) | Recursos do Windows voltam ao estado anterior; runtimes ficam |
| 1.4 | Limpeza | Temporários e caches de shader pela quarentena existente; cache de download do Windows Update | |
| 1.5 | Visual | Os quatro ajustes atuais (transparência, animações, sombras, atraso de inicialização) + perfil "efeitos mínimos" mantendo suavização de fonte e miniaturas | Não usar `VisualFXSetting=2` cru |
| 1.6 | Segundo plano e privacidade | Apps em segundo plano off; Bing e sugestões na busca off; botão do Copilot off; sugestões e anúncios off; telemetria mínima; histórico de atividades off; 4 tarefas de telemetria desativadas; `DiagTrack` e `dmwappushservice` para manual | S5, S7, S8, S9, P1, P3, P4, P6, V1 do catálogo |
| 1.7 | Notificações | Toasts off; avisos do firewall e da Segurança do Windows silenciados (a proteção continua ligada) | Se a proteção contra violação bloquear, registra como não aplicado |
| 1.8 | Energia | Hibernação off; na tomada, tela e suspensão = nunca; desktop: plano Alto Desempenho | Bateria intocada |
| 1.9 | Pagefile | Tamanho fixo = RAM, entre 8 e 16 GB; mantém automático se o disco ficaria com menos de 15% livre | Nunca remove |
| 1.10 | DNS | Mede os provedores permitidos e aplica o mais rápido (IPv4) com o motor existente; limpa o cache DNS | Sem escolha manual |
| 1.11 | Windows Update | Bloqueia até o usuário religar: `wuauserv`, `UsoSvc`, `WaaSMedicSvc` desativados; políticas `NoAutoUpdate=1`, `AUOptions=1`, `DoNotConnectToWindowsUpdateInternetLocations=1`, `SetDisableUXWUAccess=1` | "Religar" na conta desfaz só este item. Se algum serviço recusar a mudança, registra |
| 1.12 | Integridade | `sfc /scannow` | Última etapa; mostra progresso |

## Botão 2 — Otimizar (depois do primeiro reinício; termina pedindo reinício)

| # | Etapa | O que faz | Observação |
|---|---|---|---|
| 2.1 | Jogos | Modo de Jogo on; Game DVR off + extras (`AllowGameDVR=0`, `HistoricalCaptureEnabled=0`, `ShowStartupPanel=0`, `UseNexusForGameBarEnabled=0`); otimizações de tela cheia (`GameDVR_FSEBehaviorMode=2`, `GameDVR_HonorUserFSEBehaviorMode=1`); HAGS on se suportado; otimização de jogos em janela; aceleração do mouse off | J1–J4, J9 + os atuais |
| 2.2 | Prioridade | MMCSS Games (`GPU Priority=8`, `Priority=6`, `Scheduling Category=High`, `SFIO Priority=High`); `SystemResponsiveness=10`; `NetworkThrottlingIndex=0xFFFFFFFF`; `Win32PrioritySeparation=38` | J5–J7, R5 |
| 2.3 | Jogos instalados | `IFEO\<exe>\PerfOptions\CpuPriorityClass=3` para os jogos encontrados | Exclui Riot, anti-cheat, `java.exe`/`javaw.exe` |
| 2.4 | Vídeo | `TdrDelay=10`, `TdrDdiDelay=10`; NVIDIA: `NvTelemetryContainer` para manual; AMD: ULPS off | Por fabricante |
| 2.5 | Energia fina | Suspensão seletiva de USB off (tomada); só desktop: `PowerThrottlingOff=1`, PCIe ASPM off, economia de energia da placa de rede off | E3–E5, R4 |
| 2.6 | Rede | Por interface ativa: `TcpAckFrequency=1`, `TCPNoDelay=1`, `TcpDelAckTicks=0`; `DefaultTTL=64`; `MaxUserPort=65534`; `TcpTimedWaitDelay=30` | Sem reset de Winsock |
| 2.7 | Serviços | Para manual (nunca desativado): `MapsBroker`, `WMPNetworkSvc`, `Fax`, `RetailDemo`, `PhoneSvc`, `WalletService`, `XblAuthManager`, `XblGameSave`, `XboxNetApiSvc`, `XboxGipSvc` | Só os que existirem |
| 2.8 | Boot | Remove `useplatformclock` se estiver forçado; só desktop: `disabledynamictick yes` | Valor anterior no diário; nada além disso no BCD |
| 2.9 | Logs de eventos | Exporta cada log para a pasta do app e só então limpa | Pula o log cuja cópia falhar; pula tudo se a cópia passar de 300 MB |
| 2.10 | Conferência | Relê cada item, monta o relatório | |

## Modo de Jogo (uma vez por inicialização)

Fecha programas pelo planejador (mantém jogo escolhido com launcher e anti-cheat, navegador padrão, Discord em call, OBS em live), desliga WSL e máquinas virtuais de forma limpa, libera memória (conjuntos de trabalho e lista em espera) e limpa o cache DNS. Não reabre nada depois. Não altera registro.

## Conta

- **Religar Windows Update:** desfaz só o item 1.11.
- **Desfazer otimização:** restaura tudo pelo diário e mantém o app instalado; o ciclo volta ao botão 1.
- **Desinstalar:** restaura tudo, remove a tarefa agendada e os arquivos do app.

## De fora, e por quê

Debloat (sem volta); desligar VBS/HVCI/hypervisor (quebra Vanguard, tira segurança); serviços em lote do iGust (derruba Bluetooth, impressão, relógio); desligar indexação, SysMain, Prefetch e compressão de memória (pioram máquinas comuns); HAGS off (contrário ao que aplicamos); MPO off (correção pontual, não ajuste geral); timers do BCD sem ganho comprovado; Mouse Keys; esvaziar lixeira e histórico; reset de Winsock e de IP.
