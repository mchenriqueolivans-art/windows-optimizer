# Windows Optimizer

Cérebro técnico de um otimizador Windows próprio, independente e focado exclusivamente em desempenho seguro. Este repositório nasce separado de NEX-Performance, NEXT-Optimizer, ResetExplode e P3ninha.

## Princípios inegociáveis

- Preservar por padrão Windows Update, Microsoft Defender, Firewall, UAC, Secure Boot, VBS/HVCI, Integridade de Memória e proteções de anti-cheat.
- Não criar exclusões no Defender em nome de desempenho.
- Nenhuma alteração silenciosa: toda ação deve mostrar alvo, estado anterior, estado pretendido, risco, necessidade de administrador/reinício e forma de reversão.
- Persistir snapshot antes da primeira mutação, verificar depois de aplicar e verificar novamente depois de restaurar.
- Não prometer FPS, latência ou ping sem benchmark reproduzível antes/depois.
- Funções do P3ninha que não sejam otimização ficam fora do produto.

## Fontes estudadas

### NEX-Performance

Principal referência para transações, snapshots, verificação, rollback, DNS por adaptador e limpeza por quarentena. Em 22 de novembro de 2026, a árvore local estava na branch feature/reset-codebase, base 9e7802a, com arquivos modificados e não rastreados. Essas alterações pertencem ao usuário e devem ser preservadas; o novo produto não será desenvolvido sobre essa árvore.

Limite conhecido: os testes históricos foram majoritariamente feitos com backends falsos. Eles validam contratos e falhas simuladas, mas ainda não comprovam cada ação em Windows real.

### ResetExplode

Referência da implementação original de Game Mode, Game DVR, HAGS, otimização para jogos em janela, ponteiro e plano de energia. A restauração antiga era mais frágil: podia descartar o diário mesmo com falha e tratava valores ausentes do mouse como zero. NEX corrigiu esses pontos.

O descarte forçado da standby list e o encerramento de processos não entram no novo núcleo por benefício incerto, possível stutter e ausência de restauração real do estado do usuário.

### NEXT-Optimizer

Usado como catálogo amplo de ações, riscos e casos de teste. A cópia local analisada correspondia ao main público no commit 2e8d2316a051f9f814ed437d04ebec71919ea160.

Risco crítico: AdvancedOperation::Cmd gera rollback Noop inclusive para comandos persistentes. Portanto, winsock/IP reset, hibernação, BCD, serviços, TCP, DISM e comandos semelhantes não podem ser anunciados como restauráveis sem uma implementação nova e específica.

### P3ninha

Somente referência observacional. Foram vistos ou relatados: fluxo em duas fases com reinícios; SFC/DISM; instalação/reparo de Visual C++; pagefile e hibernação desativados; Game Mode ligado; Game DVR desligado; WaaSMedic desligado; serviços/MMCSS; Winsock; tarefa P3ninhaOtimizacoes com --tray; DNS Google; transparência desligada; Mouse Keys; e tempos de tela/suspensão alterados.

Os logs não provam todos os comandos exatos nem a causalidade de cada diferença. Nada disso deve ser copiado automaticamente.

## Preset inicial recomendado

1. Game Mode:
   - HKCU\Software\Microsoft\GameBar / AutoGameModeEnabled = 1
   - HKCU\Software\Microsoft\GameBar / AllowAutoGameMode = 1
2. Game DVR:
   - HKCU\System\GameConfigStore / GameDVR_Enabled = 0
   - HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR / AppCaptureEnabled = 0
3. Transparência:
   - HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize / EnableTransparency = 0
4. Animações:
   - HKCU\Control Panel\Desktop\WindowMetrics / MinAnimate = 0
   - Explorer Advanced / TaskbarAnimations = 0
   - Explorer Advanced / ListviewAlphaSelect = 0
5. Sombras:
   - Explorer Advanced / ListviewShadow = 0

StartupDelayInMSec = 0 permanece opcional: pode apenas iniciar mais aplicativos simultaneamente e aumentar contenção no logon.

