# Fluxo de Três Botões Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A página Otimizar mostra um botão por vez — Preparar, depois Otimizar, depois Modo de Jogo — com reinício entre cada um, aviso de reinício com "Adiar 10 minutos" e Modo de Jogo ativável uma vez por inicialização.

**Architecture:** A regra fica em dois registros puros já existentes (`OptimizationLifecycle`, `OptimizationPageState`) mais um novo (`RestartPrompt`), todos testáveis sem WPF. A interface só lê o estágio calculado e ajusta visibilidade. O reinício real é uma chamada isolada em `SystemRestart`, nunca executada em modo de teste.

**Tech Stack:** C# / .NET 8 / WPF. Testes no console `NexPerformance.Tests` (funções `Check`, `Reject`, `RejectArgument` em `Program.cs`).

**Spec:** `docs/superpowers/specs/2026-11-22-otimizador-modo-de-jogo-design.md` (Parte 1). Este é o plano 1 de 4; os outros (ajustes não migrados + seis itens, Modo de Jogo inteligente, tema) vêm depois, cada um com seu plano.

## Global Constraints

- Trabalhar somente dentro de `C:\Users\Henrique\Pictures\teste\NEX-Performance`. `ResetExplode` e `NEXT-Optimizer` são só leitura.
- Preservar as alterações existentes; nunca `git reset --hard` nem comandos destrutivos.
- Manter o visual do Reset: reutilizar estilos `PrimaryButton`, `OutlineButton`, `H1`, `Sub`, `Label` e os recursos `Bg`, `Line`, `Muted`, `Faint`.
- Interface em português; mínimo 1366x768.
- Namespace `ResetExplode`.
- Em modo de teste (`OptimizationTestSession`), nada altera o Windows e nenhum reinício é pedido.
- Nunca reiniciar sem clique do usuário.
- Validade de 7 dias contada de `CompletedAtUtc` (inalterada).
- Antes de declarar uma tarefa concluída: `dotnet build ResetExplode.csproj` e `dotnet run --project NexPerformance.Tests` sem erro.

## Review Focus

1. **Identificador de inicialização ilegível** (`ReadWorkflowBoot()` devolve `null`): nenhum botão libera e a página diz que não foi possível confirmar o reinício — coberto na Tarefa 2.
2. **Configuração salva por versão anterior**, sem `CompletionBootId`: quem já tinha Modo de Jogo liberado continua com ele, sem exigir novo reinício — Tarefa 1.
3. **Relógio do Windows atrasado** depois de concluir (`now < CompletedAtUtc`): Modo de Jogo fica bloqueado, não liberado — Tarefa 1.
4. **Os 7 dias vencem enquanto espera o segundo reinício**: volta ao botão Preparar, sem ficar preso numa tela sem botão — Tarefa 2.
5. **Jogo abre com o aviso de reinício adiado**: o aviso não reaparece por cima do jogo; volta quando o jogo fecha — Tarefa 4.

---

### Task 0: Linha de base

**Files:** nenhum arquivo de código.

- [ ] **Step 1: Confirmar raiz e estado**

Run: `git -C C:\Users\Henrique\Pictures\teste\NEX-Performance status --short | Measure-Object`
Expected: cerca de 44 entradas no ramo `feature/reset-codebase`.

- [ ] **Step 2: Salvar o trabalho existente (somente com o OK do dono)**

```bash
git add -A
git commit -m "chore: salva a migracao NEX antes do fluxo de tres botoes"
```

Sem o OK, pular este passo e não fazer nenhum commit neste plano.

- [ ] **Step 3: Compilar e rodar os testes**

Run: `dotnet build ResetExplode.csproj` e `dotnet run --project NexPerformance.Tests`
Expected: build sem erro; testes terminam com código de saída 0 e só linhas `PASS`.

---

### Task 1: Ciclo de vida com segundo reinício e uso único por inicialização

**Files:**
- Modify: `OptimizationLifecycle.cs`
- Test: `NexPerformance.Tests/Program.cs` (logo após a linha de `"JSON roundtrip retains access evidence"`)

