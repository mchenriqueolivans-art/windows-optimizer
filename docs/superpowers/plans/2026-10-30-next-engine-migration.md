# NEXT Engine Migration Implementation Plan

**Goal:** Migrar progressivamente o motor útil do NEXT para o executor WPF do RESET, com snapshot, verificação e restauração.

**Spec:** `docs/superpowers/specs/2026-10-30-next-engine-migration-design.md`

## Task 1: Contrato e núcleo reversível

- [x] Inventariar engines e comandos Tauri do NEXT.
- [x] Criar catálogo rastreável de migração e regras de inclusão.
- [x] Completar Game Mode com as duas chaves usadas pelo NEXT.
- [x] Migrar animações do Windows e atraso de inicialização.
- [x] Incluir as seis ações no fluxo real e atualizar a confirmação.
- [x] Testar unicidade, risco, reversibilidade e ordem visual.

## Task 2: Executor transacional

**Files:**
- Create: `OptimizationRunSnapshot.cs`
- Modify: `OptimizationTransaction.cs`
- Modify: `WindowsTweaks.cs`
- Modify: `MainWindow.Workflow.cs`
- Test: `NexPerformance.Tests/Program.cs`

- [x] Testar captura exata do estado atual de cada ação antes da primeira escrita.
- [x] Testar persistência atômica, versionamento e separação por execução.
- [x] Persistir o snapshot preparado antes de iniciar alterações reais.
- [x] Atualizar status por ação durante aplicação, verificação e rollback.
- [x] Verificar que rollback de falha restaura o estado imediatamente anterior à execução.
- [x] Executar teste RED antes da implementação e a suíte completa depois.

## Task 3: Engines condicionais

- [x] Reutilizar diagnóstico e Advisor do RESET como somente leitura (`SystemInfoCollector`, `SensorMonitor` e `BottleneckAnalyzer`).
- [x] Migrar limpeza com escopos permitidos e quarentena.
- [x] Reutilizar análise e controle individual de inicialização (`StartupManager`); não incluído no botão principal.
- [x] Migrar DNS IPv4 como ação manual opcional, com adaptadores detectados, snapshot, verificação e restauração.
- [x] Avaliar preparação de processos; manter fechamento do NEXT fora do produto até haver reabertura comprovada sem perda de trabalho.
- [x] Avaliar DISM, rede e serviços: manter fora do fluxo até haver necessidade, reversão e validação específicas.

## Task 4: Validação final

- [x] Testes de domínio e integração em modo seco.
- [x] Build WPF e execução desktop em `--test-mode`.
- [x] Proteger Preparar PC contra reentrada durante a animação e persistir o mesmo ciclo validado antes dela.
- [x] Proteger Aplicar/Otimizar contra reentrada durante animação e transação.
- [x] Garantir que a página desabilite Preparar enquanto a transição estiver em andamento e ao longo dos sete dias.
- [x] Expor o plano de energia como controle opcional individual, fora do lote padrão.
- [x] Auditar os módulos de engine e exigir cobertura de origem/disposição no catálogo.
- [x] Verificar visualmente preparação, aplicação simulada, Modo de Jogo e retorno à Visão Geral.
- [ ] Teste real controlado de cada ação em isolamento.
- [x] Conferência de restauração de lote nos adaptadores simulados.
- [x] Relatório de itens migrados, manuais e excluídos (estado atual; validação real permanece pendente).
- [x] Revisão final própria do fluxo, executor transacional, proteções do modo de teste e cobertura de migração.

## Task 5: Limpeza transitória do cache DNS

**Files:**
- Modify: `NexDnsOptimizationEngine.cs`
- Modify: `NexOptimizationCatalog.cs`
- Modify: `MainWindow.Dns.cs`
- Modify: `MainWindow.xaml`
- Modify: `NexPerformance.Tests/Program.cs`
- Modify: `docs/next-engine-migration-status.md`

- [x] Escrever testes para confirmação, Modo de Teste, dry-run, sucesso e falha do flush.
- [x] Executar o teste e observar a falha esperada pela ausência do contrato.
- [x] Implementar `NexDnsCacheEngine` com execução manual de `ipconfig.exe /flushdns`, caminho fixo do sistema e verificação do código de saída.
- [x] Expor botão DNS independente, com confirmação e guarda do Modo de Teste; mantê-lo fora do ciclo automático de sete dias.
- [x] Classificar `advanced::flush-dns-cache` como manual e não reversível por snapshot; documentar que o cache se reconstrói naturalmente e que não há promessa de menor ping.
- [x] Rodar suíte completa (109 verificações), build com manifesto de teste (0 erros; 16 avisos existentes) e `git diff --check`.
