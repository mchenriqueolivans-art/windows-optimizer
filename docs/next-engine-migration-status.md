# Migração NEXT → RESET: estado atual

Atualizado em 01/11/2026. Esta é uma fotografia de implementação e validação, não a declaração de que a migração completa terminou.

## Migrado

- Lote reversível do Modo de Jogo, Game DVR, transparências, animações, sombras e atraso de inicialização. O executor grava snapshot por execução antes de escrever, verifica cada ação e tenta rollback em ordem inversa após falha.
- Plano Alto Desempenho exposto como controle opcional individual no Modo de Jogo. Não entra no lote automático; a descrição informa o custo de bateria em notebooks.
- Limpeza de `%TEMP%` do usuário e caches gráficos permitidos. Só seleciona arquivos com idade mínima, revalida antes de mover, usa quarentena local, exige confirmação e bloqueia restauração sobre destino ocupado. Não há exclusão permanente.
- DNS IPv4 opcional na tela Modo de Jogo. O usuário escolhe um dos cinco provedores allowlist, vê os adaptadores ativos e confirma a troca; o motor captura os servidores anteriores, grava snapshot, aplica, relê e verifica. Restauração também pede confirmação e cria um novo snapshot. IPv6 não é alterado.
- Limpeza manual do cache DNS pelo comando fixo `ipconfig.exe /flushdns`, com confirmação e validação do código de saída. É uma ação transitória sem estado persistente ou restauração de snapshot: o Windows reconstrói o cache; não promete redução de ping e fica fora do ciclo automático e da prévia.

## Reutilizado do RESET

- Diagnóstico e Advisor local de somente leitura: `SystemInfoCollector`, `SensorMonitor` e `BottleneckAnalyzer`.
- Gerenciamento de inicialização individual: `StartupManager`, separado do lote automático.
- Perfis por jogo existentes: `GameLauncher` e `GameProfile`; nenhuma segunda implementação de launcher foi importada.
- Benchmark de hardware e diagnóstico Anti-Cheat permanecem nas telas e mecanismos do RESET; o catálogo do NEXT é somente leitura para esses módulos.
- `OptimizationRunSnapshot`/`OptimizationTransaction` são a implementação RESET do contrato de snapshot, journal, verificação e rollback; não foi importado o formato de restauração Tauri.

## Auditoria dos motores NEXT

O catálogo agora cobre ação por ação o allowlist local revisado do NEXT: **63 IDs de `advanced` e 6 IDs de `performance`**, cada um com origem e disposição. IDs repetidos entre os engines são anotados como já cobertos, não duplicados como outra ação executável. A suíte fixa essa lista de origem e falha se um ID desaparecer do catálogo ou se controles nativos do RESET forem atribuídos ao NEXT.

- `Default` continua limitado às seis ações do ciclo verificado de sete dias.
- `Optional` mantém o plano Alto Desempenho fora do lote automático.
- `AlreadyCovered` identifica ações cuja função já está ligada a outro controle RESET ou motor migrado, incluindo os provedores DNS manuais.
- `ReusedFromReset` identifica HAGS, jogos em janela e aceleração do mouse como controles nativos do RESET; eles não são atribuídos a IDs inexistentes no NEXT.
- `safe_mode::force_dry_run` é coberto pelas guardas explícitas de Modo Teste dos fluxos NEX portados (ciclo principal, toggles, DNS e quarentena). Isso não importa a chave global de build do NEXT nem coloca todos os módulos RESET em dry-run.
- `ManualOnly` mantém limpeza com quarentena, DNS (incluindo a ação transitória de limpar cache), inicialização, perfis e ferramentas sob controle separado.
- `ObserveOnly` cobre análises DISM, leitura de dependências e abertura/listagem de opções nativas, sem mutação.
- `NotMigrated` cobre ações sem benefício gamer demonstrado ou com impacto amplo/condicional: privacidade, notificações, recursos legados, ajustes de rede e serviços, energia/tela, hibernação, componentes e MMCSS.
- `Excluded` mantém exclusão do Defender e prioridade forçada de processo fora do produto.

