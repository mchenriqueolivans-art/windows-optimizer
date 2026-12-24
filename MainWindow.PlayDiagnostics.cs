using System.Windows;
using System.Windows.Controls;
using System.Security.Principal;

namespace ResetExplode;

public partial class MainWindow
{
    private int _reviewVersion;
    private List<ReviewedSetting> _review = new();
    private CancellationTokenSource? _playMeasurement;

    private static List<ReviewedSetting> InspectSettings()
    {
        using var user = WindowsIdentity.GetCurrent();
        return OptimizationReview.Inspect(new WindowsRegistryAccessor(), RestoreRuntime.JournalEntries(), user.User?.Value);
    }

    private async void RefreshReview()
    {
        int version = ++_reviewVersion;
        ReviewButton.Visibility = Visibility.Collapsed;
        ReviewText.Text = "Conferindo ajustes…";
        try
        {
            var list = await Task.Run(InspectSettings);
            if (version != _reviewVersion) return;
            _review = list;
            if (list.Count == 0)
            {
                ReviewText.Text = "Sem divergências detectadas nos ajustes conferidos de jogos, gravação, Edge, efeitos visuais e sugestões.";
                return;
            }
            ReviewText.Text = string.Join("\n", list.GroupBy(i => i.Drift).Select(group =>
                (group.Key ? "Mudou após a otimização · " : "Configurações em conflito · ") +
                string.Join(", ", group.Select(i => i.Title).Distinct()))) + "\nA origem da mudança não pode ser confirmada.";
            ReviewButton.Content = list.Any(i => i.Drift) ? "Reaplicar" : "Corrigir";
            ReviewButton.Visibility = Visibility.Visible;
        }
        catch { if (version == _reviewVersion) ReviewText.Text = "Não foi possível conferir os ajustes."; }
    }

    private async void Reapply_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress || _review.Count == 0) return;
        var list = _review;
        string summary = string.Join("\n", list.Select(x => (x.Desired.Data == "1" ? "Ativar " : "Desativar ") + x.Title).Distinct());
        if (PreviewVideo) { GlassDialog.Tell(this, "Simulação • nenhuma alteração", summary); return; }
        if (!RequireAdmin() || !GlassDialog.Ask(this, "Restaurar ajustes do HIDRA?", summary +
            "\nSe você mudou essas opções de propósito, cancele para manter sua escolha.", "APLICAR")) return;
        _writingOption = true;
        try
        {
            await Task.Run(() =>
            {
                if (!InspectSettings().SequenceEqual(list)) throw new InvalidOperationException("Os ajustes mudaram. Confira novamente.");
                OptimizationReview.Apply(list, new WindowsRegistryAccessor(),
                    ChangeRecorder.Ambient ?? throw new InvalidOperationException("Histórico indisponível."));
            });
        }
        catch (Exception ex) { LogWorkflowError("Reaplicar ajustes", ex); GlassDialog.Tell(this, "Confira os ajustes", ex.Message); }
        finally { _writingOption = false; RefreshReview(); }
    }

    private async void PlayTest_Click(object sender, RoutedEventArgs e)
    {
        if (_playMeasurement != null)
        {
            PlayTest.IsEnabled = false;
            PlayResult.Text = "Encerrando a medição…";
            await _playMeasurement.CancelAsync();
            return;
        }
        if (AnySystemOperationInProgress) return;
        using var cancel = new CancellationTokenSource();
        _playMeasurement = cancel;
        void Stop(object? s, EventArgs args) => cancel.Cancel();
        Closed += Stop;
        PlayTest.Content = "Cancelar";
        PlayResult.Text = "Identificando o jogo…";
        try
        {
            var game = await Task.Run(DetectRunningGameName);
            cancel.Token.ThrowIfCancellationRequested();
            var work = Task.Run(() => PlayDiagnostics.Run(game, cancel.Token));
            for (int n = 30; !work.IsCompleted; n--)
            {
                if (!cancel.IsCancellationRequested)
                    PlayResult.Text = n > 0 ? $"Medindo • {n} s restantes. Volte ao jogo." : "Conferindo as amostras…";
                await Task.WhenAny(work, Task.Delay(1000));
            }
            PlayResult.Text = await work;
        }
        catch (OperationCanceledException) { PlayResult.Text = "Teste cancelado."; }
        catch { PlayResult.Text = "Medição incompleta. Tente novamente com o jogo aberto."; }
        finally
        {
            Closed -= Stop;
            _playMeasurement = null;
            PlayTest.IsEnabled = true;
            PlayTest.Content = "Testar por 30 s";
        }
    }

    private void SecurityGuide_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string id, Content: string title }) return;
        const string enter = "Abra Recuperação e selecione Inicialização avançada › Reiniciar agora. Depois, escolha Solução de Problemas › Opções avançadas › Configurações de Firmware UEFI. ";
        string guide = id switch
        {
            "ac-tpm" => "1) Confira se o TPM está pronto e se a versão da especificação é 2.0. 2) Se o jogo exigir TPM e ele estiver desativado, consulte o manual do modelo sobre Intel PTT ou AMD fTPM. Não limpe o TPM.",
            "ac-secureboot" => "1) Confira Modo da BIOS e Estado da Inicialização Segura. 2) Se aparecer Herdado ou Legacy, não troque o modo de inicialização sem verificar a instalação do Windows. 3) Em UEFI, confira as instruções do fabricante para Secure Boot.",
            "ac-hvci" => "1) Se o jogo pedir HVCI, confira Integridade da memória em Isolamento do núcleo. 2) Resolva incompatibilidades de drivers antes de ativar. 3) Salve os arquivos e reinicie se o Windows solicitar.",
            "iommu" => "1) " + enter + "2) Confira no manual a opção exata solicitada pelo jogo. Virtualização da CPU (Intel VT-x ou AMD SVM) e de dispositivos (Intel VT-d ou AMD IOMMU) são ajustes diferentes.",
            _ => "1) Salve os arquivos e tenha a chave de recuperação do BitLocker disponível. 2) " + enter +
                 "3) Se essa opção não aparecer, consulte as instruções do fabricante para seu modelo."
        };
        ShowHowTo(new DiagnosticFinding(id,title,"O atalho abre o Windows. Você decide se deseja alterar algo.",
            DiagnosticSeverity.Warning, DiagnosticFix.Guide,guide));
    }
}