**Interfaces:**
- Produces, em `OptimizationLifecycle`:
  - `string? CompletionBootId { get; init; }`
  - `string? GameModeUsedBootId { get; init; }`
  - `bool AwaitsSecondRestart(string? currentBootId, DateTimeOffset now)`
  - `bool CanActivateGameMode(string? currentBootId, DateTimeOffset now)`
  - `OptimizationLifecycle UseGameMode(string bootId, DateTimeOffset now)` — lança `InvalidOperationException` se `CanActivateGameMode` for falso.
  - `Complete(...)` passa a gravar `CompletionBootId = bootId`.

- [ ] **Step 1: Escrever os testes que falham**

```csharp
// completed: concluído em "boot-2" às completedAt
Check(completed.CompletionBootId == "boot-2", "Completion records its boot");
Check(completed.AwaitsSecondRestart("boot-2", completedAt), "Same boot after completion awaits second restart");
Check(!completed.CanActivateGameMode("boot-2", completedAt), "Game Mode locked until second restart");
Check(!completed.AwaitsSecondRestart("boot-3", completedAt) && completed.CanActivateGameMode("boot-3", completedAt),
    "Second restart unlocks Game Mode");
Check(!completed.CanActivateGameMode(null, completedAt) && !completed.AwaitsSecondRestart(null, completedAt),
    "Unknown boot neither unlocks nor claims a pending restart");
var usedGameMode = completed.UseGameMode("boot-3", completedAt);
Check(usedGameMode.GameModeUsedBootId == "boot-3" && !usedGameMode.CanActivateGameMode("boot-3", completedAt),
    "Game Mode activates once per boot");
Check(usedGameMode.CanActivateGameMode("boot-4", completedAt), "Next boot allows Game Mode again");
Reject(() => usedGameMode.UseGameMode("boot-3", completedAt), "Second activation in the same boot rejected");
Reject(() => completed.UseGameMode("boot-2", completedAt), "Activation before second restart rejected");
Check(!completed.CanActivateGameMode("boot-3", completedAt.AddDays(7)), "Expired access cannot activate Game Mode");
Check(!completed.CanActivateGameMode("boot-3", completedAt.AddMinutes(-1)), "Clock before completion cannot activate Game Mode");
var legacyCompleted = completed with { CompletionBootId = null };
Check(!legacyCompleted.AwaitsSecondRestart("boot-2", completedAt) && legacyCompleted.CanActivateGameMode("boot-2", completedAt),
    "Completion saved by an older version keeps Game Mode access");
var usedRoundtrip = JsonSerializer.Deserialize<OptimizationLifecycle>(JsonSerializer.Serialize(usedGameMode))!;
Check(usedRoundtrip.GameModeUsedBootId == "boot-3" && usedRoundtrip.CompletionBootId == "boot-2",
    "JSON roundtrip retains boot evidence");
```

Usar os nomes de variáveis que já existem naquele trecho (`completed`, `completedAt`); se `completed` tiver sido criado com outro boot, ajustar os literais para manter a mesma relação (boot da conclusão, boot seguinte, boot depois).

- [ ] **Step 2: Rodar e ver falhar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: erro de compilação citando `CompletionBootId`.

- [ ] **Step 3: Implementar em `OptimizationLifecycle.cs`**

Regras: `AwaitsSecondRestart` = `HasGameAccess(now)` e boot atual conhecido e igual a `CompletionBootId`. `CanActivateGameMode` = `HasGameAccess(now)` e boot atual conhecido e diferente de `CompletionBootId` (nulo conta como diferente) e diferente de `GameModeUsedBootId`. Mensagem da exceção: `"O Modo de Jogo já foi usado nesta inicialização. Reinicie o PC para ativar de novo."`

- [ ] **Step 4: Rodar e ver passar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: código 0; as 13 linhas novas com `PASS`.

- [ ] **Step 5: Commit (se a Tarefa 0 fez commit)**

```bash
git add OptimizationLifecycle.cs NexPerformance.Tests/Program.cs
git commit -m "feat: segundo reinicio e uso unico do Modo de Jogo por inicializacao"
```

---

### Task 2: Estágio da página — um botão por vez

