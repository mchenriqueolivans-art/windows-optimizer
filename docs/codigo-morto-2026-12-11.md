# Código morto achado em 11 Dez 2026 (para a manutenção)

Varredura só de leitura (nome que só aparece na própria declaração, contando handlers do XAML e nameof).

## Primeiro (risco baixo)
1. Painel de módulos: OpenModules/CloseModules/PaintModules/Modules*_Click, `_modulesKeysHooked`, `ModulesSheet` (MainWindow.xaml ~2770-2831), `DashOptimize_Click` (MainWindow.Modules.cs).
2. GameLauncher.RunAsync (lançador antigo "RESET JOGOS") e a cadeia: BuildArgs, FindMainExe, SetGpuPreference, SetDisableFso, PowerCfg, JournaledPlan, ActiveScheme, FindGameProcess, GameProfile/GameProfiles. Ajustar o teste FixTweakChecks.cs:146.
3. Escrita NVML (SetPowerLimitMw, LockGpuClocks, ResetGpuClocks, Explain, DllImports nvmlDeviceSet*) e SensorMonitor.DiagnoseCpuSensors/CpuSensorProblem/IsPawnIOInstalled/CpuLoad/CpuPower.
4. StartupManager.Remove/Restore/RestoreShortcut, StartupRemoval (FlowRules.cs), AppSettings.StartupRemoved (risco médio: backups antigos).
5. Imagens: Assets/logo.png, logo-badge.png, logo-dark.png, hidra-simbolo-fundo-preto.png, optimize-bg.png (+ chaves OptimizeArt, HermesLogo, LogoMark).
6. PageRestore/NavRestore, PageDefender ("EM BREVE"), SideGameMode e o ramo de animação SyncSidePulse.
7. PESO: MainWindow.DashExtras.cs:32-47 roda `netsh wlan show interfaces` a cada ~10 s só para pintar textos escondidos (DashNetValue/DashHealthShield). Apagar economiza um processo por ciclo.

## Soltos
UpdateButtonText/_updateStatus, Tweak_Click, OpenMyPcSection, RestartPromptWindow.OpenWindowNames, NoFollowFs FinalPathOf/CopyWithinFolder/RoamingAppData*, MaintenanceRules.HourName, HermesPlans.MonthlyLine, VdfNode.GetOrAddChild, StageSteps, SystemStateAccessor.Supports, IsEco/IsHolding/IsAnimating, TweakCatalog.TcpipParameters (duplicada), RestoreRuntime.ClearTestActivation, AppSettings BenchRun/BenchRecord/BenchRuns/BenchRecords/LightTheme, grids ocultos OptStatus*, montagem de AcGamesList.ItemsSource.

## Só os testes usam (apagar quebra teste)
NexOptimizationCatalog.cs inteiro; AwinPublisherId/PartStores.Awin; regras puras testadas de propósito.

## Interruptores (proposital)
- Comentário de App.LoginEnabled está trocado (diz "desligado", valor true).
- VerificationEnabled sempre true: ActivationWindow, PassesActivationGate, TestActivation ("pagamento fake") nunca rodam.

## Outros
- csproj: `System.GC.ConserveMemory` está dentro do Target BlackHoleCompanionHashes; provavelmente não vale. Mover para um ItemGroup de topo.
- Lang/*.json: ~158 de 2710 chaves sem uso (muitas ainda dizem "Hermes Optimizer").
- %LOCALAPPDATA%\HermesOptimizer acumula sessao.bin.*.tmp de logins que falharam: limpar sobras.
