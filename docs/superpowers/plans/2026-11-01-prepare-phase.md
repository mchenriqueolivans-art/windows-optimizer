# Fase 1 de Preparar PC: Plano de Implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans or superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fazer Preparar PC aplicar o lote seguro do RESET em transação reversível e só liberar Aplicar/Otimizar após reboot e verificação do snapshot.

**Architecture:** `OptimizationPreparationService` coordena a transação existente, persiste a referência do snapshot no ciclo e compensa com uma segunda transação caso a persistência da trava falhe. O fluxo WPF confirma, anima e chama o serviço; o Modo de Teste segue isolado.

**Tech Stack:** C# 12, .NET 8, WPF, harness console existente.

**Spec:** `docs/superpowers/specs/2026-11-01-prepare-phase-design.md`

## Global Constraints

- Aplicar somente o lote padrão de seis ações definido por `NexOptimizationCatalog.DefaultWorkflowIds`.
- Toda mutação captura estado e verifica aplicação e rollback por `OptimizationTransaction`.
- A trava só grava `PreparationSnapshotId` após snapshot concluído com todas as ações verificadas.
- O modo de teste não chama o serviço real nem grava `OptimizationWorkflow`.
- Testes usam fakes e arquivos temporários; não alteram Registro, rede, processos ou boot.

## Review Focus

- Ciclo bloqueado por sete dias não pode iniciar nova preparação: testar execução rejeitada sem chamar ações.
- Ação que falha não pode persistir a etapa preparada: testar rollback e ciclo inalterado.
- Persistência da trava pode falhar depois da aplicação: testar compensação exata e relatório de falha de rollback.
- Snapshot de preparação ausente/incompleto/não verificado não libera fase 2: testar todos os estados.
- Fase de teste não deve invocar nenhum delegate de mutação: preservar testes atuais de isolamento.

---

### Task 1: Vincular a fase 2 à evidência da fase 1

**Files:**
- Modify: `OptimizationLifecycle.cs`
- Modify: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Produz: `PreparationSnapshotId` no lifecycle e `Prepare(DateTimeOffset now, string bootId, string snapshotId)`.
- `CanFinish` exige snapshot id não vazio além de boot diferente.

- [x] **Step 1: Escrever testes para preparar sem snapshot e com snapshot**
  Atualizar o ciclo atual para exigir snapshot id e afirmar que preparação sem id não libera fase 2.
- [x] **Step 2: Rodar a suíte e observar falha esperada**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: falha de compilação/asserção porque o lifecycle ainda não exige snapshot.
- [x] **Step 3: Implementar o campo e a validação mínima**
  `Prepare` valida o id; `CanFinish` exige o id; o ciclo concluído substitui a evidência da preparação como hoje.
- [x] **Step 4: Rodar a suíte completa**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: todos os testes passam.

### Task 2: Serviço transacional de preparação

**Files:**
- Create: `OptimizationPreparationService.cs`
- Modify: `NexPerformance.Tests/NexPerformance.Tests.csproj`
- Modify: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Consome: `OptimizationTransactionStep`, `OptimizationRunSnapshotStore`, `OptimizationLifecycle`.
- Produz: `OptimizationPreparationResult` e `OptimizationPreparationService.Execute(current, now, bootId, steps, store, persistLifecycle)`.

- [x] **Step 1: Testar sucesso, falha de ação, trava de sete dias e falha ao salvar ciclo**
  Asserir estado real do delegate, lifecycle persistido, snapshots e estado final restaurado após falha de persistência.
- [x] **Step 2: Rodar teste e observar falha esperada**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: serviço ausente.
- [x] **Step 3: Implementar execução e compensação**
  Capturar via transação; não persistir ciclo em falha; na falha de persistência, executar passos compensatórios com snapshot do estado aplicado e verificar restauração exata.
- [x] **Step 4: Rodar suíte completa**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: sucesso, rollback verificado e nenhum snapshot declarado concluído incorretamente.

### Task 3: Ligar serviço às duas etapas WPF

**Files:**
- Modify: `MainWindow.Workflow.cs`
- Modify: `MainWindow.OptimizationPage.cs`
- Modify: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Usa `WorkflowTweaks()` para fornecer exatamente o lote padrão e `OptimizationRunSnapshotStore` em `reports/snapshots`.
- A fase 2 consulta `PreparationSnapshotId` e só habilita/continua se o snapshot estiver `Completed` e cada ação `Verified`.

- [x] **Step 1: Adicionar teste de validação do snapshot da fase 1**
  Snapshots ausentes, parciais e rollback-failed não qualificam; um snapshot completo verificado qualifica.
- [x] **Step 2: Executar suíte e observar falha esperada**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Expected: validador ausente.
- [x] **Step 3: Integrar confirmação, animação, serviço e status**
  Em `WorkflowPrepare_Click`, confirmar antes da mutação, animar e persistir o ciclo somente pelo callback transacional. Em `RefreshWorkflow` e `WorkflowFinish_Click`, validar snapshot e boot. Preservar os ramos atuais de simulação sem alterações do Windows.
- [x] **Step 4: Rodar suíte completa e build WPF isolado**
  Run: `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj`
  Run: `dotnet build ResetExplode.csproj -p:OutputPath=bin\PreparePhaseReview\ -p:AppendTargetFrameworkToOutputPath=false -p:AppendRuntimeIdentifierToOutputPath=false`
  Expected: todos os testes e build sem erros.

### Task 4: Atualizar documentação e revisar estado final

**Files:**
- Modify: `docs/next-engine-migration-status.md`
- Test: suíte, build, `git diff --check`

- [x] Documentar a fase 1 real, os seis ajustes, snapshots e ações NEXT que continuam manuais/adiadas.
- [x] Confirmar novamente que nenhum teste fez mutação de sistema e que Defender, VBS/HVCI, UAC e Windows Update não são tocados.
- [x] Rodar suíte completa, build WPF e `git diff --check`; manter a meta ativa enquanto a fila restante do NEXT e validação real isolada estiverem pendentes.