**Files:**
- Modify: `OptimizationPageState.cs`
- Test: `NexPerformance.Tests/Program.cs` (após o bloco de `OptimizationPageState.From` existente)

**Interfaces:**
- Consumes: Task 1.
- Produces:
  - `public enum OptimizationStage { Prepare, AwaitingFirstRestart, Finish, AwaitingSecondRestart, GameMode, RestartUnconfirmed }`
  - `OptimizationPageState` ganha `OptimizationStage Stage`, `bool ShowPrepareButton`, `bool ShowFinishButton`, `bool RestartPending`, `bool CanActivateGameMode`.
  - `From(...)` ganha o parâmetro opcional `string? currentBootId = null`, colocado por último para não quebrar as chamadas atuais.

Tabela que `From` implementa (fora do modo de teste):

| Condição | Stage | Preparar | Otimizar | Modo de Jogo |
|---|---|---|---|---|
| Sem preparo válido, ou 7 dias vencidos | `Prepare` | visível, habilitado conforme `CanPrepare` | visível, **desabilitado** | oculto |
| Preparado, mesmo boot | `AwaitingFirstRestart` | visível, desabilitado | visível, desabilitado | oculto |
| Preparado, boot diferente, não concluído | `Finish` | **oculto** | visível, habilitado conforme `CanFinish` | oculto |
| Concluído, mesmo boot | `AwaitingSecondRestart` | oculto | oculto | oculto |
| Concluído, boot diferente | `GameMode` | oculto | oculto | visível; habilitado se `CanActivateGameMode` |
| Preparado ou concluído e `currentBootId` nulo | `RestartUnconfirmed` | oculto | visível, desabilitado | oculto |

`RestartPending` é verdadeiro em `AwaitingFirstRestart` e `AwaitingSecondRestart`. `ShowGameMode` passa a ser verdadeiro só em `GameMode`. `NavigationLabel` é `"Modo de Jogo"` só em `GameMode`. Em modo de teste: `testModeCompleted` → `GameMode` com `CanActivateGameMode` verdadeiro; senão, `Prepare`/`Finish` conforme `canFinish`.

- [ ] **Step 1: Escrever os testes que falham**

```csharp
var stagePrepare = OptimizationPageState.From(initial, now, currentBootId: "boot-1");
Check(stagePrepare.Stage == OptimizationStage.Prepare && stagePrepare.ShowPrepareButton && stagePrepare.ShowFinishButton && !stagePrepare.CanFinish,
    "First stage shows Prepare and a locked Optimize");
var stageWait1 = OptimizationPageState.From(prepared, now, currentBootId: "boot-1");
Check(stageWait1.Stage == OptimizationStage.AwaitingFirstRestart && stageWait1.RestartPending && !stageWait1.CanPrepare,
    "Prepared in the same boot waits for the first restart");
var stageFinish = OptimizationPageState.From(prepared, now, canFinish: true, currentBootId: "boot-2");
Check(stageFinish.Stage == OptimizationStage.Finish && !stageFinish.ShowPrepareButton && stageFinish.ShowFinishButton && stageFinish.CanFinish,
    "After the first restart only Optimize remains");
var stageWait2 = OptimizationPageState.From(completed, completedAt, currentBootId: "boot-2");
Check(stageWait2.Stage == OptimizationStage.AwaitingSecondRestart && stageWait2.RestartPending
    && !stageWait2.ShowPrepareButton && !stageWait2.ShowFinishButton && !stageWait2.ShowGameMode,
    "Completed in the same boot waits for the second restart with no action button");
var stageGame = OptimizationPageState.From(completed, completedAt, currentBootId: "boot-3");
Check(stageGame.Stage == OptimizationStage.GameMode && stageGame.ShowGameMode && stageGame.CanActivateGameMode
    && stageGame.NavigationLabel == "Modo de Jogo" && !stageGame.ShowPrepareButton && !stageGame.ShowFinishButton,
    "After the second restart only Game Mode remains");
var stageGameUsed = OptimizationPageState.From(usedGameMode, completedAt, currentBootId: "boot-3");
Check(stageGameUsed.Stage == OptimizationStage.GameMode && !stageGameUsed.CanActivateGameMode,
    "Used Game Mode stays visible but locked until restart");
var stageUnknownBoot = OptimizationPageState.From(prepared, now, canFinish: false, currentBootId: null);
Check(stageUnknownBoot.Stage == OptimizationStage.RestartUnconfirmed && !stageUnknownBoot.CanFinish && !stageUnknownBoot.ShowPrepareButton,
    "Unreadable boot id unlocks nothing");
var stageExpiredWhileWaiting = OptimizationPageState.From(completed, completedAt.AddDays(7), currentBootId: "boot-2");
Check(stageExpiredWhileWaiting.Stage == OptimizationStage.Prepare && stageExpiredWhileWaiting.CanPrepare,
    "Expiry during the second wait returns to Prepare");
var stageTestDone = OptimizationPageState.From(initial, now, testModeEnabled: true, testModeCompleted: true);
Check(stageTestDone.Stage == OptimizationStage.GameMode && stageTestDone.CanActivateGameMode,
    "Test mode reaches Game Mode without a boot id");
```

