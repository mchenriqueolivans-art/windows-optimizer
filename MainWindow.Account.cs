using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace ResetExplode;

/// <summary>
/// Painel CONFIGURAR CONTA. Ainda não existe servidor de conta: <see cref="DisconnectedAccount"/> informa
/// "não conectado" e os botões que dependem dele ficam desabilitados. As ações locais (Desfazer, Religar,
/// Desinstalar) rodam pelo diário de alterações (<see cref="RestoreRuntime"/>) e pelo desinstalador.
/// </summary>
public partial class MainWindow
{
    private readonly IAccountInfo _account = new DisconnectedAccount();

    private void RefreshAccount()
    {
        var view = AccountView.From(_account);
        AccountBadgeText.Text = view.StatusBadge;
        SideAccountStatus.Text = _account.IsConnected ? view.AccountName : AccountView.NotConnected;
        AccountEmail.Text = view.Email;
        AccountName.Text = view.AccountName;
        AccountDiscord.Text = view.Discord;
        AccountPlan.Text = view.Plan;
        AccountValidity.Text = view.Validity;
        AccountPaymentMethod.Text = view.PaymentMethod;

        // Campo vazio (não conectado) fica apagado; valor real, em branco.
        var valueBrush = (Brush)FindResource(_account.IsConnected ? "Fg" : "Faint");
        foreach (var field in new[] { AccountEmail, AccountName, AccountDiscord, AccountPlan, AccountValidity, AccountPaymentMethod })
            field.Foreground = valueBrush;

        // Histórico de pagamentos saiu da tela (pedido do dono, 3 Dez 2026). Versão: a real, do próprio executável.
        var version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        AppVersionText.Text = version is null ? "Versão instalada: não lida" : $"Versão instalada: {version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";

        BtnAccountSignIn.IsEnabled = _account.CanSignIn;
        // Gerenciar assinatura sempre abre o painel de planos (o pagamento é no site, pelo Mercado Pago).

        // Estado real do Windows Update, lido do Windows (não muda nada).
        var update = WindowsUpdateStatus.Read();
        WindowsUpdateStateText.Text = WindowsUpdateStatus.Text(update).ToUpperInvariant();
        WindowsUpdateStateText.Foreground = (Brush)FindResource(update switch
        {
            WindowsUpdateState.Active => "Ok",
            WindowsUpdateState.Blocked => "Warn",
            _ => "Muted",
        });
        var (tint, edge) = update switch
        {
            WindowsUpdateState.Active => ("#ECFDF3", "#ABEFC6"),
            WindowsUpdateState.Blocked => ("#FFF7E6", "#F8D79B"),
            _ => ("#F1F4F9", "#DDE4EE"),
        };
        WindowsUpdateBadge.Background = (Brush)new BrushConverter().ConvertFromString(tint)!;
        WindowsUpdateBadge.BorderBrush = (Brush)new BrushConverter().ConvertFromString(edge)!;

        // Sem administrador os botões continuam ativos: o clique pede a elevação na hora (RequireAdmin).
        var actions = LocalAccountActions.From(IsOptimizationTestMode, elevated: true, update, AnySystemOperationInProgress);
        BtnRestoreTweaks.IsEnabled = actions.CanUndo;
        BtnWindowsUpdateOn.IsEnabled = actions.CanReenableWindowsUpdate;
        BtnUninstall.IsEnabled = actions.CanUninstall;
    }

    private void ShowAccountStatus(string text)
    {
        AccountStatus.Text = text;
        AccountStatus.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Roda uma restauração fora da thread da tela, com os botões de etapa travados enquanto isso.</summary>
    private async Task<T?> RunAccountRestoreAsync<T>(Func<T?> restore) where T : class
    {
        _workflowOperationRunning = true;
        RefreshWorkflow();
        RefreshAccount();
        try { return await Task.Run(restore); }
        finally
        {
            _workflowOperationRunning = false;
            RefreshWorkflow();
            RefreshAccount();
        }
    }

    /// <summary>"Desfazer otimização": tudo pelo diário; o app fica instalado e o ciclo volta ao botão 1.</summary>
    private async void BtnRestoreTweaks_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            if (!GlassDialog.Ask(this, "Desfazer otimização", "Simulação: o ciclo volta à etapa 1. Nada do Windows é tocado.", "DESFAZER")) return;
            _optimizationTestSession = _optimizationTestSession.Disable().Enable();
            RefreshWorkflow();
            ShowAccountStatus("Simulação: ciclo voltou à etapa 1.");
            return;
        }
        if (!RequireAdmin()) return;
        if (!GlassDialog.Ask(this, "Desfazer otimização",
                "Tudo o que o Hermes Optimizer alterou no Windows volta ao original. O app continua instalado.", "DESFAZER")) return;

        ShowAccountStatus("Desfazendo…");
        RestoreResult? result;
        try { result = await RunAccountRestoreAsync(() => RestoreRuntime.RestoreAll("Desfazer otimização (pedido na conta).")); }
        catch (Exception ex)
        {
            ShowAccountStatus("A restauração não pôde rodar: " + ex.Message);
            return;
        }
        if (result is null)
        {
            ShowAccountStatus("Outra restauração já está em andamento. Tente de novo em instantes.");
            return;
        }