`NotMigrated` não significa que o comportamento foi integrado manualmente; significa que foi inspecionado e não está disponível no RESET. Reavaliar uma dessas ações exige compatibilidade, benefício e restauração testados individualmente.

- `advanced` e `performance`: o conjunto seguro curado foi integrado; energia permanece opcional e HAGS, jogos em janela e mouse são controles reutilizados do RESET. Cada ID restante foi classificado individualmente como já coberto, somente leitura, não migrado ou excluído; não é oferecido como controle manual a menos que esteja listado nessa categoria.
- `clean` e DNS: disponíveis como ferramentas manuais opcionais, fora do ciclo automático e condicionadas a confirmação; limpeza do cache DNS não persiste configuração e se reconstrói naturalmente, sem promessa de menor ping.
- `startup`, `diagnostic`, `advisor`, `benchmark` e leitura Anti-Cheat: cobertos pelas implementações locais já existentes no RESET; não duplicados.
- `profiles`: mantidos os perfis e o launcher de jogos do RESET; perfis genéricos do NEXT não são aplicados sem um mapeamento individual dos valores.
- `restore`: reutilizado o formato de snapshot transacional do RESET, sem importar os comandos Tauri.
- `gamer`: o motor de encerramento em lote do NEXT não foi migrado. Snapshots de processo não reabrem documentos ou trabalho não salvo; o fluxo do RESET permanece controlado pelo usuário.
- `gamer_dependencies`: instalação de software fica manual e separada; exige verificação de manifesto oficial, assinatura/hash e confirmação própria.
- `network-reset`, `ip-reset` e operações DISM que alteram componentes: fora do produto até existir restauração de estado e validação específica; análises DISM somente leitura permanecem classificadas como `ObserveOnly`.
- Alteração de serviços, inclusão no Defender, enfraquecimento de proteções, limpeza destrutiva, overclock e ajustes sem verificação permanecem excluídos. A ativação de Integridade de Memória não é acionada automaticamente.
- Reinício automático, consultoria de IA externa e identidade/licenciamento remoto não são funções locais de otimização; não foram importados.

O catálogo `NexOptimizationCatalog` mantém origem e disposição de todos os módulos e de cada ação allowlisted de `advanced`/`performance`. A suíte também exige cobertura dos módulos `advisor`, `advisor_ai_engine`, `anti_cheat`, `benchmark`, `clean`, `diagnostic`, `gamer`, `gamer_dependencies`, `licensing`, `optimizer`, `profiles`, `restore`, `safe_mode`, `startup` e `system`.

## Evidência nesta etapa

- Preparar PC agora executa o lote seguro de seis ações em `OptimizationPreparationService`: snapshot versionado antes da primeira mutação, verificação por ação e rollback compensatório caso a gravação da trava falhe. A trava só é persistida quando todas as ações estão verificadas; a etapa 2 exige o ID exato desse snapshot concluído e uma inicialização diferente. O ciclo de sete dias continua contado da conclusão verificada.
- `advanced::flush-dns-cache` agora está disponível como ferramenta DNS separada: confirmação obrigatória, bloqueio no Modo Teste, execução apenas do caminho fixo do `ipconfig.exe` do Windows e verificação pelo código de saída. É transitória, não cria snapshot/reversão, o Windows repopula o cache, não promete ping menor e não entra na otimização automática.
- Fluxo, DNS e quarentena compartilham a mesma trava de operação: páginas e botão de Modo Teste ficam bloqueados durante operações assíncronas, evitando alternar para a prévia enquanto uma ação do Windows já está em andamento.
- A suíte passou com 109 verificações. O build WPF de prévia `bin/PreparePhasePreview/` compilou com zero erros; permanecem 16 avisos de nulabilidade/campo em arquivos RESET não relacionados. `git diff --check` passou.
- A suíte passou com 102 verificações e o build WPF isolado `bin/PreparePhaseReview/` compilou com zero erros e 16 avisos preexistentes em `MainWindow.Oc.cs` e `DiskHealth.cs`. O texto da animação foi limitado às ações reais e deixa explícito que a operação começa após a sequência visual.
- A instância de prévia em `bin/TestIsolationDocumented/` foi fechada graciosamente. A build visual `bin/PreparePhasePreview/` com `app.test.manifest` (`asInvoker`) compilou sem avisos nem erros; a janela não apareceu e o Windows ainda apresentou solicitações de permissão pendentes. Nenhuma foi aceita/automatizada e a revisão visual desta build continua pendente.