- [ ] **Step 2: Rodar e ver falhar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: erro de compilação citando `OptimizationStage`.

- [ ] **Step 3: Implementar em `OptimizationPageState.cs`** conforme a tabela. Manter os quatro parâmetros posicionais atuais do registro e acrescentar os novos como propriedades `init` com padrão, para as chamadas existentes continuarem compilando.

- [ ] **Step 4: Rodar e ver passar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: código 0. Os testes antigos de `gamePage` (`OptimizationPageState.From(completed, completedAt)` sem boot) caem em `RestartUnconfirmed`; atualizá-los para passar `currentBootId: "boot-3"`.

- [ ] **Step 5: Commit**

```bash
git add OptimizationPageState.cs NexPerformance.Tests/Program.cs
git commit -m "feat: estagio da pagina Otimizar com um botao por vez"
```

---

### Task 3: Ligar a página ao estágio

**Files:**
- Modify: `MainWindow.OptimizationPage.cs:47-100`
- Modify: `MainWindow.Workflow.cs:27-60` (as duas chamadas de `OptimizationPageState.From`) e o handler do botão `BtnOptimize`
- Modify: `MainWindow.xaml:1993` (subtítulo) e `:2056-2059`

**Interfaces:**
- Consumes: `OptimizationStage` e as propriedades da Task 2; `UseGameMode` da Task 1; `ReadWorkflowBoot()` que já existe.

- [ ] **Step 1: Passar `currentBootId: ReadWorkflowBoot()`** nas três chamadas de `OptimizationPageState.From`.

- [ ] **Step 2: Visibilidade pelos estágios.** `BtnWorkflowPrepare.Visibility` segue `ShowPrepareButton`; `BtnWorkflowFinish.Visibility` segue `ShowFinishButton`; `BtnOptimize.IsEnabled` segue `CanActivateGameMode` (somado às travas que já existem).

- [ ] **Step 3: Textos fixos por estágio em `WorkflowStatus`:**

| Stage | Texto |
|---|---|
| `AwaitingFirstRestart` | `Etapa 1 concluída. Reinicie o PC para liberar a etapa 2.` |
| `Finish` | `PC reiniciado. Falta só a etapa 2.` |
| `AwaitingSecondRestart` | `Otimização concluída. Reinicie o PC para liberar o Modo de Jogo.` |
| `RestartUnconfirmed` | `Não foi possível confirmar o reinício do Windows. Reinicie o PC e abra o app de novo.` |
| `GameMode` com `CanActivateGameMode` falso | `Modo de Jogo já usado nesta inicialização. Reinicie o PC para ativar de novo.` |

Rótulos: `BtnWorkflowFinish.Content = "2 · OTIMIZAR"`. Subtítulo da linha 1993: `Prepare, reinicie, otimize, reinicie: depois é só o Modo de Jogo`.

