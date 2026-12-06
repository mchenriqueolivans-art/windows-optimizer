using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;

namespace ResetExplode;

/// <summary>
/// Atualização automática (pedido do dono, 3 Dez 2026). A renovação da licença traz a oferta assinada (AppUpdate.Accept);
/// o botão OTIMIZAR AGORA do Dashboard vira ATUALIZAR AGORA. Clique: baixa, confere, extrai na pasta protegida, abre o
/// instalador novo (--install --quiet --update) e o app fecha. O instalador apaga as sobras da versão antiga e abre o app
/// novo com --atualizado, que limpa o pacote baixado e os registros de erro da versão antiga.
/// </summary>
public partial class MainWindow
{
    private AppUpdateOffer? _updateOffer;
    private bool _updateRunning;
    private string _updateStatus = "";

    /// <summary>Chamado a cada renovação que deu certo. Oferta nova (versão diferente) → avisa uma vez.</summary>
    private void TakeUpdateOffer(HermesUpdateJson? json)
    {
        // Só a chave de publicação (privada fora do servidor) vale para atualização; a dos recibos, não (auditoria 11/12).
        var offer = AppUpdate.Accept(json, HermesAuth.AppVersion, SubscriptionKeys.UpdatePublicKey);
        var isNew = offer is not null && offer.Version != _updateOffer?.Version;
        if (_updateRunning) return; // baixando: a oferta em uso não troca no meio
        _updateOffer = offer;
        RefreshOptimizationPageState();
        if (isNew)
            Toast("Atualização disponível", string.Format("Versão {0} pronta. Clique em ATUALIZAR AGORA.", offer!.Version), "");
    }

    /// <summary>Texto do botão azul quando há versão nova; nulo = o botão segue sendo o da otimização.</summary>
    private (string Title, string Sub)? UpdateButtonText(StageAction running)
    {
        if (_updateRunning) return ("ATUALIZANDO", _updateStatus);
        if (_updateOffer is not { } offer || running != StageAction.None) return null;
        return ("ATUALIZAR AGORA", string.Format("Versão {0} disponível · o app fecha e abre sozinho", offer.Version));
    }

    private void PaintUpdateIcon(bool update)
    {
        DashGoIcon.Data = (System.Windows.Media.Geometry)FindResource(update ? "Ico.Refresh" : "Ico.Zap");
        DashGoIcon.Filled = !update;
        AutomationProperties.SetName(DashGoButton, Loc.T(DashGoText.Text));
    }

    /// <summary>Clique no botão azul com versão nova.</summary>
    private async Task StartUpdateAsync()
    {
        if (_updateOffer is not { } offer || _updateRunning) return;
        if (IsOptimizationTestMode || DemoBuild.IsOn)
        {
            GlassDialog.Tell(this, "Modo teste", string.Format("A versão {0} seria baixada e instalada. Nada foi alterado.", offer.Version));
            return;
        }
        if (AnySystemOperationInProgress)
        {
            GlassDialog.Tell(this, "Aguarde terminar", "Uma etapa está em andamento. Atualize depois que ela terminar.");
            return;
        }
        if (!RequireAdmin()) return;

        var megabytes = Math.Max(1, (int)Math.Round(offer.Size / 1048576.0));
        var text = Loc.T(string.Format(
            "Versão {0} ({1} MB). O Hermes baixa a versão nova, fecha, instala por cima e abre sozinho. " +
            "Configurações, login e o histórico do Desfazer continuam; os arquivos da versão antiga são apagados.", offer.Version, megabytes));
        if (offer.Notes.Length > 0) text += "\n\n" + Loc.T("Novidades:") + "\n" + offer.Notes;
        if (!GlassDialog.Ask(this, "Atualizar o Hermes?", text, "ATUALIZAR", "AGORA NÃO")) return;

        _updateRunning = true;
        SetUpdateStatus(0);
        string? error;
        try
        {
            var root = ProtectedFolders.EnsureUpdateFolder();
            ClearFolder(root);
            var zip = Path.Combine(root, AppUpdate.PackageFileName);
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            error = await HermesAuth.DownloadUpdateAsync(offer, zip, new Progress<double>(SetUpdateStatus), cts.Token);
            if (error is null)
            {
                _updateStatus = Loc.T("Instalando…");
                RefreshOptimizationPageState();
                var target = Path.Combine(root, offer.Version);
                await Task.Run(() =>
                {
                    AppUpdate.Extract(zip, target);
                    File.Delete(zip);
                });
                Process.Start(new ProcessStartInfo(Path.Combine(target, SetupPaths.ExecutableName))
                {
                    // Já elevado: CreateProcess direto (sem ShellExecute, auditoria I6). Sem ADM (build de desenvolvimento), o Windows pede.
                    UseShellExecute = !Elevation.IsElevated,
                    WorkingDirectory = target,
                    Arguments = string.Join(" ", SetupCommands.InstallFlag, SetupCommands.QuietFlag, SetupCommands.UpdateFlag),
                })?.Dispose();
                // O instalador espera este app sair; o app novo abre sozinho no fim.
                _exiting = true;
                Close();
                Application.Current.Shutdown();
                return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex is OperationCanceledException ? Loc.T("O download demorou demais.") : ex.Message;
        }
        _updateRunning = false;
        RefreshOptimizationPageState();
        GlassDialog.Tell(this, "Não deu para atualizar", Loc.T("O Hermes instalado não foi alterado.") + "\n\n" + error);
    }

    private void SetUpdateStatus(double fraction)
    {
        _updateStatus = string.Format("Baixando a atualização… {0}%", (int)Math.Round(Math.Clamp(fraction, 0, 1) * 100));
        RefreshOptimizationPageState();
    }

    /// <summary>
    /// App aberto pelo instalador depois de atualizar: apaga o pacote baixado e os registros de erro da versão antiga.
    /// Configurações, login, licença e o diário de restauração (o Desfazer precisa dele) ficam.
    /// </summary>
    private void FinishUpdateCleanup()
    {
        if (!Environment.GetCommandLineArgs().Any(arg => string.Equals(arg, AppUpdate.UpdatedFlag, StringComparison.OrdinalIgnoreCase))) return;
        Toast("Hermes atualizado", string.Format("Versão {0} instalada. Os arquivos da versão antiga foram apagados.", HermesAuth.AppVersion), "");
        _ = Task.Run(async () =>
        {
            // O instalador que abriu este app ainda pode estar saindo da pasta do pacote: tenta algumas vezes.
            for (var attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                try
                {
                    // Pacote: pasta protegida (só ADM). Erros: pasta do usuário, apagados pelo handle sem seguir junção (R2).
                    if (ClearFolder(ProtectedFolders.EnsureUpdateFolder()) && AppUpdate.ClearCrashLogs(CrashLog.DefaultFolder)) return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        });
    }

    /// <summary>
    /// Esvazia a pasta protegida da atualização (não segue atalhos de pasta). Devolve se ficou vazia. Só para pastas que
    /// só administrador grava: pasta do usuário passa por <see cref="AppUpdate.ClearCrashLogs"/> (pelo handle).
    /// </summary>
    private static bool ClearFolder(string folder)
    {
        if (!Directory.Exists(folder)) return true;
        var clean = true;
        foreach (var file in Directory.EnumerateFiles(folder))
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { clean = false; }
        foreach (var directory in Directory.EnumerateDirectories(folder))
            try
            {
                var info = new DirectoryInfo(directory);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) info.Delete();
                else info.Delete(recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { clean = false; }
        return clean;
    }
}
