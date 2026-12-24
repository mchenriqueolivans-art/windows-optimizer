using System.IO;

namespace ResetExplode;

/// <param name="InstallerType">Tipo de instalador que o winget deve usar, quando o pacote tem mais de um.</param>
public sealed record RuntimePackage(string Id, string Title, string PackageId, string? InstallerType = null);

/// <summary>
/// O conteúdo dos botões 1 (Preparar, 1.1–1.12) e 2 (Otimizar, 2.1–2.10), como em
/// docs/superpowers/specs/2026-11-23-catalogo-de-ajustes.md. Puro: monta as etapas a partir do perfil do PC;
/// quem executa é o <see cref="TweakRunner"/> com os leitores e o diário do contexto.
/// </summary>
public static class TweakCatalog
{
    /// <summary>Identificador no diário de tudo que o item 1.11 grava: "Religar Windows Update" desfaz só estes registros.</summary>
    public const string WindowsUpdateActionId = "windows-update";
    public const long EventLogExportCapBytes = 300L * 1024 * 1024;

    public static IReadOnlyList<string> EventLogs { get; } = new[] { "Application", "System", "Setup" };

    public static IReadOnlyList<RuntimePackage> RuntimePackages { get; } = new[]
    {
        new RuntimePackage("vcredist-x64", "Visual C++ 2015-2022 x64", "Microsoft.VCRedist.2015+.x64"),
        new RuntimePackage("vcredist-x86", "Visual C++ 2015-2022 x86", "Microsoft.VCRedist.2015+.x86"),
        // Os antigos (dono, 5 Dez 2026): jogo feito com eles não abre sem os DLLs. Só entra o que FALTAR (qualquer versão
        // instalada conta, ver RuntimeDetection), sempre o pacote oficial da Microsoft pelo winget.
        new RuntimePackage("vcredist-2013-x64", "Visual C++ 2013 x64", "Microsoft.VCRedist.2013.x64"),
        new RuntimePackage("vcredist-2013-x86", "Visual C++ 2013 x86", "Microsoft.VCRedist.2013.x86"),
        new RuntimePackage("vcredist-2012-x64", "Visual C++ 2012 x64", "Microsoft.VCRedist.2012.x64"),
        new RuntimePackage("vcredist-2012-x86", "Visual C++ 2012 x86", "Microsoft.VCRedist.2012.x86"),
        new RuntimePackage("vcredist-2010-x64", "Visual C++ 2010 x64", "Microsoft.VCRedist.2010.x64"),
        new RuntimePackage("vcredist-2010-x86", "Visual C++ 2010 x86", "Microsoft.VCRedist.2010.x86"),
        new RuntimePackage("vcredist-2008-x64", "Visual C++ 2008 x64", "Microsoft.VCRedist.2008.x64"),
        new RuntimePackage("vcredist-2008-x86", "Visual C++ 2008 x86", "Microsoft.VCRedist.2008.x86"),
        new RuntimePackage("vcredist-2005-x64", "Visual C++ 2005 x64", "Microsoft.VCRedist.2005.x64"),
        new RuntimePackage("vcredist-2005-x86", "Visual C++ 2005 x86", "Microsoft.VCRedist.2005.x86"),
        // O pacote do DirectX tem também uma versão de loja (MSIX) que o winget escolhe sozinho e que não põe o
        // d3dx9_43.dll no Windows; o "exe" é o dxwebsetup.exe oficial da Microsoft (revisão de 5 Dez 2026).
        new RuntimePackage("directx", "DirectX (componentes legados)", "Microsoft.DirectX", InstallerType: "exe"),
    };

    public static IReadOnlyList<string> PrepareNames { get; } = new[]
    {
        "Leitura inicial", "Ponto de restauração", "Componentes", "Limpeza", "Visual", "Segundo plano e privacidade",
        "Notificações", "Energia", "Pagefile", "DNS", "Windows Update", "Integridade",
    };

    public static IReadOnlyList<string> FinishNames { get; } = new[]
    {
        "Jogos", "Prioridade", "Jogos instalados", "Vídeo", "Energia fina", "Rede", "Serviços", "Boot",
        "Logs de eventos", "Conferência",
    };

    private const string Hkcu = @"HKEY_CURRENT_USER\";
    private const string Hklm = @"HKEY_LOCAL_MACHINE\";
    private const string Advanced = Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string GameBar = Hkcu + @"Software\Microsoft\GameBar";
    private const string GameConfigStore = Hkcu + @"System\GameConfigStore";
    private const string GameDvr = Hkcu + @"Software\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GraphicsDrivers = Hklm + @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    private const string SystemProfile = Hklm + @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string DirectXPreferences = Hkcu + @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string SessionManagerKernel = Hklm + @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";

    // ------------------------------------------------------------------ valores

    public static AppliedValue Dword(string location, string name, int value, ChangeKind kind = ChangeKind.RegistryValue) =>
        new(new ChangeTarget(kind, location, name), ChangeValue.Of(value.ToString(), ChangeDataKinds.DWord));

    public static AppliedValue Text(string location, string name, string value) =>
        new(new ChangeTarget(ChangeKind.RegistryValue, location, name), ChangeValue.Of(value, ChangeDataKinds.String));

    private static AppliedValue Policy(string location, string name, int value) => Dword(location, name, value, ChangeKind.PolicyValue);

    private static string? DesktopOnly(MachineProfile profile) =>
        profile.HasBattery ? "Notebook: este ajuste é só para PC de mesa." : null;

    // ------------------------------------------------------------------ botão 1

    public static IReadOnlyList<TweakStep> Prepare(MachineProfile profile, AppSettings? settings = null)
    {
        settings ??= new AppSettings();
        return new[]
        {
            Step("1.1", 0, TimeSpan.FromSeconds(6), Baseline(profile, settings)),
            Step("1.2", 1, TimeSpan.FromSeconds(30), RestorePoint()),
            // 5 min: 13 pacotes pequenos pelo winget (2015-2022, 2005–2013 e DirectX) + .NET 3.5 e DirectPlay.
            Step("1.3", 2, TimeSpan.FromMinutes(5), Components()),
            Step("1.4", 3, TimeSpan.FromSeconds(20), Cleanup()),
            Step("1.5", 4, TimeSpan.FromSeconds(3), Visual()),
            Step("1.6", 5, TimeSpan.FromSeconds(10), Privacy()),
            Step("1.7", 6, TimeSpan.FromSeconds(3), Notifications()),
            Step("1.8", 7, TimeSpan.FromSeconds(6), Power(profile)),
            Step("1.9", 8, TimeSpan.FromSeconds(22), Pagefile(profile)),
            Step("1.10", 9, TimeSpan.FromSeconds(12), Dns(profile, settings)),
            Step("1.11", 10, TimeSpan.FromSeconds(6), WindowsUpdate()),
            Step("1.12", 11, TimeSpan.FromMinutes(8), Integrity()),
        };
    }

    private static TweakStep Step(string id, int nameIndex, TimeSpan expected, IEnumerable<TweakItem> items, bool finish = false) => new()
    {
        Id = id,
        Name = (finish ? FinishNames : PrepareNames)[nameIndex],
        Expected = expected,
        Items = items.ToArray(),
    };

    private static IEnumerable<TweakItem> Baseline(MachineProfile profile, AppSettings settings)
    {
        yield return new TweakItem
        {
            Id = "leitura", Title = "Leitura inicial", ActionId = "1.1.leitura",
            Action = (context, item) =>
            {
                var added = context.System.CaptureBaseline(BaselineTargets(profile, settings));
                return new[]
                {
                    added > 0
                        ? Result(context, "1.1", item, ItemOutcomeKind.Applied, $"{added} valores originais guardados.")
                        : Result(context, "1.1", item, ItemOutcomeKind.AlreadySet, "A leitura inicial já estava completa."),
                };
            },
        };
    }