- [ ] **Step 4: Registrar o uso no clique de `BtnOptimize`.** Antes de rodar a rotina atual, fora do modo de teste: `_settings.OptimizationWorkflow = state.UseGameMode(boot, DateTimeOffset.UtcNow); _settings.Save();` e atualizar a página. Se `Save()` falhar, não executar o Modo de Jogo e mostrar o erro em `WorkflowStatus`.

- [ ] **Step 5: Verificar**

Run: `dotnet build ResetExplode.csproj` e `dotnet run --project NexPerformance.Tests`
Expected: sem erro. Depois abrir o app com `--test-mode`, percorrer preparar → concluir e conferir que só um botão de ação aparece por vez. Capturar a tela em `docs/` como evidência.

- [ ] **Step 6: Commit**

```bash
git add MainWindow.OptimizationPage.cs MainWindow.Workflow.cs MainWindow.xaml
git commit -m "feat: pagina Otimizar mostra um botao por vez"
```

---

### Task 4: Aviso de reinício com "Adiar 10 minutos"

**Files:**
- Create: `RestartPrompt.cs`
- Create: `SystemRestart.cs`
- Create: `RestartPromptWindow.xaml`, `RestartPromptWindow.xaml.cs`
- Modify: `MainWindow.Workflow.cs` (após preparar e após concluir, e num `DispatcherTimer` de 30 s)
- Modify: `NexPerformance.Tests/NexPerformance.Tests.csproj` (incluir `../RestartPrompt.cs`)
- Test: `NexPerformance.Tests/Program.cs`

**Interfaces:**
- Consumes: `RestartPending` da Task 2.
- Produces:

```csharp
public enum RestartChoice { RestartNow, Postpone, Later }
public sealed record RestartPrompt(DateTimeOffset? NextShowAtUtc = null, bool Dismissed = false)
{
    public static readonly TimeSpan PostponeDelay = TimeSpan.FromMinutes(10);
    public bool ShouldShow(DateTimeOffset now, bool restartPending, bool gameRunning, bool testMode);
    public RestartPrompt Apply(RestartChoice choice, DateTimeOffset now);
}
public static class SystemRestart { public static void Request(); } // shutdown.exe /r /t 0
```

Regras: `ShouldShow` é falso se `!restartPending`, se `testMode`, se `gameRunning`, se `Dismissed`, ou se `now < NextShowAtUtc`. `Apply(Postpone)` define `NextShowAtUtc = now + 10 min` e `Dismissed = false`. `Apply(Later)` define `Dismissed = true` (o aviso não volta nesta execução do app; o texto de `WorkflowStatus` continua pedindo o reinício). `Apply(RestartNow)` devolve o próprio registro; quem chama executa `SystemRestart.Request()`. O estado vive em memória, não em disco.

- [ ] **Step 1: Escrever os testes que falham**

```csharp
var restartPrompt = new RestartPrompt();
Check(restartPrompt.ShouldShow(now, restartPending: true, gameRunning: false, testMode: false), "Pending restart shows the prompt");
Check(!restartPrompt.ShouldShow(now, restartPending: false, gameRunning: false, testMode: false), "No pending restart, no prompt");
Check(!restartPrompt.ShouldShow(now, restartPending: true, gameRunning: true, testMode: false), "Prompt never covers a running game");
Check(!restartPrompt.ShouldShow(now, restartPending: true, gameRunning: false, testMode: true), "Test mode never asks for a restart");
var postponedPrompt = restartPrompt.Apply(RestartChoice.Postpone, now);
Check(postponedPrompt.NextShowAtUtc == now.AddMinutes(10), "Postpone waits exactly ten minutes");
Check(!postponedPrompt.ShouldShow(now.AddMinutes(10).AddTicks(-1), true, false, false), "Postponed prompt stays hidden before ten minutes");
Check(postponedPrompt.ShouldShow(now.AddMinutes(10), true, false, false), "Postponed prompt returns at ten minutes");
Check(!postponedPrompt.ShouldShow(now.AddMinutes(10), true, true, false) && postponedPrompt.ShouldShow(now.AddMinutes(25), true, false, false),
    "Postponed prompt waits for the game to close");
var dismissedPrompt = restartPrompt.Apply(RestartChoice.Later, now);
Check(!dismissedPrompt.ShouldShow(now.AddHours(3), true, false, false), "Later silences the prompt for this run");
Check(dismissedPrompt.Apply(RestartChoice.Postpone, now).ShouldShow(now.AddMinutes(10), true, false, false), "Postpone re-arms a dismissed prompt");
```

