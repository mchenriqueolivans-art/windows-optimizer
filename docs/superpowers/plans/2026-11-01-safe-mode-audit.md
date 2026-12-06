# Auditoria da Guarda Segura — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Cobrir `safe_mode::force_dry_run` no catálogo NEXT→RESET sem confundir a prévia por fluxo do RESET com o dry-run global do NEXT.

**Architecture:** Acrescentar uma entrada sintética de módulo com disposição `ReusedFromReset`, fixar essa classificação em teste e documentar o limite de escopo. Nenhum executor ou caminho real de mutação muda.

**Tech Stack:** C# 12, .NET 8, harness de testes console existente, WPF.

**Spec:** `docs/superpowers/specs/2026-11-01-safe-mode-audit-design.md`

## Global Constraints

- Não editar `NEXT-Optimizer` nem `ResetExplode`.
- Não alterar configurações do Windows durante revisão ou testes.
- O modo teste deve continuar sem persistir estado de otimização real.

## Review Focus

- Falta ou duplicação de `safe_mode::force_dry_run` no catálogo: o teste deve exigir exatamente um registro.
- Classificação como dry-run global sem suporte no RESET: a documentação deve delimitar a prévia aos handlers NEX que já bloqueiam mutações.

---

### Task 1: Classificar a guarda segura do NEXT

**Files:**
- Modify: `NexOptimizationCatalog.cs`
- Modify: `NexPerformance.Tests/Program.cs`
- Modify: `docs/next-engine-migration-status.md`
- Test: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Consumes: `NexOptimizationCatalog.Actions` e `NexMigrationDisposition.ReusedFromReset`.
- Produces: um registro único com `SourceId == "safe_mode::force_dry_run"` e disposição `ReusedFromReset`.

- [x] Adicionar asserção que falha se a origem não tiver exatamente uma classificação reutilizada.
- [x] Rodar `dotnet run --project NexPerformance.Tests/NexPerformance.Tests.csproj` e observar a falha esperada.
- [x] Adicionar a entrada sintética do módulo ao catálogo e `safe_mode` à lista de módulos revisados.
- [x] Atualizar o relatório para diferenciar prévia NEX por handler do dry-run global compilado do NEXT.
- [x] Rodar a suíte completa, build WPF com `app.test.manifest` e `git diff --check`.