- Suíte de domínio e integração fake: 90 verificações passaram, incluindo snapshots transacionais, reentrada nas duas etapas do fluxo, isolamento da instância de prévia, cobertura por ação dos allowlists `advanced`/`performance`, cobertura de `safe_mode`, confirmação, dry-run, estado DHCP/estático, rollback parcial e restauração.
- A trava do fluxo impede iniciar outra operação enquanto qualquer etapa está animando ou executando; a suíte cobre o bloqueio de uma segunda aplicação.
- A prévia `--test-mode` usa um mutex single-instance próprio; o mutex de produção permanece inalterado, permitindo abrir a build atualizada ao lado de uma instância antiga já aberta.
- Build WPF da prévia com `app.test.manifest`: compilou com zero erros; permanecem 16 avisos preexistentes de nulabilidade/campo não inicializado em `MainWindow.Oc.cs` e `DiskHealth.cs`.
- A prévia `--test-mode` foi percorrida: animações das duas etapas, liberação simulada do Modo de Jogo e botão de retorno à Visão Geral. As telas exibiram o aviso de nenhuma alteração real.
- Nenhuma troca de DNS, limpeza, encerramento de processo ou gravação real no Registro foi executada durante esta validação.
- O launcher RESET JOGOS agora persiste os valores originais das preferências GPU/FSO por executável antes de escrever, restaura ao finalizar/cancelar e tenta recuperar o diário na próxima abertura. A captura/restauração foi testada com backend falso, incluindo valor ausente, serialização após reinício e falha parcial; nenhuma chave real foi lida ou escrita nos testes.
- A instância `--test-mode` ignora recuperação de diários e bloqueia o botão Jogar do RESET JOGOS, evitando alterações de Registro/plano de energia pela prévia.
- Toda transação com snapshot agora precisa declarar uma verificação de rollback antes de qualquer captura ou mutação. O lote padrão relê a serialização exata dos valores originais após rollback; DNS já verificava essa condição por adaptador.
- `WindowsTweaks.RestoreAll` agora exige verificação pós-restauração por ajuste e preserva o diário diante de divergência ou falha. O ajuste do mouse volta a remover valores que estavam originalmente ausentes, em vez de substituí-los por zeros; harness testa mismatch e sucesso sem acessar o Registro real.
- Falha de leitura do `settings.json` agora é fail-closed: o arquivo original não é sobrescrito, os botões reais de Preparar/Aplicar são bloqueados e a prévia isolada continua disponível. Testes usam exclusivamente arquivos temporários.
- A prévia atualizada foi compilada em `bin/TestIsolationDocumented/` e aberta com `--test-mode`; a árvore da janela confirma a etapa 2 inicialmente bloqueada e as ações de quarentena/restauração desabilitadas enquanto ainda não há seleção.
- No Modo de Teste, somente a página Otimizar permanece interativa; as demais páginas do RESET ficam desativadas, preservando navegação. O botão de tema pode mudar a aparência da sessão, mas não grava a preferência. A troca de modo fica bloqueada durante qualquer operação em andamento.

## Pendente

- Teste real isolado de cada ação, com autorização/condições adequadas e verificação pós-rollback. Esta etapa não altera a rede do PC real para simular validação.
- Paridade integral do botão real Preparar PC com a fila NEXT `QuickPrepare`: a fase 1 aplica somente o lote curado de seis ações, não toda a fila NEXT. Limpeza, inicialização, DNS, DISM, serviços, dependências e fechamento de processos continuam fora da execução automática e exigem análise/teste reversível individual.
- Revisão final própria concluída; ainda não houve revisão independente por outro agente.
