using System.Windows;

namespace ResetExplode;

/// <summary>
/// Botão CORRIGIR do Diagnóstico (<see cref="QuickFixes"/>): diz o que muda, pede confirmação, aplica, confere de
/// verdade e mostra o resultado. O valor de antes fica guardado e volta em Configurações › Desfazer correções.
/// </summary>
public partial class MainWindow
{
    private bool _quickFixBusy;

    private async void RunQuickFix(DiagnosticFinding finding)
    {
        if (_quickFixBusy || AnySystemOperationInProgress) return;
        var body = Loc.T(QuickFixes.WhatChanges(finding.Id)) + "\n\n" + Loc.T("O valor de antes fica guardado: dá para desfazer em Configurações.");
        var title = Loc.T(finding.Title);
        if (IsOptimizationTestMode)
        {
            GlassDialog.Tell(this, title, Loc.T("Modo teste: nada é alterado.") + "\n\n" + body);
            return;
        }
        if (!GlassDialog.Ask(this, title, body, "CORRIGIR")) return;

        _quickFixBusy = true;
        QuickFixResult result;
        try { result = await Task.Run(() => QuickFixRunner.Apply(finding.Id)); }
        finally { _quickFixBusy = false; }

        if (result.Backup is { } backup)
        {
            _settings.QuickFixBackups = QuickFixes.Remember(_settings.QuickFixBackups, backup);
            try { _settings.Save(); }
            catch (Exception ex) { result = result with { Text = Loc.T(result.Text) + " (" + Loc.T("Não deu para guardar o valor de antes.") + " " + ex.Message + ")" }; }
        }
        Toast(Loc.T(result.Ok ? "Corrigido" : "Não corrigido"), Loc.T(result.Text), "");
        RefreshQuickFixUndo();
        RefreshDiagnostics(force: true); // lê de novo: o achado só some se o Windows confirmou a mudança
    }

    /// <summary>Linha "Desfazer correções do Diagnóstico" em Configurações: só aparece com algo para desfazer.</summary>
    private void RefreshQuickFixUndo()
    {
        if (QuickFixUndoRow is null) return;
        int count = _settings.QuickFixBackups.Count;
        QuickFixUndoRow.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        QuickFixUndoText.Text = count == 1 ? Loc.T("1 correção feita pelo Diagnóstico volta como estava.")
                                           : string.Format(Loc.T("{0} correções feitas pelo Diagnóstico voltam como estavam."), count);
    }

    private void BtnUndoQuickFixes_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.QuickFixBackups.Count == 0) return;
        if (!GlassDialog.Ask(this, Loc.T("Desfazer correções"), Loc.T("Monitor, mouse, teclado, gravação e plano de energia voltam aos valores de antes das correções do Diagnóstico."), "DESFAZER")) return;
        var notes = UndoQuickFixes();
        Toast(Loc.T("Correções desfeitas"), notes, "");
        RefreshDiagnostics(force: true);
    }

    /// <summary>Desfaz todas as correções guardadas (a mais nova primeiro). Também chamado pelo "Desfazer otimização".</summary>
    private string UndoQuickFixes()
    {
        var done = _settings.QuickFixBackups.OrderByDescending(b => b.At)
            .Select(backup => (Backup: backup, Result: QuickFixRunner.Undo(backup))).ToList();
        var results = done.Select(d => d.Result).ToList();
        // As que falharam continuam guardadas para tentar de novo.
        _settings.QuickFixBackups = done.Where(d => !d.Result.Ok).Select(d => d.Backup).ToList();
        try { _settings.Save(); } catch (Exception) { /* fica para a próxima */ }
        RefreshQuickFixUndo();
        return string.Join(" ", results.Select(r => Loc.T(r.Text)));
    }
}