        // Backups antigos do settings.json (antes do diário): voltam também, se ainda houver.
        string? legacyFailure = null;
        IReadOnlyList<string> legacyNotes = Array.Empty<string>(); // R16: avisos de uma vez só
        if (_settings.TweakBackup.Count > 0)
        {
            try { legacyNotes = WindowsTweaks.RestoreAll(_tweaks, _settings); }
            catch (Exception ex) { legacyFailure = ex.Message; }
            foreach (var tweak in _tweaks) tweak.Refresh();
        }

        // O ciclo recomeça no botão 1 só quando a restauração rodou (tudo ou parte voltou, ou não havia nada).
        // Diário ilegível ou tudo falhou: o Windows continua otimizado, então o ciclo fica como está.
        if (CycleAfterRestore.ShouldReset(result))
        {
            try
            {
                _settings.OptimizationWorkflow = new OptimizationLifecycle();
                _settings.HighTimerResolution = false; // Desfazer solta o timer: volta tudo ao original
                _settings.Save();
                TimerTuning.Apply(false);
            }
            catch (Exception ex) { legacyFailure ??= "O ciclo não pôde voltar à etapa 1: " + ex.Message; }
        }
        RefreshWorkflow();
        RefreshAccount();

        var line = RestoreSummaryText.Line(result) + (RestoreSummaryText.NeedsRestart(result) ? " Reinicie o PC para concluir." : "");
        if (legacyFailure is not null) line += " " + legacyFailure;
        if (legacyNotes.Count > 0) line += " " + string.Join(" ", legacyNotes);
        ShowAccountStatus(line);
        if (result.Items.Count > 0) OfferRestoreReport(result.Succeeded ? "Otimização desfeita" : "Restauração incompleta", line, result);
    }

    /// <summary>"Religar": só os serviços e as políticas do Windows Update voltam; o resto da otimização continua.</summary>
    private async void BtnWindowsUpdateOn_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress) return;
        if (IsOptimizationTestMode)
        {
            ShowAccountStatus("Simulação: o Windows Update seria religado. Nada foi alterado.");
            return;
        }
        if (!RequireAdmin()) return;
        if (!GlassDialog.Ask(this, "Religar o Windows Update",
                "O Windows Update volta aos padrões do Windows e fica assim (desinstalar ou desfazer não o desliga de novo). O resto da otimização continua.", "RELIGAR")) return;

        ReligarResult? result;
        try { result = await RunAccountRestoreAsync(RestoreRuntime.RestoreWindowsUpdate); }
        catch (Exception ex)
        {
            ShowAccountStatus("O Windows Update não pôde ser religado: " + ex.Message);
            return;
        }
        // RunAccountRestoreAsync já releu o estado (selo e botão). Auditoria R7: as duas metades numa mensagem só.
        ShowAccountStatus(result is null ? "Outra restauração já está em andamento. Tente de novo em instantes." : ReligarSummary.Text(result));
    }

    /// <summary>
    /// DESINSTALAR: confirma em vidro, chama o desinstalador (o instalado, ou esta cópia se nunca foi instalada) com
    /// --uninstall e fecha o app. O desinstalador restaura tudo antes de remover qualquer coisa.
    /// </summary>
    private void BtnUninstall_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress || IsOptimizationTestMode) return;
        if (!RequireAdmin()) return;
        if (!GlassDialog.AskDanger(this, "Desinstalar o Hermes Optimizer?",
                "Antes de remover, tudo o que ele alterou no Windows volta ao original. Depois saem o programa, os atalhos e a tarefa de restauração.",
                "DESINSTALAR")) return;

        string? executable;
        try { executable = UninstallLaunch.Executable(SetupRuntime.DefaultLayout().InstalledExecutable, File.Exists, Environment.ProcessPath); }
        catch (ArgumentException) { executable = null; }
        if (executable is null)
        {
            GlassDialog.Tell(this, "Desinstalar", "Não foi possível encontrar o desinstalador do Hermes Optimizer.");
            return;
        }
        try
        {
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(executable)! };
            start.ArgumentList.Add(UninstallLaunch.Arguments);
            // A confirmação já foi feita aqui, em vidro: o desinstalador não pergunta de novo.
            start.ArgumentList.Add(SetupCommands.QuietFlag);
            using var _ = Process.Start(start) ?? throw new InvalidOperationException("O desinstalador não iniciou.");
        }
        catch (Exception ex)
        {
            GlassDialog.Tell(this, "Desinstalar", "O desinstalador não abriu: " + ex.Message);
            return;
        }
        Close();
    }

    /// <summary>Resultado curto e a opção de salvar o relatório completo da restauração em .txt.</summary>
    private void OfferRestoreReport(string title, string line, RestoreResult result)
    {
        if (!GlassDialog.Ask(this, title, line, "SALVAR RELATÓRIO", "FECHAR")) return;
        var now = DateTime.Now;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Salvar relatório da restauração",
            FileName = $"Hermes Optimizer - restauração {now:yyyy'-'MM'-'dd HH'h'mm}.txt",
            Filter = "Texto (*.txt)|*.txt",
            DefaultExt = ".txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, result.ToReport().ReplaceLineEndings("\r\n"), new UTF8Encoding(true));
            ShowAccountStatus(line + " Relatório salvo.");
        }
        catch (Exception ex)
        {
            GlassDialog.Tell(this, "Relatório não salvo", ex.Message);
        }
    }
}