    private static IEnumerable<TweakItem> RestorePoint()
    {
        yield return new TweakItem
        {
            Id = "ponto", Title = "Ponto de restauração", ActionId = "1.2.ponto",
            Precondition = profile => profile.SystemProtectionOn == false
                ? "A Proteção do Sistema está desligada; segue sem ponto de restauração." : null,
            Action = (context, item) =>
            {
                var created = context.System.CreateRestorePoint("HIDRA Optimizer");
                return new[]
                {
                    created.Result switch
                    {
                        RestorePointResult.Created => Result(context, "1.2", item, ItemOutcomeKind.Applied, created.Detail),
                        RestorePointResult.Throttled => Result(context, "1.2", item, ItemOutcomeKind.AlreadySet, created.Detail),
                        _ => Result(context, "1.2", item, ItemOutcomeKind.Skipped, created.Detail),
                    },
                };
            },
        };
    }

    private static IEnumerable<TweakItem> Components()
    {
        foreach (var package in RuntimePackages)
            yield return new TweakItem
            {
                Id = package.Id, Title = package.Title, ActionId = "1.3." + package.Id,
                Action = (context, item) => InstallRuntime(context, item, package),
            };

        var netFx = WindowsFeatureAccessor.TargetFor("NetFx3");
        yield return new TweakItem
        {
            Id = "netfx3", Title = ".NET Framework 3.5", ActionId = "1.3.netfx3", Targets = new[] { netFx },
            Desired = context => context.Accessor.Read(netFx).Exists
                ? TweakDesired.Set(new AppliedValue(netFx, ChangeValue.Of("Enabled")))
                : TweakDesired.Skip("Recurso não existe nesta edição do Windows."),
        };

        var legacy = WindowsFeatureAccessor.TargetFor("LegacyComponents");
        var directPlay = WindowsFeatureAccessor.TargetFor("DirectPlay");
        yield return new TweakItem
        {
            Id = "directplay", Title = "DirectPlay", ActionId = "1.3.directplay", Targets = new[] { legacy, directPlay },
            Desired = context =>
            {
                if (!context.Accessor.Read(directPlay).Exists) return TweakDesired.Skip("Recurso não existe nesta edição do Windows.");
                var values = new List<AppliedValue>();
                // O pai (Componentes Herdados) primeiro: assim o DISM não precisa de /All e cada um volta sozinho.
                if (context.Accessor.Read(legacy).Exists) values.Add(new AppliedValue(legacy, ChangeValue.Of("Enabled")));
                values.Add(new AppliedValue(directPlay, ChangeValue.Of("Enabled")));
                return TweakDesired.Set(values);
            },
        };
    }

    private static IReadOnlyList<ItemOutcome> InstallRuntime(TweakContext context, TweakItem item, RuntimePackage package)
    {
        if (context.System.IsRuntimeInstalled(package.Id))
            return new[] { Result(context, "1.3", item, ItemOutcomeKind.AlreadySet, "Já instalado.") };
        var winget = context.System.FindWinget();
        if (winget is null)
            return new[] { Result(context, "1.3", item, ItemOutcomeKind.Skipped, "O winget não está disponível neste PC; o componente não foi instalado.") };
        if (context.WingetTimedOut)
            return new[] { Result(context, "1.3", item, ItemOutcomeKind.Skipped, "O winget não respondeu a tempo; o componente não foi instalado.") };

        // Conferência de segurança: o que já estava no PC tem que continuar lá depois do winget. Se algo sumir, o
        // relatório diz qual foi (nunca "Instalado." calado em cima de uma remoção).
        var presentBefore = RuntimePackages.Where(other => other.Id != package.Id && context.System.IsRuntimeInstalled(other.Id)).ToArray();
        int code;
        try { code = context.System.InstallPackage(winget, package.PackageId); }
        catch (TimeoutException) { context.WingetTimedOut = true; throw; } // este item vira falha; os próximos pulam
        var outcomes = new List<ItemOutcome>();
        if (!context.System.IsRuntimeInstalled(package.Id))
            outcomes.Add(Result(context, "1.3", item, ItemOutcomeKind.Failed, $"O winget terminou com código {code} e o componente não aparece instalado."));
        else
        {
            var note = context.RecordNonRestorable("componente-" + package.Id, package.Title,
                "Instalado pelo winget. Componentes instalados ficam no PC (exceção declarada).");
            outcomes.Add(Result(context, "1.3", item, ItemOutcomeKind.Applied, "Instalado." + note));
        }
        foreach (var lost in presentBefore.Where(other => !context.System.IsRuntimeInstalled(other.Id)))
            outcomes.Add(new ItemOutcome("1.3", lost.Id, lost.Title, ItemOutcomeKind.Failed,
                string.Format("Sumiu depois que o winget instalou {0}; para reinstalar, desfaça no Perfil e rode a etapa 1 de novo.", package.Title)));
        return outcomes;
    }

    private static IEnumerable<TweakItem> Cleanup()
    {
        yield return new TweakItem
        {
            // Só a Temp do usuário: caches de shader ficam de propósito (apagá-los faz cada jogo recompilar e engasgar).
            Id = "temporarios", Title = "Arquivos temporários", ActionId = "1.4.temporarios",
            Action = (context, item) =>
            {
                var summary = context.System.QuarantineTemporaryFiles(context.Recorder);
                var failures = summary.Failures > 0 ? $" {summary.Failures} arquivo(s) em uso ficaram no lugar." : "";
                return new[]
                {
                    summary.Files == 0
                        ? Result(context, "1.4", item, summary.Failures > 0 ? ItemOutcomeKind.Failed : ItemOutcomeKind.AlreadySet,
                            (summary.Detail ?? "Nada para limpar.") + failures)
                        : Result(context, "1.4", item, ItemOutcomeKind.Applied,
                            $"{summary.Files} arquivo(s), {Megabytes(summary.Bytes)} apagados.{failures}"),
                };
            },
        };
        yield return new TweakItem
        {
            Id = "cache-windows-update", Title = "Cache de download do Windows Update", ActionId = "1.4.cache-windows-update",
            Action = (context, item) =>
            {
                var summary = context.System.DeleteUpdateDownloadCache();
                if (summary.Files == 0)
                    return new[] { Result(context, "1.4", item, summary.Failures > 0 ? ItemOutcomeKind.Failed : ItemOutcomeKind.AlreadySet,
                        summary.Failures > 0 ? $"{summary.Failures} arquivo(s) em uso; nada foi apagado." : "Nada para limpar.") };
                var note = context.RecordNonRestorable("limpeza-cache-windows-update-" + Stamp(context), item.Title,
                    $"{summary.Files} arquivo(s), {Megabytes(summary.Bytes)} apagados. Sem volta: o Windows baixa de novo quando precisar.");
                return new[] { Result(context, "1.4", item, ItemOutcomeKind.Applied, $"{summary.Files} arquivo(s), {Megabytes(summary.Bytes)} apagados." + note) };
            },
        };
    }

