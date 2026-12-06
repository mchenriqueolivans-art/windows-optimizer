# Optimization Test Mode Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Adicionar uma simulação visual e não persistente de todo o fluxo de otimização.

**Architecture:** Um estado de domínio imutável controla a sessão de teste. A janela intercepta todas as ações mutáveis quando o teste está ligado e reutiliza os mesmos painéis da experiência real.

**Tech Stack:** C# 12, .NET 8, WPF.

**Spec:** `docs/superpowers/specs/2026-10-29-optimization-test-mode-design.md`

## Global Constraints

- Nenhuma chamada mutável ao Windows pode ocorrer em modo teste.
- O estado de teste não pode ser persistido.
- O estado real deve reaparecer ao sair do teste.

## Review Focus

- Preparação de teste sem reinício.
- Conclusão de teste sem relatório persistido.
- Interruptores sem escrita no Registro.
- Preparação para jogar sem fechar processos ou limpar memória.
- Saída do teste restaura a apresentação real.

---

### Task 1: Estado de simulação

**Files:**
- Create: `OptimizationTestSession.cs`
- Modify: `OptimizationPageState.cs`
- Test: `NexPerformance.Tests/Program.cs`

- [x] Escrever testes que cubram ativar, preparar, concluir e desativar.
- [x] Executar e confirmar a falha pela ausência do tipo.
- [x] Implementar o estado imutável e a sobreposição da apresentação.
- [x] Executar a suíte e confirmar aprovação.

### Task 2: Interface e interceptação segura

**Files:**
- Modify: `MainWindow.xaml`
- Modify: `MainWindow.Workflow.cs`
- Modify: `MainWindow.OptimizationPage.cs`
- Modify: `MainWindow.xaml.cs`

- [x] Adicionar o interruptor e o aviso persistente na página compartilhada.
- [x] Interceptar preparação, conclusão, toggles, restauração e preparação para jogar.
- [x] Compilar e verificar visualmente os dois estados.

### Task 3: Animação, retorno e validade

**Files:**
- Create: `MainWindow.OptimizationAnimation.cs`
- Modify: `MainWindow.xaml`
- Modify: `MainWindow.Workflow.cs`
- Modify: `OptimizationLifecycle.cs`
- Test: `NexPerformance.Tests/Program.cs`

- [x] Criar a sequência visual preto/branco/prata para as duas etapas.
- [x] Adicionar retorno do Modo de Jogo para a visão geral.
- [x] Bloquear novo ciclo real antes de sete dias, inclusive após restauração de ajustes.
- [x] Liberar novo ciclo exatamente no vencimento.

### Task 4: Verificação final

- [x] Executar testes, build, `git diff --check` e busca por caminhos mutáveis não interceptados.
- [x] Abrir o aplicativo na aba de otimização e mantê-lo aberto.
