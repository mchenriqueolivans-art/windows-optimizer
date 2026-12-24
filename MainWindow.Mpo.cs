using System.Management;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace ResetExplode;

public partial class MainWindow
{
    private sealed record AdvancedRow(string Title, string Scope, string Detail, string Good, string Cost,
        bool Enabled, bool Available, AdvancedVideoSetting? Video = null, ChangeValue? Value = null, StartupEntry? Panel = null, ChangeTarget? Option = null)
    {
        public string State => !Available ? "INDISPONÍVEL" : Enabled ? "ATIVADO" : "DESATIVADO";
        public string Action => !Available ? "Configuração não reconhecida" : (Enabled ? "Desativar " : "Ativar ") + Title;
    }

    private readonly Dictionary<AdvancedVideoSetting, ChangeValue> _videoPreview = new();
    private bool? _intelPreview;
    private bool PreviewVideo => App.StartInOptimizationTestMode || IsOptimizationTestMode;

    private readonly Dictionary<ChangeTarget, bool> _optionPreview = new();
    private int _optionVersion;
    private bool _writingOption;
    private async void RefreshAdvancedRows()
    {
        AdvancedIntro.Text = PreviewVideo ? "Modo de teste • As chaves simulam as mudanças sem alterar o Windows." :
            "Ajustes opcionais. Teste um de cada vez. Para voltar, use a mesma chave.";
        var rows = new List<AdvancedRow>();
        foreach (var video in new[] { AdvancedVideoSetting.Mpo, AdvancedVideoSetting.Wpf })
        {
            bool mpo = video == AdvancedVideoSetting.Mpo;
            ChangeValue? value = null;
            try { value = PreviewVideo && _videoPreview.TryGetValue(video, out var mock) ? mock : new WindowsRegistryAccessor().Read(video.Target); }
            catch { }
            bool known = value != null && video.Known(value);
            rows.Add(new(video.Title, mpo ? "REINICIE O PC" : "REABRA OS APPS",
                !known ? "Configuração personalizada ou leitura indisponível. O HIDRA vai manter o valor atual." :
                mpo ? "Quando ativado, o Windows decide se usa o MPO para combinar imagens na tela." :
                    "Permite que aplicativos WPF, como o HIDRA, usem a GPU para desenhar a interface.",
                mpo ? "Desativar pode reduzir piscadas ao alternar entre o jogo e outras janelas." :
                    "Desativar pode corrigir falhas visuais ligadas ao driver.",
                mpo ? "Sem MPO, o vídeo pode perder fluidez ou consumir mais energia." :
                    "Sem aceleração, a interface usa mais processador e pode ficar lenta.",
                known && value != video.Disabled, known, video, value));
        }
        StartupEntry? intel = null;
        try { intel = StartupManager.IntelPanel(); } catch { }
        rows.Add(new("Intel Graphics Software", "INICIAR COM O WINDOWS",
            intel == null ? "Não foi possível identificar uma entrada de inicialização compatível." :
                "Controla a abertura do painel Intel no próximo login. O driver permanece ativo.",
            "Desativar evita que o painel abra em segundo plano.",
            "Você pode precisar abrir o painel manualmente para usar seus atalhos.",
            intel != null && (PreviewVideo ? _intelPreview ?? intel.Enabled : intel.Enabled), intel != null, Panel: intel));
        int version = ++_optionVersion;
        RefreshReview();
        AdvancedRows.ItemsSource = rows;
        DiskProtectionButton.IsEnabled = false;
        var extra = await Task.Run(ReadDeviceRows);
        bool? protectedDrive = null;
        try { protectedDrive = await Task.Run(MachineProfileProbe.SystemDriveBitLocker); } catch { }
        if (version != _optionVersion) return;
        _diskProtected = protectedDrive;
        DiskProtectionButton.IsEnabled = true;
        DiskProtectionState.Text = protectedDrive switch { true => "PROTEÇÃO ATIVA", false => "PROTEÇÃO INATIVA", _ => "CRIPTOGRAFIA DO DISCO" };
        DiskProtectionButton.Content = PreviewVideo ? "Simular" : "Gerenciar BitLocker";
        AdvancedRows.ItemsSource = rows.Concat(extra.Select(r => PreviewVideo && r.Option != null &&
            _optionPreview.TryGetValue(r.Option, out bool enabled) ? r with { Enabled = enabled } : r)).ToList();
        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            FirmwareVersion.Text = $"{bios?.GetValue("SystemProductName") ?? "PC"}  ·  Versão {bios?.GetValue("BIOSVersion") ?? "indisponível"}  ·  {bios?.GetValue("BIOSReleaseDate") ?? "Data indisponível"}";
        }
        catch { FirmwareVersion.Text = "Versão da BIOS indisponível"; }
        if (FirmwareResult.Text.Length == 0)
            FirmwareResult.Text = PreviewVideo ? "Consulta apenas o catálogo local do Windows Update." :
                "Consulta o Windows Update sem instalar nada. O fabricante pode oferecer outras versões.";
    }

    private static List<AdvancedRow> ReadDeviceRows()
    {
        var rows = new List<AdvancedRow>();
        void Add(string title, string scope, string detail, string good, string cost, ChangeTarget? t)
        {
            ChangeValue? value = null;
            try
            {
                if (t?.Location == "fast-start" && !DeviceOptions.BootAvailable())
                    detail = "Requer hibernação ativa e permissão do Windows.";
                else if (t != null) value = OptionAccessor(t).Read(t);
                else detail = "O dispositivo ou driver não oferece esta opção.";
            }
            catch { detail = t?.Location == "compression" ? "A leitura requer acesso de administrador e suporte do Windows." :
                "O Windows não confirmou o estado desta opção."; }
            bool ok = value is { Exists: true, Data: "0" or "1" } ||
                t != null && DeviceOptions.IsWireless(t) && value is { Exists: true, Data: "2" or "3" };
            rows.Add(new(title, scope, detail, good, cost, ok && value?.Data != "0", ok, Value: value, Option: t));
        }
        Add("Inicialização rápida", "PRÓXIMO DESLIGAMENTO", "Salva parte do estado do Windows ao desligar.",
            "Desativar permite uma inicialização completa.", "O PC pode demorar mais para ligar.",
            new(ChangeKind.DeviceOption, "fast-start"));
        Add("Compressão de memória", "MEMÓRIA RAM", "Compacta páginas de memória para reduzir o uso do disco.",
            "Ativar pode ajudar quando falta RAM.", "Desativar pode aumentar a paginação e os travamentos em PCs com pouca memória.",
            new(ChangeKind.DeviceOption, "compression"));
        foreach (var key in new[] { "*SelectiveSuspend", "*EEE" })
        {
            bool eee = key == "*EEE";
            var adapters = new List<(ChangeTarget? Target, string Name)>();
            try { foreach (var pair in DeviceOptions.Network(key)) adapters.Add(pair); } catch { }
            if (!eee && adapters.Count == 0)
            {
                ChangeTarget? wifi = null;
                try { wifi = DeviceOptions.PlanOption(true); } catch { }
                if (wifi != null)
                {
                    Add("Economia de energia da placa de rede", "WI-FI • NA TOMADA",
                        "Controla a economia do Wi-Fi no plano atual. Desligada usa desempenho máximo.",
                        "Teste desativar se a conexão oscila em períodos de inatividade.",
                        "Pode aumentar o consumo na tomada. A configuração da bateria é preservada.", wifi);
                    continue;
                }
            }
            if (adapters.Count == 0) adapters.Add((null, ""));
            foreach (var (target, name) in adapters)
                Add(eee ? "Energy Efficient Ethernet" : "Economia de energia da placa de rede", "REINICIE O PC",
                    name + (eee ? " · Economiza energia na conexão por cabo." : " · Permite suspender o adaptador ocioso."),
                    "Desativar pode ajudar se a conexão falha após períodos de inatividade.",
                    "Pode aumentar o consumo de energia. O efeito depende do driver.", target);
        }
        ChangeTarget? usb = null;
        try { usb = DeviceOptions.PlanOption(); } catch { }
        Add("Suspensão seletiva de USB", "PLANO ATUAL • NA TOMADA", "Permite suspender portas USB ociosas.",
            "Desativar pode ajudar se um periférico falha ao voltar do repouso.",
            "Desativar aumenta o consumo. Uma nova otimização pode desativar esta opção.", usb);
        return rows;
    }

    private static ISystemStateAccessor OptionAccessor(ChangeTarget t) =>
        t.Kind == ChangeKind.PowerSetting ? new WindowsPowerSettingAccessor() : new DeviceOptions();

    private async void Advanced_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: AdvancedRow row } box) return;
        box.IsChecked = row.Enabled;
        if (!row.Available || AnySystemOperationInProgress) return;
        bool enable = !row.Enabled;
        if (PreviewVideo)
        {
            if (row.Video is { } v) _videoPreview[v] = enable ? ChangeValue.Missing : v.Disabled;
            else if (row.Option != null) _optionPreview[row.Option] = enable;
            else _intelPreview = enable;
            RefreshAdvancedRows();
            return;
        }
        if (!RequireAdmin() || !GlassDialog.Ask(this, row.Action + "?", row.Detail + " " + row.Cost + " " + row.Scope +
            ". Você pode desfazer pela mesma chave.", enable ? "ATIVAR" : "DESATIVAR")) return;
        try
        {
            var recorder = ChangeRecorder.Ambient ?? throw new InvalidOperationException("Histórico indisponível.");
            if (row.Option is { } t && row.Value is { } expected)
            {
                _writingOption = true;
                await Task.Run(() =>
                {
                    bool wifi = DeviceOptions.IsWireless(t);
                    DeviceOptionChange.Toggle(t, expected, row.Title, recorder, OptionAccessor(t),
                        wifi ? RestoreRuntime.JournalEntries() : Array.Empty<ChangeEntry>(),
                        () => (t.Kind != ChangeKind.PowerSetting || DeviceOptions.PlanOption(wifi) == t) &&
                              (t.Location != "fast-start" || DeviceOptions.BootAvailable()));
                });
            }
            else if (row.Video != null && row.Value != null)
                row.Video.Toggle(new WindowsRegistryAccessor(), recorder, row.Value);
            else if (row.Panel != null)
            {
                var current = StartupManager.IntelPanel();
                if (current == null || current.Enabled != row.Enabled || current.Command != row.Panel.Command ||
                    current.Kind != row.Panel.Kind || current.Machine != row.Panel.Machine || current.Name != row.Panel.Name)
                    throw new InvalidOperationException("A entrada de inicialização mudou. Confira novamente.");
                StartupManager.SetEnabled(current, enable);
                if (StartupManager.IntelPanel()?.Enabled != enable)
                    throw new InvalidOperationException("Não foi possível confirmar a inicialização do painel.");
            }
        }
        catch (Exception ex)
        {
            LogWorkflowError(row.Title, ex);
            GlassDialog.Tell(this, "Confira o ajuste", ex.Message);
        }
        finally { _writingOption = false; RefreshAdvancedRows(); }
    }

    private Task<string>? _biosSearch;
    private async void FirmwareCheck_Click(object sender, RoutedEventArgs e)
    {
        if (AnySystemOperationInProgress || _biosSearch is { IsCompleted: false }) return;
        FirmwareCheck.IsEnabled = false;
        FirmwareResult.Text = "Conferindo o firmware do sistema…";
        bool online = !PreviewVideo;
        try
        {
            _biosSearch = Task.Run(() => FirmwareOffers(online));
            FirmwareResult.Text = await _biosSearch.WaitAsync(TimeSpan.FromSeconds(45));
        }
        catch (TimeoutException) { FirmwareResult.Text = "O Windows Update demorou para responder. Confira também o suporte do fabricante."; }
        catch { FirmwareResult.Text = "Consulta indisponível. Confira a versão no suporte do fabricante do PC."; }
        finally { FirmwareCheck.IsEnabled = true; }
    }

    private static string FirmwareOffers(bool online)
    {
        using var query = new ManagementObjectSearcher("SELECT HardwareID, CompatibleID FROM Win32_PnPEntity WHERE PNPClass='Firmware' AND Present=True");
        using var devices = query.Get();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ManagementObject device in devices)
            if (device["CompatibleID"] is string[] compatible && device["HardwareID"] is string[] hardware)
                foreach (var id in FirmwareMatch.SystemIds(compatible, hardware)) ids.Add(id);
        if (ids.Count == 0) return "O Windows não identificou o firmware do sistema. Confira a BIOS no suporte do fabricante.";
        dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session", true)!)!;
        dynamic searcher = session.CreateUpdateSearcher();
        searcher.Online = online;
        dynamic result = searcher.Search("IsInstalled=0 and Type='Driver'");
        if ((int)result.ResultCode != 2) return "Consulta incompleta. Não foi possível confirmar se existe atualização.";
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        dynamic list = result.Updates;
        string? uncertain = null;
        bool older = false;
        for (int i = 0; i < (int)list.Count; i++)
        {
            dynamic update = list.Item(i);
            if (!ids.Contains((string)update.DriverHardwareID)) continue;
            string title = update.Title;
            var comparison = FirmwareMatch.CompareDell(bios?.GetValue("SystemManufacturer") as string,
                bios?.GetValue("BIOSVersion") as string, title);
            if (comparison is > 0) return "Possível versão mais recente • " + title + ". Confirme no site do fabricante.";
            if (comparison == null) uncertain = title;
            else older = true;
        }
        if (uncertain != null) return "Versão não comparável • " + uncertain + ". Confira no site do fabricante.";
        if (older) return "O pacote encontrado não indica uma BIOS mais recente. Confira também o suporte do fabricante.";
        return (online ? "O Windows Update não ofereceu atualização de BIOS." : "Nenhuma oferta de BIOS no catálogo local.") +
            " O fabricante pode ter uma versão mais recente.";
    }
}