## Ações manuais e confirmadas individualmente

- Plano Alto Desempenho, capturando e restaurando o GUID anterior.
- HAGS, com compatibilidade verificada, privilégio administrativo e reinício explícito.
- Otimização para jogos em janela.
- Aceleração do ponteiro.
- DNS IPv4 por provedor allowlist e por adaptador.
- Limpeza restrita de TEMP do usuário e caches gráficos por quarentena.

DNS não será imposto como Google. O motor captura se cada adaptador usava DHCP ou endereços estáticos e todos os servidores anteriores; aplica e relê; restaura endereços estáticos exatos ou usa ResetServerAddresses quando a origem era DHCP. IPv6 permanece inalterado até ter contrato próprio. Flush DNS é transitório e não promete ping menor.

Mouse Keys de HKCU\Control Panel\Accessibility\MouseKeys é acessibilidade e fica fora do produto. A aceleração do ponteiro usa HKCU\Control Panel\Mouse: MouseSpeed, MouseThreshold1 e MouseThreshold2. A restauração deve preservar inclusive a ausência original de valores.

## Fora do otimizador padrão

- Desativar ou bloquear Windows Update, WaaSMedic, BITS, UsoSvc ou cryptsvc.
- Alterar Defender, Firewall, UAC, Secure Boot, VBS/HVCI ou Integridade de Memória.
- Add-MpPreference exclusions.
- Desativar pagefile ou hibernação.
- Zerar tela, suspensão ou energia de notebooks.
- bcdedit e alterações genéricas de boot.
- netsh winsock reset, netsh int ip reset ou tweaks TCP globais.
- Serviços em massa.
- SFC/DISM dentro do fluxo de otimização.
- Download ou instalação de dependências.
- Remover cache do Windows Update por padrão.
- Matar processos, reabrir aplicativos sem estado ou purgar standby list.

## Arquitetura

Aplicativo independente em .NET 8/WPF:

- UI executada como usuário normal.
- Broker elevado de curta duração.
- Broker recebe apenas ações tipadas de allowlist; nunca shell arbitrário.
- Denylist estrutural para Windows Update e proteções de segurança.

Ciclo obrigatório:

Probe -> Plan -> Capture -> Confirm -> Apply -> Verify -> Commit

Em falha:

Failure -> rollback em ordem inversa -> VerifyRollback -> preservar diário diante de divergência

## Snapshots e auditoria

O snapshot é versionado e salvo atomicamente antes da mutação.

- Registro: existência, hive, caminho, nome, tipo e valor bruto.
- DNS: adaptador, índice, DHCP/estático e lista completa de servidores.
- Energia: GUID ativo e valores AC/DC pertinentes.
- Limpeza: origem, quarentena, tamanho, hash e estado.

Cada ação registra ID e versão, plano, comando ou API efetiva, privilégio, timestamps, código de saída, verificação, reinício e resultado do rollback. JSON não substitui ponto de restauração do Windows; este pode ser uma camada adicional em ações administrativas.

## Modo de teste

O dry-run é imposto no broker, não apenas na interface. Ele permite leituras reais e produz o plano exato, mas bloqueia toda escrita.

Validação mínima:

- Backend falso e testes unitários.
- Windows Sandbox/VM por ação.
- Aplicar, verificar, reiniciar quando necessário, restaurar e verificar novamente.
- Recuperação após crash e diário incompleto.
- Canary antes de liberar novos ajustes.

## Roadmap

1. Inventário e contratos.
2. Shell independente, diagnóstico somente leitura, catálogo tipado, logs e modo teste.
3. Cinco ajustes reversíveis de Game Mode, DVR e visuais.
4. Energia, HAGS, janela e ponteiro como controles manuais.
5. DNS e limpeza por quarentena.
6. Experimentos somente em laboratório e após evidência mensurável.

## Estado atual

Planejamento e cérebro inicial somente. Nenhum projeto local foi alterado, nenhuma configuração do Windows foi aplicada e o P3ninha não foi executado.