- [ ] **Step 2: Rodar e ver falhar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: erro de compilação citando `RestartPrompt`.

- [ ] **Step 3: Implementar `RestartPrompt.cs`** e incluí-lo no `.csproj` de testes.

- [ ] **Step 4: Rodar e ver passar**

Run: `dotnet run --project NexPerformance.Tests`
Expected: código 0.

- [ ] **Step 5: Implementar `SystemRestart.Request()`** com `Process.Start` de `shutdown.exe` e argumentos `/r /t 0`, sem janela. Não entra no projeto de testes.

- [ ] **Step 6: Implementar `RestartPromptWindow`** no estilo de `ToastWindow.xaml`: título `Reinício necessário`, texto do estágio (Task 3), lista dos programas com janela aberta (nome do processo, no máximo 8, com `e mais N` se passar), e três botões: `REINICIAR AGORA` (`PrimaryButton`), `ADIAR 10 MINUTOS` (`OutlineButton`), `DEPOIS` (`OutlineButton`). Fechar pelo X equivale a `Later`. A janela devolve um `RestartChoice`.

- [ ] **Step 7: Ligar em `MainWindow.Workflow.cs`.** Um campo `_restartPrompt`; um `DispatcherTimer` de 30 s e uma chamada logo após preparar e após concluir avaliam `ShouldShow(DateTimeOffset.UtcNow, page.RestartPending, gameRunning, testMode)`. `gameRunning` usa o que `GameLauncher` já sabe sobre o jogo lançado pelo app; sem jogo lançado pelo app, é falso (o vigia de fundo é do plano do Modo de Jogo). Com `RestartNow`, chamar `SystemRestart.Request()`.

- [ ] **Step 8: Verificar**

Run: `dotnet build ResetExplode.csproj` e `dotnet run --project NexPerformance.Tests`
Expected: sem erro. Não testar `REINICIAR AGORA` de verdade sem avisar o dono; conferir `ADIAR` e `DEPOIS` abrindo a janela por um atalho temporário de depuração, removido antes do commit.

- [ ] **Step 9: Commit**

```bash
git add RestartPrompt.cs SystemRestart.cs RestartPromptWindow.xaml RestartPromptWindow.xaml.cs MainWindow.Workflow.cs NexPerformance.Tests
git commit -m "feat: aviso de reinicio com adiar 10 minutos"
```

---

### Task 5: Regras e documentação

**Files:**
- Modify: `AGENTS.md` (seções "Como trabalhar neste PC" e "Arquitetura de produto")
- Modify: `docs/next-engine-migration-status.md` (acrescentar uma seção no fim)

- [ ] **Step 1: `AGENTS.md`.** Trocar a linha `Nao desativar Defender, UAC, Windows Update, Secure Boot, Integridade de Memoria ou protecoes de Anti-Cheat em nome de desempenho.` por:

```
- Nao desativar Defender, UAC, Secure Boot, Integridade de Memoria ou protecoes de Anti-Cheat em nome de desempenho.
- Windows Update pode ser bloqueado pelo fluxo de otimizacao (decisao do dono em 22/11/2026), sempre com o estado anterior salvo, botao "Religar" visivel e lembrete de que esta desligado.
```

Na linha de `Otimizar` da arquitetura, acrescentar: `Um botao por vez: Preparar, reinicio, Otimizar, reinicio, Modo de Jogo. O Modo de Jogo ativa uma vez por inicializacao.`

- [ ] **Step 2: Status.** Registrar o que este plano entregou e o que segue pendente (ajustes não migrados, seis itens, Modo de Jogo inteligente, tema, teste em Windows real).

- [ ] **Step 3: Commit**

```bash
git add AGENTS.md docs/next-engine-migration-status.md
git commit -m "docs: regras do fluxo de tres botoes"
```
