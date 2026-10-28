# NEX Performance Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Criar e abrir a primeira versao navegavel do NEX Performance como aplicativo WPF independente.

**Architecture:** Aplicativo WPF/.NET 8 com uma janela principal e navegacao local. Um servico pequeno coleta metricas do Windows sem depender de backend; modulos ainda nao implementados exibem estados honestos e acionaveis.

**Tech Stack:** C# 12, .NET 8, WPF, P/Invoke Win32, Git.

**Spec:** `docs/superpowers/specs/2026-10-28-nex-performance-foundation-design.md`

## Global Constraints

- Nao alterar `ResetExplode` nem `NEXT-Optimizer`.
- Nao exibir metricas inventadas ou demonstrativas como reais.
- Manter compatibilidade com Windows e tela minima de 1366x768.
- Funcoes incompletas devem ser rotuladas como em construcao.
- O aplicativo deve permanecer aberto ao final do marco.

## Review Focus

- Leitura de CPU sem amostra anterior deve retornar indisponivel, nao 0% falso.
- Disco inacessivel deve ser exibido como indisponivel sem derrubar a janela.
- Alternar rapidamente a navegacao deve manter uma unica pagina visivel.
- Timer de telemetria deve parar quando a janela for fechada.
- Tela de 1366x768 deve permitir acesso a todo conteudo por rolagem.

---

### Task 1: Estrutura do aplicativo e identidade

**Files:**
- Create: `NexPerformance.csproj`
- Create: `App.xaml`
- Create: `App.xaml.cs`
- Create: `MainWindow.xaml`
- Create: `MainWindow.xaml.cs`

**Interfaces:**
- Produces: aplicativo WPF `NexPerformance` com janela principal navegavel.

- [ ] Criar a estrutura minima do projeto WPF.
- [ ] Implementar tokens visuais, sidebar e cinco destinos de navegacao.
- [ ] Compilar com `dotnet build` e corrigir todos os erros.
- [ ] Inicializar Git e registrar o marco.

### Task 2: Telemetria local da Visao geral

**Files:**
- Create: `Services/SystemMetricsService.cs`
- Modify: `MainWindow.xaml.cs`
- Modify: `MainWindow.xaml`

**Interfaces:**
- Produces: `SystemSnapshot SystemMetricsService.Capture()` e `double? SampleCpuUsage()`.

- [ ] Implementar captura de nome da CPU, RAM, disco e uptime.
- [ ] Implementar amostragem de CPU usando `GetSystemTimes`.
- [ ] Atualizar os cards periodicamente sem bloquear a interface.
- [ ] Verificar manualmente valores e estados indisponiveis.

### Task 3: Estados iniciais dos modulos

**Files:**
- Modify: `MainWindow.xaml`
- Modify: `MainWindow.xaml.cs`

**Interfaces:**
- Consumes: navegacao criada na Task 1.
- Produces: telas explicativas para Otimizar, Modo de jogo, Anti-Cheat e Defender.

- [ ] Criar a tela Otimizar com etapas futuras e nenhuma acao enganosa.
- [ ] Criar o bloqueio de sete dias como estado visual, sem liberar antes da implementacao real.
- [ ] Criar os escopos de leitura do Anti-Cheat e o modulo reservado do Defender.
- [ ] Compilar e navegar por todas as telas.

### Task 4: Verificacao e execucao visivel

**Files:**
- Modify: `README.md`

**Interfaces:**
- Produces: instrucoes de build e execucao local.

- [ ] Executar `dotnet build -c Debug` e confirmar zero erros.
- [ ] Iniciar `dotnet run --no-build` em processo visivel.
- [ ] Confirmar que a janela permanece aberta.
- [ ] Registrar status, limitacoes e proximo marco no README.

