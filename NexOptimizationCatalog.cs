namespace ResetExplode;

public enum NexActionRisk { Low, Medium, High }
public enum NexMigrationDisposition
{
    Default,
    Optional,
    ManualOnly,
    ObserveOnly,
    AlreadyCovered,
    ReusedFromReset,
    NotMigrated,
    Excluded
}

/// <summary>
/// Contrato de migração entre o motor Rust/Tauri do NEXT e o executor WPF do RESET.
/// O identificador SourceId é mantido para que cada comportamento possa ser rastreado
/// até a implementação original durante testes e auditorias.
/// </summary>
public sealed record NexOptimizationAction(
    string Id,
    string SourceId,
    string Title,
    NexActionRisk Risk,
    NexMigrationDisposition Disposition,
    bool Reversible,
    bool RequiresAdmin,
    bool RequiresRestart);

public static class NexOptimizationCatalog
{
    public static IReadOnlyList<NexOptimizationAction> Actions { get; } = new NexOptimizationAction[]
    {
        new("gamemode", "advanced::enable-game-mode", "Ativar Modo de Jogo", NexActionRisk.Low, NexMigrationDisposition.Default, true, false, false),
        new("gamedvr", "advanced::disable-game-dvr", "Desativar captura Game DVR", NexActionRisk.Low, NexMigrationDisposition.Default, true, false, false),
        new("nex-transparency", "advanced::disable-transparency", "Desativar transparências", NexActionRisk.Low, NexMigrationDisposition.Default, true, false, false),
        new("nex-animations", "advanced::disable-window-animations", "Reduzir animações visuais", NexActionRisk.Low, NexMigrationDisposition.Default, true, false, false),
        new("nex-shadows", "advanced::disable-visual-shadows", "Reduzir sombras do Explorer", NexActionRisk.Low, NexMigrationDisposition.Default, true, false, false),
        new("nex-startup-delay", "advanced::disable-startup-delay", "Remover atraso artificial do logon", NexActionRisk.Medium, NexMigrationDisposition.Default, true, false, false),
        new("test-mode-guard", "safe_mode::force_dry_run", "Prévia segura nos fluxos NEX portados", NexActionRisk.Low, NexMigrationDisposition.ReusedFromReset, true, false, false),

        new("power", "performance::set-high-performance-power-plan", "Plano Alto Desempenho", NexActionRisk.Medium, NexMigrationDisposition.Optional, true, false, false),
        new("hags", "reset::hags", "Agendamento de GPU por hardware", NexActionRisk.Medium, NexMigrationDisposition.ReusedFromReset, true, true, true),
        new("windowed", "reset::windowed-optimizations", "Otimizações para jogos em janela", NexActionRisk.Low, NexMigrationDisposition.ReusedFromReset, true, false, false),
        new("mouse", "reset::disable-mouse-acceleration", "Desligar aceleração do mouse", NexActionRisk.Low, NexMigrationDisposition.ReusedFromReset, true, false, false),

        new("clean", "clean::clean_engine_apply", "Limpeza com quarentena", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        new("startup", "startup::startup_engine_apply", "Gerenciar inicialização", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        Advanced("winsock-reset", "Restaurar Winsock", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, false, true, true),
        Advanced("reset-ip-stack", "Restaurar pilha IP", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, false, true, true),
        Advanced("dism-start-component-cleanup", "Limpar componentes do Windows", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, false, true, false),
        new("gamer-processes", "gamer::gamer_engine_apply", "Preparar processos para jogar", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        new("diagnostic", "diagnostic::diagnostic_engine_read", "Diagnóstico local", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, false, false),
        new("advisor", "advisor::advisor_pro_analyze", "Recomendações locais", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, false, false),
        new("anti-cheat", "anti_cheat::anti_cheat_engine_read", "Diagnóstico Anti-Cheat", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, false, false),
        new("anti-cheat-memory-integrity", "anti_cheat::anti_cheat_enable_memory_integrity", "Integridade de memória", NexActionRisk.High, NexMigrationDisposition.Excluded, false, true, true),
        new("benchmark", "benchmark::benchmark_engine_run", "Benchmark de desempenho", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, false, false),
        new("profiles", "profiles::profiles_apply", "Perfis gerais do NEXT", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        new("restore", "restore::restore_apply_snapshot", "Restauração de snapshots NEXT", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        new("gamer-dependencies", "gamer_dependencies::gamer_dependency_install_verified", "Dependências gamer", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, false, false, false),
        new("optimizer", "optimizer::optimize_now_plan", "Orquestrador Otimizar Agora", NexActionRisk.Medium, NexMigrationDisposition.ManualOnly, true, false, false),
        new("system-restart", "system::system_restart_computer", "Reiniciar o computador", NexActionRisk.High, NexMigrationDisposition.Excluded, false, true, true),
        new("advisor-ai", "advisor_ai_engine::advisor_ai_engine_analyze", "Consultoria de IA externa", NexActionRisk.High, NexMigrationDisposition.Excluded, false, false, false),
        new("licensing", "licensing::nex_device_identity", "Identidade e licenciamento remoto", NexActionRisk.High, NexMigrationDisposition.Excluded, false, false, false),

        Advanced("allow-hermes-defender-exclusion", "Exclusão no Defender", NexActionRisk.High, NexMigrationDisposition.Excluded, false, true, false),

        Advanced("disable-game-mode", "Desativar Modo de Jogo", NexActionRisk.Low, NexMigrationDisposition.AlreadyCovered, true),
        Advanced("disable-xbox-game-bar-deep", "Desativar componentes profundos da Xbox Game Bar", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, false, true),
        Advanced("enable-game-dvr", "Ativar captura Game DVR", NexActionRisk.Low, NexMigrationDisposition.AlreadyCovered, true),
        Advanced("disable-advertising-id", "Desativar identificador de publicidade", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-tailored-experiences", "Desativar experiências personalizadas", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-consumer-features", "Desativar recursos de consumidor", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("disable-activity-history", "Desativar histórico de atividades", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-location-tracking", "Desativar localização", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-storage-sense-auto-cleanup", "Desativar limpeza automática do Sensor de Armazenamento", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-background-apps", "Desativar aplicativos em segundo plano", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-notification-toasts", "Desativar notificações do Windows", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-recall-user", "Desativar Recall", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("disable-hibernation", "Desativar hibernação", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-boot-timeout-fast", "Reduzir tempo limite do boot", NexActionRisk.High, NexMigrationDisposition.NotMigrated, true, true, true),
        Advanced("flush-dns-cache", "Limpar cache DNS", NexActionRisk.Low, NexMigrationDisposition.ManualOnly, false, true),
        Advanced("dism-analyze-component-store", "Analisar componentes do Windows", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, true),
        Advanced("dism-check-netfx3", "Verificar recurso .NET Framework 3.5", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, true),
        Advanced("dism-check-directplay", "Verificar DirectPlay", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true, true),
        Advanced("dism-enable-directplay", "Ativar DirectPlay legado", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, false, true),
        Advanced("set-network-autotuning-normal", "Alterar ajuste automático de rede", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true, true),
        Advanced("disable-network-ecn", "Alterar ECN da rede", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true, true),
        Advanced("enable-network-rss", "Alterar RSS da rede", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true, true),
        Advanced("set-diagtrack-service-manual", "Alterar serviço DiagTrack", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-mapsbroker-service-manual", "Alterar serviço MapsBroker", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-wersvc-service-manual", "Alterar serviço de Relatório de Erros", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-wmpnetworksvc-service-manual", "Alterar serviço de Compartilhamento do Windows Media", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-fax-service-manual", "Alterar serviço de Fax", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-retaildemo-service-manual", "Alterar serviço Retail Demo", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-phonesvc-service-manual", "Alterar serviço Phone Service", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-walletservice-manual", "Alterar serviço Wallet", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-xbl-auth-manager-manual", "Alterar serviço Xbox Live Auth Manager", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-xbl-game-save-manual", "Alterar serviço Xbox Live Game Save", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-xbox-net-api-svc-manual", "Alterar serviço Xbox Networking", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-dns-cloudflare", "DNS Cloudflare", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true, true),
        Advanced("set-dns-google", "DNS Google", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true, true),
        Advanced("set-dns-opendns", "DNS OpenDNS", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true, true),
        Advanced("set-dns-quad9", "DNS Quad9", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true, true),
        Advanced("set-dns-adguard", "DNS AdGuard", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true, true),
        Advanced("list-power-plans", "Listar planos de energia", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true),
        Advanced("set-high-performance-power-plan", "Plano Alto Desempenho", NexActionRisk.Medium, NexMigrationDisposition.AlreadyCovered, true),
        Advanced("set-display-timeout-never", "Impedir desligamento da tela", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("set-windows-dark-mode", "Ativar tema escuro", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("set-balanced-power-plan", "Plano Equilibrado", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("set-power-saver-power-plan", "Plano Economia de Energia", NexActionRisk.Low, NexMigrationDisposition.NotMigrated, true),
        Advanced("duplicate-ultimate-performance-power-plan", "Duplicar plano Ultimate Performance", NexActionRisk.High, NexMigrationDisposition.NotMigrated, false, true),
        Advanced("disable-usb-selective-suspend", "Desativar suspensão seletiva USB", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("disable-pcie-link-state-power-management", "Desativar economia de energia PCIe", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-mmcss-gamer-pack", "Aplicar pacote MMCSS gamer", NexActionRisk.High, NexMigrationDisposition.NotMigrated, true, true),
        Advanced("set-fate-trigger-cpu-priority-high", "Elevar prioridade do processo do jogo", NexActionRisk.High, NexMigrationDisposition.Excluded, false, true),
        Advanced("check-gamer-dependencies", "Verificar dependências gamer", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true),
        Advanced("set-visual-effects-gamer-minimal", "Aplicar efeitos visuais mínimos", NexActionRisk.Medium, NexMigrationDisposition.NotMigrated, true),
        Advanced("set-visual-effects-custom", "Usar efeitos visuais personalizados", NexActionRisk.Low, NexMigrationDisposition.AlreadyCovered, true),
        Advanced("open-performance-options", "Abrir opções de desempenho do Windows", NexActionRisk.Low, NexMigrationDisposition.ObserveOnly, true),

        Performance("disable-transparency", "Desativar transparências", NexMigrationDisposition.AlreadyCovered, NexActionRisk.Low),
        Performance("disable-window-animations", "Reduzir animações visuais", NexMigrationDisposition.AlreadyCovered, NexActionRisk.Low),
        Performance("disable-visual-shadows", "Reduzir sombras do Explorer", NexMigrationDisposition.AlreadyCovered, NexActionRisk.Low),
        Performance("set-balanced-power-plan", "Plano Equilibrado", NexMigrationDisposition.NotMigrated, NexActionRisk.Low),
        Performance("set-power-saver-power-plan", "Plano Economia de Energia", NexMigrationDisposition.NotMigrated, NexActionRisk.Low),
    };

    public static IReadOnlyList<string> DefaultWorkflowIds { get; } = Actions
        .Where(action => action.Disposition == NexMigrationDisposition.Default)
        .Select(action => action.Id)
        .ToArray();

    private static NexOptimizationAction Advanced(
        string sourceActionId,
        string title,
        NexActionRisk risk,
        NexMigrationDisposition disposition,
        bool reversible = false,
        bool requiresAdmin = false,
        bool requiresRestart = false) =>
        new("advanced-" + sourceActionId, "advanced::" + sourceActionId, title, risk, disposition,
            reversible, requiresAdmin, requiresRestart);

    private static NexOptimizationAction Performance(
        string sourceActionId,
        string title,
        NexMigrationDisposition disposition,
        NexActionRisk risk) =>
        new("performance-" + sourceActionId, "performance::" + sourceActionId, title, risk,
            disposition, true, false, false);
}