    private static IEnumerable<TweakItem> Visual()
    {
        yield return TweakItem.Set("transparencia", "Transparência", "1.5.transparencia",
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0));
        yield return TweakItem.Set("animacoes", "Animações", "1.5.animacoes",
            Text(Hkcu + @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
            Dword(Advanced, "TaskbarAnimations", 0),
            Dword(Advanced, "ListviewAlphaSelect", 0));
        yield return TweakItem.Set("sombras", "Sombras", "1.5.sombras", Dword(Advanced, "ListviewShadow", 0));
        yield return TweakItem.Set("atraso-inicializacao", "Atraso de inicialização", "1.5.atraso-inicializacao",
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0));
        // "Efeitos mínimos" personalizado (VisualFXSetting=3), mantendo suavização de fonte e miniaturas.
        yield return TweakItem.Set("efeitos-minimos", "Efeitos visuais mínimos", "1.5.efeitos-minimos",
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3),
            new AppliedValue(new ChangeTarget(ChangeKind.RegistryValue, Hkcu + @"Control Panel\Desktop", "UserPreferencesMask"),
                ChangeValue.Of("9012038010000000", ChangeDataKinds.Binary)),
            Text(Hkcu + @"Control Panel\Desktop", "DragFullWindows", "0"),
            Text(Hkcu + @"Control Panel\Desktop", "FontSmoothing", "2"),
            Dword(Advanced, "IconsOnly", 0));
    }

    private static IEnumerable<TweakItem> Privacy()
    {
        // Só a preferência do usuário: a política de máquina LetAppsRunInBackground=2 (Force Deny) valia para todos
        // os usuários e apps e quebrava notificações de WhatsApp, Teams, Phone Link e alarmes (auditoria I4).
        yield return TweakItem.Set("apps-segundo-plano", "Apps em segundo plano", "1.6.apps-segundo-plano",
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1));
        yield return TweakItem.Set("busca", "Sugestões na busca", "1.6.busca",
            Policy(Hkcu + @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1));
        // BingSearchEnabled só é lido pela busca do Windows 10.
        yield return WithPrecondition(TweakItem.Set("bing", "Bing na busca", "1.6.busca",
                Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0)),
            p => p.WindowsBuild >= 22000 ? "O Windows 11 não lê mais este valor." : null);
        // No 24H2 o Copilot virou um app comum: o botão e a política antiga não fazem nada.
        yield return WithPrecondition(TweakItem.Set("copilot", "Botão do Copilot", "1.6.copilot",
                Dword(Advanced, "ShowCopilotButton", 0),
                Policy(Hkcu + @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1)),
            p => p.WindowsBuild >= 26100 ? "No Windows 11 24H2 o Copilot é um app; estes valores não têm efeito." : null);
        const string delivery = Hkcu + @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        yield return TweakItem.Set("sugestoes", "Sugestões e anúncios", "1.6.sugestoes",
            Dword(delivery, "SubscribedContent-338388Enabled", 0),
            Dword(delivery, "SubscribedContent-338389Enabled", 0),
            Dword(delivery, "SubscribedContent-353694Enabled", 0),
            Dword(delivery, "SystemPaneSuggestionsEnabled", 0),
            Dword(delivery, "SilentInstalledAppsEnabled", 0),
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0));
        // 1 = dados obrigatórios: o mínimo que vale em todas as edições (0 só existe no Enterprise e afeta outros recursos).
        // Nunca sobe um valor mais restrito: com 0 (Enterprise/Education) fica como está.
        var telemetry = Policy(Hklm + @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1);
        yield return new TweakItem
        {
            Id = "telemetria", Title = "Telemetria mínima", ActionId = "1.6.telemetria", Targets = new[] { telemetry.Target },
            Desired = context =>
            {
                var current = context.Accessor.Read(telemetry.Target);
                return current.Exists && int.TryParse(current.Data, out var level) && level <= 1
                    ? TweakDesired.Set(new AppliedValue(telemetry.Target, current))
                    : TweakDesired.Set(telemetry);
            },
        };
        const string system = Hklm + @"SOFTWARE\Policies\Microsoft\Windows\System";
        yield return TweakItem.Set("historico", "Histórico de atividades", "1.6.historico",
            Policy(system, "EnableActivityFeed", 0), Policy(system, "PublishUserActivities", 0), Policy(system, "UploadUserActivities", 0));
        // Pedido do dono (11 Dez 2026): Integridade de Memória (HVCI) desligada, igual a reg add ...HypervisorEnforcedCodeIntegrity
        // /v Enabled /d 0. Vale depois de reiniciar; o Desfazer volta o valor original. Se o VALORANT pedir ("VAN: Restriction"),
        // a aba Anti-Cheat ensina a religar.
        // Regra do dono (15 Dez 2026): quem joga VALORANT fica com a HVCI ligada (o Vanguard exige; ver ValorantPlaytime).
        yield return WithPrecondition(TweakItem.Set("integridade-memoria", "Integridade de Memória (HVCI) desligada", "1.6.integridade-memoria",
            Dword(Hklm + @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0)), ValorantKeepsHvci);
        foreach (var task in CatalogTargets.ScheduledTasks)
        {
            var target = ScheduledTaskAccessor.TargetFor(task);
            var name = task[(task.LastIndexOf('\\') + 1)..];
            yield return new TweakItem
            {
                Id = "tarefa-" + name.Replace(' ', '-').ToLowerInvariant(), Title = "Tarefa de telemetria · " + name, ActionId = "1.6.tarefas",
                Targets = new[] { target },
                Desired = context => context.Accessor.Read(target).Exists
                    ? TweakDesired.Set(new AppliedValue(target, ChangeValue.Of("Disabled")))
                    : TweakDesired.Skip("A tarefa não existe neste Windows."),
            };
        }
        yield return WithPrecondition(TweakItem.Set("limites-diagnostico", "Limitar diagnósticos opcionais", "1.6.telemetria",
            Policy(CatalogTargets.DiagnosticsKey, "LimitDiagnosticLogCollection", 1),
            Policy(CatalogTargets.DiagnosticsKey, "LimitDumpCollection", 1)),
            p => p.WindowsBuild >= 22000 ? null : "Requer Windows 11.");
        yield return Service("1.6", "IntelTelemetryAgent", ServiceStartTypeAccessor.Disabled, true,
            precondition: p => p.IntelAgentVerified ? null : "Agente de telemetria Intel não confirmado.");
        yield return Service("1.6", "AUEPLauncher", ServiceStartTypeAccessor.Disabled, true,
            precondition: p => p.AmdSurveyVerified ? null : "Programa de experiência AMD não identificado.");
        var edge = Policy(CatalogTargets.EdgePolicy, "StartupBoostEnabled", 0);
        yield return new TweakItem
        {
            Id = "edge-boost", Title = "Pré-inicialização do Edge", ActionId = "1.6.edge", Targets = [edge.Target],
            Precondition = p => p.EdgeInstalled ? null : "Edge não encontrado.",
            Desired = c => c.Accessor.Read(edge.Target) is { Exists: true, Data: not "0" }
                ? TweakDesired.Skip("Política existente do Edge preservada.") : TweakDesired.Set(edge)
        };
        yield return Service("1.6", "CoworkVMService", ServiceStartTypeAccessor.Demand, true,
            precondition: p => p.CoworkVerified ? null : "Serviço do Claude Cowork não confirmado.");
        var apple = Dword(Hkcu + CatalogTargets.StoreState + CatalogTargets.AppleTask, "State", 1);
        yield return new TweakItem
        {
            Id = "apple-devices", Title = "Inicialização do Apple Devices", ActionId = "1.6.apple",
            Targets = new[] { apple.Target },
            Precondition = p => p.AppleTaskVerified ? null : "Tarefa do Apple Devices não confirmada.",
            Desired = context => context.Accessor.Read(apple.Target) is { Exists: true, Data: "2" }
                ? TweakDesired.Set(apple) : TweakDesired.Skip("Inicialização inativa ou gerenciada pelo Windows.")
        };
        yield return Service("1.6", "DiagTrack", ServiceStartTypeAccessor.Demand, keepDisabled: true);
        yield return Service("1.6", "dmwappushservice", ServiceStartTypeAccessor.Demand, keepDisabled: true);
    }

    /// <summary>Tipo de início de um serviço. Só os que existirem; "para manual" nunca reativa um serviço desativado.</summary>
    private static TweakItem Service(string stepId, string name, string start, bool keepDisabled, string? actionId = null,
        Func<MachineProfile, string?>? precondition = null)
    {
        var target = ServiceStartTypeAccessor.TargetFor(name);
        return new TweakItem
        {
            Id = "servico-" + name.ToLowerInvariant(), Title = "Serviço " + name, ActionId = actionId ?? stepId + ".servicos",
            Targets = new[] { target },
            Precondition = precondition ?? (_ => null),
            Desired = context =>
            {
                var current = context.Accessor.Read(target);
                if (!current.Exists) return TweakDesired.Skip("O serviço não existe neste PC.");
                if (keepDisabled && current.Data == ServiceStartTypeAccessor.Disabled) return TweakDesired.Set(new AppliedValue(target, current));
                return TweakDesired.Set(new AppliedValue(target, ChangeValue.Of(start, ChangeDataKinds.ServiceStart)));
            },
        };
    }

    private static IEnumerable<TweakItem> Notifications()
    {
        yield return TweakItem.Set("toasts", "Notificações do Windows", "1.7.toasts",
            Dword(Hkcu + @"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0));
        yield return TweakItem.Set("seguranca-windows", "Avisos da Segurança do Windows", "1.7.seguranca-windows",
            Policy(Hklm + @"SOFTWARE\Policies\Microsoft\Windows Defender Security Center\Notifications", "DisableEnhancedNotifications", 1));
        // Os avisos do firewall ficam ligados: sem eles, um programa novo que recebe conexões (hospedar partida,
        // servidor LAN, Parsec, Remote Play) seria bloqueado em silêncio, sem o pedido de "Permitir" (auditoria I5).
    }

    /// <summary>Só vídeo integrado: o item fica de fora (versão leve).</summary>
    private static string? IntegratedSkip(MachineProfile profile) => profile.IntegratedGraphicsOnly ? IntegratedGraphics.SkipReason : null;

    private static TweakItem WithPrecondition(TweakItem item, Func<MachineProfile, string?> precondition) => new()
    {
        Id = item.Id, Title = item.Title, ActionId = item.ActionId, Targets = item.Targets, Desired = item.Desired, Action = item.Action,
        Precondition = profile => precondition(profile) ?? item.Precondition(profile),
    };

    /// <summary>GUID do plano que o app ativa neste PC: Desempenho máximo em desktop, Alto desempenho em notebook.</summary>
    /// <summary>Desktop com placa dedicada: Desempenho máximo. Notebook ou só vídeo integrado: Alto desempenho (mais leve no calor).</summary>
    private static bool UsesUltimate(MachineProfile profile) => profile.IsDesktop && !profile.IntegratedGraphicsOnly;

    private static string TargetPowerScheme(MachineProfile profile) =>
        UsesUltimate(profile) ? CatalogTargets.UltimatePerformanceScheme : CatalogTargets.HighPerformanceScheme;

    private static IReadOnlyList<string> PowerSchemes(MachineProfile profile) =>
        new[] { profile.ActivePowerScheme, TargetPowerScheme(profile) }
            .Where(scheme => !string.IsNullOrWhiteSpace(scheme)).Select(scheme => scheme!.ToLowerInvariant()).Distinct().ToArray();

    /// <summary>Configuração AC (na tomada) do plano ativo no momento da execução. A bateria (DC) nunca é tocada.</summary>
    private static TweakItem PowerAc(MachineProfile profile, string id, string title, string actionId, string setting, uint value,
        Func<MachineProfile, string?>? precondition = null)
    {
        var (subgroup, guid) = CatalogTargets.PowerSettings[setting];
        var schemes = PowerSchemes(profile);
        ChangeTarget For(string scheme) => new(ChangeKind.PowerSetting, CatalogTargets.PowerSettingLocation(scheme, subgroup, guid), "AC");
        return new TweakItem
        {
            Id = id, Title = title, ActionId = actionId,
            Targets = schemes.Select(For).ToArray(),
            Precondition = precondition ?? (_ => null),
            Desired = context =>
            {
                var active = context.Accessor.Read(WindowsTweaks.ActivePowerSchemeTarget).Data?.ToLowerInvariant();
                if (active is null || !schemes.Contains(active))
                    return TweakDesired.Skip("O plano de energia ativo não é um dos planos lidos no início; nada foi alterado.");
                return TweakDesired.Set(new AppliedValue(For(active), ChangeValue.Of(value.ToString())));
            },
        };
    }

    private static IEnumerable<TweakItem> Power(MachineProfile profile)
    {
        var hibernate = new ChangeTarget(ChangeKind.PowerSetting, CatalogTargets.HibernateLocation);
        // Em notebook a hibernação é a saída de bateria crítica: fica como está (bateria intocada).
        yield return new TweakItem
        {
            Id = "hibernacao", Title = "Hibernação", ActionId = "1.8.hibernacao", Targets = new[] { hibernate },
            Precondition = DesktopOnly,
            Desired = _ => TweakDesired.Set(new AppliedValue(hibernate, ChangeValue.Of("off"))),
        };
        var plan = WindowsTweaks.ActivePowerSchemeTarget;
        var targetGuid = TargetPowerScheme(profile);
        var targetExists = UsesUltimate(profile) ? profile.UltimatePerformanceSchemeExists : profile.HighPerformanceSchemeExists;
        var title = UsesUltimate(profile) ? "Plano Desempenho máximo" : "Plano Alto desempenho";
        var targetValue = ChangeValue.Of(targetGuid, ChangeDataKinds.PowerScheme);
        yield return new TweakItem
        {
            // Desktop recebe Desempenho máximo; notebook recebe Alto desempenho (pedido do dono, 23 Nov 2026).
            Id = "plano-desempenho", Title = title, ActionId = "1.8.plano", Targets = new[] { plan },
            Desired = context =>
            {
                if (context.Accessor.Read(plan).SameAs(targetValue) || targetExists)
                    return TweakDesired.Set(new AppliedValue(plan, targetValue));
                // Plano oculto ou ausente: duplicar o modelo padrão o recria com o mesmo GUID (fica no PC).
                if (!context.System.CreatePowerScheme(targetGuid))
                    return TweakDesired.Skip("O Windows não criou o plano de energia; o plano atual foi mantido.");
                context.RecordNonRestorable("plano-desempenho-criado", title,
                    "Plano recriado a partir do modelo do Windows; ao restaurar, o plano anterior volta a ser o ativo e este continua na lista.");
                return TweakDesired.Set(new AppliedValue(plan, targetValue));
            },
        };
        yield return PowerAc(profile, "tela-nunca", "Tela na tomada: nunca desligar", "1.8.tela", "tela", 0, DesktopOnly);
        yield return PowerAc(profile, "suspensao-nunca", "Suspensão na tomada: nunca", "1.8.suspensao", "suspensao", 0, DesktopOnly);
    }

    private static IEnumerable<TweakItem> Pagefile(MachineProfile profile)
    {
        yield return new TweakItem
        {
            Id = "ntfs-trim", Title = "TRIM do NTFS", ActionId = "1.9.trim", Targets = new[] { TrimAccessor.Target },
            Precondition = p => p.HasSsd ? null : "SSD não confirmado.",
            Desired = _ => TweakDesired.Set(new AppliedValue(TrimAccessor.Target, TrimAccessor.Enabled))
        };
        var target = PagefileAccessor.Target;
        yield return new TweakItem
        {
            Id = "pagefile", Title = "Arquivo de paginação", ActionId = "1.9.pagefile", Targets = new[] { target },
            Desired = context =>
            {
                var current = PagefileValue.Parse(context.Accessor.Read(target).Data);
                var (desired, skip) = PagefilePlanner.Plan(current, context.Profile);
                return skip is not null ? TweakDesired.Skip(skip) : TweakDesired.Set(new AppliedValue(target, desired!.ToChangeValue()));
            },
        };
    }

    private static IEnumerable<TweakItem> Dns(MachineProfile profile, AppSettings settings)
    {
        var adapters = profile.DnsAdapters.ToArray();
        var chosen = settings.DnsProvider;
        yield return new TweakItem
        {
            Id = "dns", Title = NexDnsOptimizationEngine.IsProvider(chosen) ? "DNS escolhido (IPv4)" : "DNS mais rápido (IPv4)", ActionId = "dns",
            Targets = adapters.Select(DnsStateAccessor.TargetFor).ToArray(),
            Precondition = _ => adapters.Length == 0 ? "Nenhum adaptador de rede ativo com gateway IPv4." : null,
            Desired = context =>
            {
                var best = NexDnsOptimizationEngine.ChooseProvider(chosen,
                    () => context.System.MeasureDnsLatency(NexDnsOptimizationEngine.ProviderIds));
                if (best is null || NexDnsOptimizationEngine.GetProviderAddresses(best) is not { } servers)
                    return TweakDesired.Skip("Nenhum provedor DNS respondeu; o DNS ficou como estava.");
                return TweakDesired.Set(adapters.Select(adapter =>
                    new AppliedValue(DnsStateAccessor.TargetFor(adapter), DnsStateAccessor.ValueOf(servers))));
            },
        };
        yield return new TweakItem
        {
            Id = "cache-dns", Title = "Cache DNS", ActionId = "1.10.cache-dns",
            Action = (context, item) => new[]
            {
                context.System.FlushDnsCache()
                    ? Result(context, "1.10", item, ItemOutcomeKind.Applied, "Cache DNS limpo.")
                    : Result(context, "1.10", item, ItemOutcomeKind.Failed, "O Windows não confirmou a limpeza do cache DNS."),
            },
        };
    }

    /// <summary>
    /// "Sem atualização automática até religar" (decisão do dono) sem quebrar Microsoft Store, app Xbox, Game Pass,
    /// .NET 3.5 pelo DISM e as definições do Defender: o serviço wuauserv fica (ou volta a ser) Manual e o bloqueio é só
    /// pelas políticas documentadas NoAutoUpdate=1 e AUOptions=1. UsoSvc e WaaSMedicSvc não são mexidos (desativá-los
    /// não é documentado e o WaaSMedicSvc é protegido); DoNotConnectToWindowsUpdateInternetLocations só vale com WSUS e
    /// SetDisableUXWUAccess esconderia o botão de atualizar à mão (auditoria I2).
    /// </summary>
    private static IEnumerable<TweakItem> WindowsUpdate()
    {
        yield return Service("1.11", "wuauserv", ServiceStartTypeAccessor.Demand, keepDisabled: false, WindowsUpdateActionId);
        const string updates = Hklm + @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        yield return TweakItem.Set("politicas", "Políticas do Windows Update", WindowsUpdateActionId,
            Policy(updates + @"\AU", "NoAutoUpdate", 1),
            Policy(updates + @"\AU", "AUOptions", 1));
    }

    private static IEnumerable<TweakItem> Integrity()
    {
        yield return new TweakItem
        {
            Id = "sfc", Title = "Verificação de integridade", ActionId = "1.12.sfc",
            Action = (context, item) =>
            {
                var result = context.System.RunIntegrityScan();
                var note = context.RecordNonRestorable("verificacao-integridade-" + Stamp(context), "Verificação de integridade (sfc)",
                    $"sfc /scannow terminou com código {result.ExitCode}. Reparos de arquivos do sistema não têm volta pelo aplicativo.");
                return new[]
                {
                    result.ExitCode == 0
                        ? Result(context, "1.12", item, ItemOutcomeKind.Applied, "Verificação concluída." + note)
                        : Result(context, "1.12", item, ItemOutcomeKind.Failed, $"O sfc terminou com código {result.ExitCode}." + note),
                };
            },
        };
    }

    // ------------------------------------------------------------------ botão 2

    public static IReadOnlyList<TweakStep> Finish(MachineProfile profile) => new[]
    {
        Step("2.1", 0, TimeSpan.FromSeconds(4), Games(), finish: true),
        Step("2.2", 1, TimeSpan.FromSeconds(3), Priority(), finish: true),
        Step("2.3", 2, TimeSpan.FromSeconds(3), InstalledGames(profile), finish: true),
        Step("2.4", 3, TimeSpan.FromSeconds(4), Video(profile), finish: true),
        Step("2.5", 4, TimeSpan.FromSeconds(5), FinePower(profile), finish: true),
        Step("2.6", 5, TimeSpan.FromSeconds(4), Network(profile), finish: true),
        Step("2.7", 6, TimeSpan.FromSeconds(6), Services(), finish: true),
        Step("2.8", 7, TimeSpan.FromSeconds(4), Boot(), finish: true),
        Step("2.9", 8, TimeSpan.FromSeconds(20), EventLogStep(), finish: true),
        Step("2.10", 9, TimeSpan.FromSeconds(6), Conference(), finish: true),
    };

    /// <summary>Joga VALORANT: a Integridade de Memória fica ligada (o Vanguard barra a conta sem ela: "VAN: Restriction").</summary>
    private static string? ValorantKeepsHvci(MachineProfile p) => p.Valorant is { KeepsMemoryIntegrity: true } v
        ? "Você joga VALORANT (" + v.Describe() + "). A Integridade de Memória fica ligada: o VALORANT exige (VAN: Restriction)."
        : null;

    private static IEnumerable<TweakItem> Games()
    {
        var steam = Dword(Hkcu + @"Software\Valve\Steam", "GPUAccelWebViewsV3", 0);
        yield return new TweakItem
        {
            Id = "steam-web", Title = "Steam · desativar aceleração web na próxima abertura", ActionId = "2.1.steam",
            Targets = new[] { steam.Target }, Precondition = p => p.SteamInstalled ? null : "Steam não encontrada.",
            Desired = _ => TweakDesired.Set(steam)
        };
        // Botão 2 (dono, 15 Dez 2026): quem joga VALORANT e ficou com a HVCI desligada (otimização antiga) ganha ela de volta.
        // Vale depois de reiniciar; o Desfazer devolve o valor de antes.
        var hvciOn = Dword(Hklm + @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 1);
        yield return new TweakItem
        {
            Id = "valorant-hvci", Title = "Integridade de Memória ligada para o VALORANT", ActionId = "2.1.valorant-hvci", Targets = new[] { hvciOn.Target },
            Precondition = profile => profile.Valorant is { KeepsMemoryIntegrity: true } ? null : "Sem VALORANT nos últimos 7 dias; nada a mudar.",
            Desired = context =>
            {
                var current = context.Accessor.Read(hvciOn.Target);
                // Só religa quem está desligado por valor 0. Sem o valor (padrão do Windows) não é tocado.
                return current.Exists && current.Data == "0" ? TweakDesired.Set(hvciOn) : TweakDesired.Skip("A Integridade de Memória não está desligada.");
            },
        };
        yield return TweakItem.Set("modo-de-jogo", "Modo de Jogo", "2.1.modo-de-jogo",
            Dword(GameBar, "AutoGameModeEnabled", 1), Dword(GameBar, "AllowAutoGameMode", 1));
        yield return TweakItem.Set("game-dvr", "Game DVR desligado", "2.1.game-dvr",
            Dword(GameConfigStore, "GameDVR_Enabled", 0),
            Dword(GameDvr, "AppCaptureEnabled", 0),
            Dword(GameDvr, "HistoricalCaptureEnabled", 0),
            Policy(Hklm + @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0),
            Dword(GameBar, "ShowStartupPanel", 0));
        // Barra de jogo desligada de vez (pedido do dono): o botão Xbox do controle e o Win+G não abrem mais o overlay.
        // Não mexe no driver do controle (XboxGipSvc) nem no Game Pass; o controle segue funcionando como gamepad.
        yield return TweakItem.Set("barra-de-jogo", "Barra de jogo desligada", "2.1.barra-de-jogo",
            Dword(GameBar, "UseNexusForGameBarEnabled", 0));
        yield return TweakItem.Set("tela-cheia", "Otimizações de tela cheia", "2.1.tela-cheia",
            Dword(GameConfigStore, "GameDVR_FSEBehaviorMode", 2), Dword(GameConfigStore, "GameDVR_HonorUserFSEBehaviorMode", 1));
        var hags = Dword(GraphicsDrivers, "HwSchMode", 2);
        yield return new TweakItem
        {
            Id = "hags", Title = "Agendamento de GPU por hardware", ActionId = "2.1.hags", Targets = new[] { hags.Target },
            Precondition = profile => profile.WindowsBuild < 19041 || !profile.HagsSupported
                ? "A placa de vídeo ou o driver não oferecem o agendamento por hardware." : null,
            Desired = _ => TweakDesired.Set(hags),
        };
        var windowed = new ChangeTarget(ChangeKind.RegistryValue, DirectXPreferences, "DirectXUserGlobalSettings");
        yield return new TweakItem
        {
            Id = "jogos-em-janela", Title = "Otimização de jogos em janela", ActionId = "2.1.jogos-em-janela", Targets = new[] { windowed },
            Precondition = profile => profile.WindowsBuild < 22000 ? "Recurso do Windows 11." : null,
            Desired = context =>
            {
                var current = context.Accessor.Read(windowed);
                return TweakDesired.Set(new AppliedValue(windowed,
                    ChangeValue.Of(MergeDirectXSettings(current.Exists ? current.Data : null, "SwapEffectUpgradeEnable", "1"), ChangeDataKinds.String)));
            },
        };
        yield return TweakItem.Set("aceleracao-mouse", "Aceleração do mouse desligada", "2.1.aceleracao-mouse",
            Text(Hkcu + @"Control Panel\Mouse", "MouseSpeed", "0"),
            Text(Hkcu + @"Control Panel\Mouse", "MouseThreshold1", "0"),
            Text(Hkcu + @"Control Panel\Mouse", "MouseThreshold2", "0"));
        // Teclas de aderência/filtro/alternância: desliga só o ATALHO que abre a caixa no meio do jogo (apertar Shift 5x
        // etc.). O recurso continua disponível nas Configurações; o valor original volta no Desfazer.
        yield return TweakItem.Set("teclas-acessibilidade", "Teclas de aderência, filtro e alternância", "2.1.teclas",
            Text(Hkcu + @"Control Panel\Accessibility\StickyKeys", "Flags", "506"),
            Text(Hkcu + @"Control Panel\Accessibility\Keyboard Response", "Flags", "122"),
            Text(Hkcu + @"Control Panel\Accessibility\ToggleKeys", "Flags", "58"));
    }

    /// <summary>"Chave=Valor;..." preservando as outras opções do usuário; a ordem existente é mantida.</summary>
    public static string MergeDirectXSettings(string? existing, string key, string value)
    {
        var parts = new List<(string Key, string Value)>();
        foreach (var part in (existing ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2) parts.Add((pair[0].Trim(), pair[1].Trim()));
        }
        var index = parts.FindIndex(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) parts[index] = (parts[index].Key, value);
        else parts.Add((key, value));
        return string.Concat(parts.Select(pair => pair.Key + "=" + pair.Value + ";"));
    }

    private static IEnumerable<TweakItem> Priority()
    {
        yield return TweakItem.Set("mmcss-jogos", "Prioridade de jogos (MMCSS)", "2.2.mmcss",
            Dword(SystemProfile + @"\Tasks\Games", "GPU Priority", 8),
            Dword(SystemProfile + @"\Tasks\Games", "Priority", 6),
            Text(SystemProfile + @"\Tasks\Games", "Scheduling Category", "High"),
            Text(SystemProfile + @"\Tasks\Games", "SFIO Priority", "High"));
        yield return TweakItem.Set("responsividade", "Responsividade do sistema", "2.2.responsividade",
            Dword(SystemProfile, "SystemResponsiveness", 10),
            Dword(SystemProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF)));
        // MMCSS para de "dormir" entre os ciclos: melhora a thread de áudio e a resposta de input.
        yield return WithPrecondition(TweakItem.Set("mmcss-nolazy", "MMCSS sem soneca", "2.2.nolazy", Dword(SystemProfile, "NoLazyMode", 1)),
            IntegratedSkip);
        yield return TweakItem.Set("separacao", "Separação de prioridade", "2.2.separacao",
            Dword(Hklm + @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38));
    }

    /// <summary>Executáveis de jogo que podem receber prioridade alta (sem Riot, anti-cheat, Java ou nomes genéricos).</summary>
    public static IReadOnlyList<string> PriorityGames(IEnumerable<string> executables) =>
        executables.Select(exe => Path.GetFileName(exe ?? "")).Where(IsSafeExecutableName)
            .Where(exe => !TweakSafety.ExcludedFromPriority(exe))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(exe => exe, StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool IsSafeExecutableName(string name) =>
        name.Length is > 4 and <= 200 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '_' or '.' or '-');

    private static IEnumerable<TweakItem> InstalledGames(MachineProfile profile)
    {
        var games = PriorityGames(profile.GameExecutables);
        var excluded = profile.GameExecutables.Select(exe => Path.GetFileName(exe ?? ""))
            .Where(exe => exe.Length > 0 && !games.Contains(exe, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (games.Count == 0 && excluded.Length == 0)
            yield return new TweakItem
            {
                Id = "nenhum-jogo", Title = "Prioridade dos jogos", ActionId = "2.3.prioridade",
                Precondition = _ => "Nenhum jogo instalado foi encontrado.",
            };
        foreach (var exe in games)
            yield return new TweakItem
            {
                Id = "prioridade-" + exe.ToLowerInvariant(), Title = "Prioridade alta · " + exe, ActionId = "2.3.prioridade",
                Targets = new[] { CatalogTargets.IfeoCpuPriority(exe) },
                Precondition = p => IntegratedSkip(p) ?? (GamePriority.Preserve(p.RamBytes, p.LogicalProcessors)
                    ? "Sem aumento de prioridade neste PC." : null),
                Desired = _ => TweakDesired.Set(new AppliedValue(CatalogTargets.IfeoCpuPriority(exe), ChangeValue.Of("3", ChangeDataKinds.DWord))),
            };
        foreach (var exe in excluded)
            yield return new TweakItem
            {
                Id = "prioridade-" + exe.ToLowerInvariant(), Title = "Prioridade alta · " + exe, ActionId = "2.3.prioridade",
                Precondition = _ => "Cliente da Riot, anti-cheat, Java ou nome genérico: prioridade nunca é forçada.",
            };
        // "Otimizações para jogos em janela" por jogo (Configurações > Gráficos): uma entrada do jogo com o recurso
        // desligado vence a opção global da 2.1. Liga em cada .exe do pacote, mantendo a preferência de GPU que já estiver lá.
        foreach (var path in profile.GamePaths.Where(path => PriorityGames(new[] { path }).Count > 0))
        {
            var target = new ChangeTarget(ChangeKind.RegistryValue, DirectXPreferences, path);
            yield return new TweakItem
            {
                Id = "janela-" + path.ToLowerInvariant(), Title = "Jogos em janela · " + Path.GetFileName(path), ActionId = "2.3.jogos-em-janela",
                Targets = new[] { target },
                Precondition = p => p.WindowsBuild < 22000 ? "Recurso do Windows 11." : null,
                Desired = context =>
                {
                    var current = context.Accessor.Read(target);
                    return TweakDesired.Set(new AppliedValue(target,
                        ChangeValue.Of(MergeDirectXSettings(current.Exists ? current.Data : null, "SwapEffectUpgradeEnable", "1"), ChangeDataKinds.String)));
                },
            };
        }
    }

    private static IEnumerable<TweakItem> Video(MachineProfile profile)
    {
        // Padrão do Windows: 2 s. Até 5 s dá folga para engasgos longos (compilação de shader) sem reiniciar o driver,
        // e uma GPU travada de verdade congela a tela no máximo 5 s, não 10 (auditoria, Menor).
        yield return TweakItem.Set("tdr", "Tempo de recuperação da GPU", "2.4.tdr",
            Dword(GraphicsDrivers, "TdrDelay", 5), Dword(GraphicsDrivers, "TdrDdiDelay", 5));
        yield return Service("2.4", "NvTelemetryContainer", ServiceStartTypeAccessor.Demand, keepDisabled: true, "2.4.nvidia",
            p => p.HasGpu("NVIDIA") ? null : "Sem placa NVIDIA.");
        var ulps = profile.AmdDisplayIndexes.Select(index =>
            Dword(CatalogTargets.DisplayClass + @"\" + index, "EnableUlps", 0)).ToArray();
        // ULPS só desliga placas AMD secundárias (CrossFire). Em notebook a GPU dedicada deixaria de dormir (bateria e
        // calor), e com uma placa só não tem efeito (auditoria I7).
        yield return new TweakItem
        {
            Id = "amd-ulps", Title = "AMD: economia ULPS desligada", ActionId = "2.4.amd",
            Targets = ulps.Select(value => value.Target).ToArray(),
            Precondition = p => DesktopOnly(p) ?? (!p.HasGpu("AMD") ? "Sem placa AMD."
                : ulps.Length < 2 ? "Só tem efeito com duas ou mais placas AMD." : null),
            Desired = _ => TweakDesired.Set(ulps),
        };
    }

    private static IEnumerable<TweakItem> FinePower(MachineProfile profile)
    {
        // "Pacote de desempenho" também no notebook (pedido do dono, 23 Nov 2026): notebook gamer precisa de FPS mesmo
        // esquentando. Entram aqui limitação de energia, PCIe (só na tomada), placa de rede e tick dinâmico (2.8).
        // Ficam só no desktop os que não dão FPS e são a segurança/bateria do note: hibernação, tela/suspensão e ULPS.
        yield return PowerAc(profile, "usb-seletiva", "Suspensão seletiva de USB (tomada)", "2.5.usb", "usb-seletiva", 0);
        yield return new TweakItem
        {
            Id = "limitacao-energia", Title = "Limitação de energia", ActionId = "2.5.limitacao",
            Targets = new[] { Dword(Hklm + @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1).Target },
            Desired = _ => TweakDesired.Set(Dword(Hklm + @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1)),
        };
        yield return PowerAc(profile, "pcie-aspm", "Economia de energia PCIe", "2.5.pcie", "pcie-aspm", 0);
        // Processador (pacote de desempenho, só na tomada): núcleos sempre acordados, boost agressivo e preferência
        // de energia no desempenho. DC (bateria) nunca é tocado.
        yield return PowerAc(profile, "core-parking", "Núcleos sempre acordados (Core Parking)", "2.5.core-parking", "core-parking-min", 100,
            p => p.ParksCoresForCache
                ? "Ryzen X3D com dois CCDs: o driver da AMD usa o estacionamento de núcleos para levar o jogo aos núcleos com cache extra. Fica como está."
                : null);
        yield return PowerAc(profile, "boost-agressivo", "Boost do processador: agressivo", "2.5.boost", "boost-mode", 2);
        yield return PowerAc(profile, "epp-desempenho", "Energia do processador: desempenho", "2.5.epp", "epp", 0);
        // 24 = o Windows não desliga a placa para economizar energia (os demais bits ficam como o driver espera).
        // Placa com Wake-on-LAN ligado fica como está: o valor 24 tira a permissão de acordar o PC pela rede.
        var nics = profile.PhysicalNetworkIndexes
            .Where(index => !profile.WakeOnLanNetworkIndexes.Contains(index, StringComparer.OrdinalIgnoreCase))
            .Select(index => Dword(CatalogTargets.NetworkClass + @"\" + index, "PnPCapabilities", 24)).ToArray();
        yield return new TweakItem
        {
            Id = "placa-de-rede", Title = "Economia de energia da placa de rede", ActionId = "2.5.placa-de-rede",
            Targets = nics.Select(value => value.Target).ToArray(),
            Precondition = p => nics.Length > 0 ? null
                : p.PhysicalNetworkIndexes.Count > 0 ? "A placa de rede usa Wake-on-LAN; a economia de energia dela fica como está."
                : "Nenhuma placa de rede física encontrada.",
            Desired = _ => TweakDesired.Set(nics),
        };
    }

    private static IEnumerable<TweakItem> Network(MachineProfile profile)
    {
        foreach (var guid in profile.ActiveInterfaceGuids)
        {
            var location = CatalogTargets.TcpipInterfaces + @"\" + guid;
            yield return TweakItem.Set("interface-" + guid.Trim('{', '}').ToLowerInvariant(), "TCP da interface " + guid, "2.6.interface",
                Dword(location, "TcpAckFrequency", 1));
        }
        if (profile.ActiveInterfaceGuids.Count == 0)
            yield return new TweakItem
            {
                Id = "interfaces", Title = "TCP por interface", ActionId = "2.6.interface",
                Precondition = _ => "Nenhuma interface de rede ativa.",
            };
        // TCPNoDelay e TcpDelAckTicks não são lidos desde o Vista; MaxUserPort foi trocado pelo "netsh int ipv4 set
        // dynamicport". DefaultTTL=64 e TcpTimedWaitDelay=30 também saíram (3 Dez 2026, revisão do que o app promete):
        // TTL não muda latência e TIME_WAIT só pesa em servidor com milhares de conexões; eram placebo para jogo.
        // Os três continuam em CatalogTargets ("rede"), para o Desfazer de quem já tinha aplicado.
    }

    public static IReadOnlyList<string> ManualServices { get; } = new[]
    {
        "MapsBroker", "WMPNetworkSvc", "Fax", "RetailDemo", "PhoneSvc", "WalletService",
        "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc",
    };

    private static IEnumerable<TweakItem> Services() =>
        ManualServices.Select(service => Service("2.7", service, ServiceStartTypeAccessor.Demand, keepDisabled: true));

    private static IEnumerable<TweakItem> Boot()
    {
        // Com BitLocker, mexer no BCD pode pedir a chave de recuperação no próximo boot: só sem BitLocker confirmado.
        string? BitLocker(MachineProfile p) => p.BitLockerOn != false
            ? "BitLocker ligado ou não confirmado: o BCD não é alterado." : null;
        var platformClock = BootSettingAccessor.TargetFor("useplatformclock");
        yield return new TweakItem
        {
            Id = "useplatformclock", Title = "Relógio da plataforma", ActionId = "2.8.boot", Targets = new[] { platformClock },
            Precondition = BitLocker,
            Desired = context =>
            {
                var current = context.Accessor.Read(platformClock);
                return current.Exists && current.Data == "Yes"
                    ? TweakDesired.Set(new AppliedValue(platformClock, ChangeValue.Missing))
                    : TweakDesired.Set(new AppliedValue(platformClock, current));
            },
        };
        var dynamicTick = BootSettingAccessor.TargetFor("disabledynamictick");
        yield return new TweakItem
        {
            Id = "disabledynamictick", Title = "Tick dinâmico desligado", ActionId = "2.8.boot", Targets = new[] { dynamicTick },
            // Também no notebook (pacote de desempenho, pedido do dono 23 Nov 2026); BitLocker barra, e vídeo integrado
            // fica de fora (14 Dez: CPU alta e engasgo do mouse num 5600GT).
            Precondition = p => BitLocker(p) ?? IntegratedSkip(p),
            Desired = _ => TweakDesired.Set(new AppliedValue(dynamicTick, ChangeValue.Of("Yes"))),
        };
        // Faz o pedido de resolução fina de timer (o app segura 0,5 ms) valer para o SISTEMA TODO, não só enquanto o
        // app está em foco — do Windows 10 2004 em diante, sem esta chave o pedido de um processo em segundo plano é
        // ignorado. Chave do kernel (DWORD), reversível pela leitura inicial; vale após reinício (o 2º do fluxo).
        yield return WithPrecondition(TweakItem.Set("timer-global", "Resolução de timer global", "2.8.timer-global",
            Dword(SessionManagerKernel, "GlobalTimerResolutionRequests", 1)), IntegratedSkip);
    }

    private static IEnumerable<TweakItem> EventLogStep()
    {
        yield return new TweakItem
        {
            Id = "logs", Title = "Logs de eventos", ActionId = "2.9.logs",
            Action = ExportAndClearLogs,
        };
    }

    /// <summary>
    /// Cada log é exportado para a pasta só de administradores e só então limpo. Log cuja cópia falhar fica como está;
    /// se a cópia passaria de 300 MB, nada é exportado nem limpo. O diário guarda a lista dos arquivos exportados.
    /// </summary>
    private static IEnumerable<ItemOutcome> ExportAndClearLogs(TweakContext context, TweakItem item)
    {
        ItemOutcome For(string log, ItemOutcomeKind kind, string detail) =>
            new("2.9", "log-" + log.ToLowerInvariant(), "Log de eventos · " + log, kind, detail);

        var sizes = EventLogs.ToDictionary(log => log, log => context.System.EventLogBytes(log));
        var total = sizes.Values.Sum(size => size ?? 0);
        if (total > EventLogExportCapBytes)
            return EventLogs.Select(log => For(log, ItemOutcomeKind.Skipped,
                $"As cópias passariam de 300 MB ({Megabytes(total)}); nenhum log foi exportado nem limpo.")).ToArray();

        string folder;
        try { folder = context.System.PrepareLogFolder(context.Clock()); }
        catch (Exception ex)
        {
            return EventLogs.Select(log => For(log, ItemOutcomeKind.Skipped, "Pasta das cópias indisponível; nada foi limpo. " + ex.Message)).ToArray();
        }

        var outcomes = new List<ItemOutcome>();
        var exported = new List<string>();
        long copied = 0;
        foreach (var log in EventLogs)
        {
            if (sizes[log] is null)
            {
                outcomes.Add(For(log, ItemOutcomeKind.Skipped, "Tamanho do log desconhecido; não foi exportado nem limpo."));
                continue;
            }
            var destination = Path.Combine(folder, log + ".evtx");
            long? bytes;
            try { bytes = context.System.ExportEventLog(log, destination); }
            catch (Exception ex) { bytes = null; outcomes.Add(For(log, ItemOutcomeKind.Skipped, "A cópia falhou; o log não foi limpo. " + ex.Message)); continue; }
            if (bytes is null or <= 0)
            {
                outcomes.Add(For(log, ItemOutcomeKind.Skipped, "A cópia falhou; o log não foi limpo."));
                continue;
            }
            copied += bytes.Value;
            exported.Add(destination);
            if (copied > EventLogExportCapBytes)
            {
                outcomes.Add(For(log, ItemOutcomeKind.Skipped, "As cópias passaram de 300 MB; o log foi copiado mas não foi limpo."));
                continue;
            }
            bool cleared;
            try { cleared = context.System.ClearEventLog(log); }
            catch (Exception) { cleared = false; }
            outcomes.Add(cleared
                ? For(log, ItemOutcomeKind.Applied, "Copiado para " + destination + " e limpo.")
                : For(log, ItemOutcomeKind.Failed, "Copiado para " + destination + ", mas o Windows não limpou o log."));
        }
        if (exported.Count > 0)
        {
            var note = context.RecordNonRestorable("logs-de-eventos-" + Stamp(context), "Logs de eventos",
                "Cópias guardadas (só administradores): " + string.Join("; ", exported) + ". Logs limpos não voltam; as cópias podem ser abertas no Visualizador de Eventos.");
            if (note is not null) outcomes = outcomes.Select(outcome => outcome with { Detail = outcome.Detail + note }).ToList();
        }
        return outcomes;
    }

    private static IEnumerable<TweakItem> Conference()
    {
        yield return new TweakItem
        {
            Id = "conferencia", Title = "Conferência", ActionId = "2.10.conferencia",
            Action = (context, item) =>
            {
                var checkedCount = 0;
                var diverged = new List<string>();
                var targets = context.PreviousValues.Select(value => (Title: "Preparação", Value: value))
                    .Concat(context.Outcomes.Where(o => o.Kind == ItemOutcomeKind.Applied)
                        .SelectMany(o => o.AppliedValues.Select(value => (o.Title, Value: value))))
                    .GroupBy(pair => pair.Value.Target.Key).Select(group => group.Last());
                foreach (var outcome in targets)
                {
                    var value = outcome.Value;
                    checkedCount++;
                    try
                    {
                        if (!context.Accessor.Read(value.Target).SameAs(value.Value)) diverged.Add(outcome.Title + " — " + value.Target.Describe());
                    }
                    catch (Exception ex) { diverged.Add(outcome.Title + " — " + value.Target.Describe() + " (" + ex.Message + ")"); }
                }
                return new[]
                {
                    diverged.Count == 0
                        ? Result(context, "2.10", item, ItemOutcomeKind.Applied, $"{checkedCount} valor(es) relidos e conferidos.")
                        : Result(context, "2.10", item, ItemOutcomeKind.Failed, "Mudaram depois de aplicados: " + string.Join("; ", diverged)),
                };
            },
        };
    }

    // ------------------------------------------------------------------ apoio

    private static ItemOutcome Result(TweakContext context, string stepId, TweakItem item, ItemOutcomeKind kind, string detail) =>
        new(stepId, item.Id, item.Title, kind, detail);

    private static string Stamp(TweakContext context) => context.Clock().UtcDateTime.ToString("yyyyMMddHHmmss");

    private static string Megabytes(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";

    /// <summary>Alvos que dependem do PC, no formato da leitura inicial (inclui a prioridade dos jogos).</summary>
    public static IReadOnlyList<PlannedChange> MachineTargets(MachineProfile profile) =>
        CatalogTargets.ForMachine(profile.ActiveInterfaceGuids, profile.DnsAdapters, profile.AmdDisplayIndexes, profile.PhysicalNetworkIndexes)
            .Concat(CatalogTargets.ForGames(PriorityGames(profile.GameExecutables))).ToArray();

    /// <summary>
    /// Tudo que a leitura inicial guarda: os ajustes com botão, o catálogo fixo, os alvos do PC e qualquer alvo
    /// declarado pelas etapas dos dois botões (um item novo entra aqui sozinho).
    /// </summary>
    public static IReadOnlyList<PlannedChange> BaselineTargets(MachineProfile profile, AppSettings? settings = null)
    {
        settings ??= new AppSettings();
        var stepTargets = Prepare(profile, settings).Concat(Finish(profile)).SelectMany(step => step.PlannedChanges());
        return CatalogTargets.ForBaseline(WindowsTweaks.KnownTargets(settings), profile.ActivePowerScheme,
            MachineTargets(profile).Concat(stepTargets));
    }

    /// <summary>Todas as etapas dos dois botões.</summary>
    public static IReadOnlyList<TweakStep> All(MachineProfile profile, AppSettings? settings = null) =>
        Prepare(profile, settings).Concat(Finish(profile)).ToArray();
}
