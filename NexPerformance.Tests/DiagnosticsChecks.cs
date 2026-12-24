using System.Linq;
using ResetExplode;

/// <summary>Testes do motor de diagnóstico (PcDiagnostics): detecções puras de RAM e inicialização.</summary>
static class DiagnosticsChecks
{
    private static MemoryModuleReading Mod(int running, int rated, int part, string? channel) =>
        new(8L * 1024 * 1024 * 1024, running, rated, part, channel);

    public static void Run(Action<bool, string> check)
    {
        check(PcDiagnostics.SpeedFromPartNumber("CMK32GX5M2B6000C30") == 6000
              && PcDiagnostics.SpeedFromPartNumber("F5-6000J3038F16GX2") == 6000
              && PcDiagnostics.SpeedFromPartNumber("sem velocidade aqui") == 0 && PcDiagnostics.SpeedFromPartNumber(null) == 0,
            "Diagnóstico: a velocidade do kit sai do part number (6000), ou 0 quando não há");
        check(PcDiagnostics.ChannelFromLocator("DIMM_A2") == "A" && PcDiagnostics.ChannelFromLocator("ChannelB") == "B"
              && PcDiagnostics.ChannelFromLocator("") == null && PcDiagnostics.ChannelFromLocator(null) == null,
            "Diagnóstico: o canal sai do nome do slot (DIMM_A2 → A), ou null");

        var oneStick = PcDiagnostics.AnalyzeMemory(new[] { Mod(2400, 3200, 3200, "A") }).ToList();
        check(oneStick.Any(f => f.Id == "ram-single-channel" && f.Severity == DiagnosticSeverity.Critical && f.Fix == DiagnosticFix.Guide),
            "Diagnóstico: um pente só vira achado crítico de single-channel (com passo a passo)");

        var sameChannel = PcDiagnostics.AnalyzeMemory(new[] { Mod(6000, 6000, 6000, "A"), Mod(6000, 6000, 6000, "A") }).ToList();
        var dualChannel = PcDiagnostics.AnalyzeMemory(new[] { Mod(6000, 6000, 6000, "A"), Mod(6000, 6000, 6000, "B") }).ToList();
        check(sameChannel.Any(f => f.Id == "ram-single-channel") && !dualChannel.Any(f => f.Id == "ram-single-channel"),
            "Diagnóstico: dois pentes no mesmo canal acusam single-channel; em canais diferentes, não");

        var xmpOff = PcDiagnostics.AnalyzeMemory(new[] { Mod(2133, 2133, 3200, "A"), Mod(2133, 2133, 3200, "B") }).ToList();
        var xmpOn = PcDiagnostics.AnalyzeMemory(new[] { Mod(3200, 3200, 3200, "A"), Mod(3200, 3200, 3200, "B") }).ToList();
        check(xmpOff.Any(f => f.Id == "ram-xmp-off" && f.Severity == DiagnosticSeverity.Warning) && !xmpOn.Any(f => f.Id == "ram-xmp-off"),
            "Diagnóstico: RAM abaixo da velocidade do part number acusa XMP/EXPO desligado; na velocidade certa, não");

        check(PcDiagnostics.AnalyzeStartup(12).Any(f => f.Id == "startup-heavy" && f.Fix == DiagnosticFix.AutoFix)
              && !PcDiagnostics.AnalyzeStartup(3).Any(),
            "Diagnóstico: muitos programas no boot viram achado auto-corrigível; poucos, nada");

        check(HardwareNames.IsIntegratedGpu("Intel(R) Iris(R) Xe Graphics") && HardwareNames.IsIntegratedGpu("Intel(R) UHD Graphics 770")
              && HardwareNames.IsIntegratedGpu("Intel(R) HD Graphics 620") && HardwareNames.IsIntegratedGpu("AMD Radeon(TM) Graphics")
              && HardwareNames.IsIntegratedGpu("AMD Radeon 780M Graphics") && HardwareNames.IsIntegratedGpu("Intel(R) Arc(TM) Graphics")
              && !HardwareNames.IsIntegratedGpu("NVIDIA GeForce RTX 4060") && !HardwareNames.IsIntegratedGpu("AMD Radeon RX 7800 XT")
              && !HardwareNames.IsIntegratedGpu("Intel(R) Arc(TM) B580 Graphics") && !HardwareNames.IsIntegratedGpu("")
              && !HardwareNames.IsIntegratedGpu(null),
            "Dashboard: GPU integrada é reconhecida pelo nome (Iris/UHD/Radeon Graphics); placa dedicada ou nome vazio, não");

        {
            var t0 = new System.DateTime(2026, 12, 3, 9, 0, 0);
            var h = HealthHistory.Add(System.Array.Empty<HealthHistory.Sample>(), t0, 72);
            var same = HealthHistory.Add(h, t0.AddHours(1), 72);        // mesma nota, 1 h depois: não guarda
            var changed = HealthHistory.Add(h, t0.AddHours(1), 80);     // nota mudou: guarda
            var later = HealthHistory.Add(h, t0.AddHours(7), 72);       // mesma nota, 7 h depois: guarda
            var bad = HealthHistory.Add(h, t0.AddHours(8), 140);        // fora de 0–100: ignora
            var many = System.Linq.Enumerable.Range(0, 40).Aggregate((System.Collections.Generic.IReadOnlyList<HealthHistory.Sample>)System.Array.Empty<HealthHistory.Sample>(),
                (acc, i) => HealthHistory.Add(acc, t0.AddMinutes(i), i % 2 == 0 ? 60 : 61));
            var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"saude-{System.Guid.NewGuid():N}.json");
            HealthHistory.Save(changed, file);
            var back = HealthHistory.Load(file);
            System.IO.File.Delete(file);
            check(h.Count == 1 && ReferenceEquals(same, h) && changed.Count == 2 && later.Count == 2 && ReferenceEquals(bad, h)
                  && many.Count == HealthHistory.MaxSamples && many[^1].Score == 61
                  && back.Count == 2 && back[1].Score == 80 && HealthHistory.Load(file).Count == 0,
                "Saúde geral: histórico guarda só nota medida (mudou ou 6 h), ignora fora de 0–100, mantém 30 e volta igual do disco");
        }

        {
            check(DashNetwork.PingWord(2) == "Excelente" && DashNetwork.PingWord(150) == "Alto",
                "Faixa do Dashboard: ping em palavras");
        }

        {
            var plan30 = HermesPlans.All.Single(p => p.Days == 30);
            var plan90 = HermesPlans.All.Single(p => p.Days == 90);
            var plan180 = HermesPlans.All.Single(p => p.Days == 180);
            var plan360 = HermesPlans.All.Single(p => p.Months == 12);
            var url = HermesPlans.CheckoutUrl(plan360, PaymentMethodChoice.Pix);
            check(HermesPlans.Money(27990) == "R$ 279,90" && HermesPlans.Money(2190) == "R$ 21,90"
                  && plan90.MonthlyCents == 2997 && plan180.MonthlyCents == 2665 && plan360.MonthlyCents == 2333
                  && HermesPlans.SavingsPercent(plan30) == 0 && HermesPlans.SavingsPercent(plan90) == 13
                  && HermesPlans.SavingsPercent(plan180) == 23 && HermesPlans.SavingsPercent(plan360) == 33
                  && HermesPlans.All.Count(p => p.BestValue) == 1 && plan360.BestValue
                  && HermesPlans.Default == plan30
                  && HermesPlans.Max(new DateTime(2027, 2, 11, 2, 59, 0, DateTimeKind.Utc)).PriceCents == 38000
                  && HermesPlans.Max(new DateTime(2027, 2, 11, 3, 0, 0, DateTimeKind.Utc)).PriceCents == 83000
                  && HermesPlans.SavingsPercent(HermesPlans.Max(DateTime.UtcNow)) == 0
                  && url == "https://blackholecup.com.br/loja?produto=hermes-1-ano&pagamento=pix"
                  && HermesPlans.CheckoutUrl(plan30, PaymentMethodChoice.Card).EndsWith("pagamento=cartao")
                  && HermesPlans.PayButtonText(plan30, PaymentMethodChoice.Pix) == "PAGAR COM PIX · R$ 34,58",
                "Planos: preço em centavos, valor por mês calculado (1 ano = R$ 23,33/mês, não 23,01), economia sobre o mensal, " +
                "link da loja só com produto e forma de pagamento");
        }

        {
            AntiCheatInput Pc(int? tpm = 2, bool? sb = true, bool? ts = false, bool? dbg = false, int? uns = 0,
                AntiCheatPresence vg = AntiCheatPresence.NotInstalled, AntiCheatPresence eac = AntiCheatPresence.NotInstalled) =>
                new(tpm, sb, true, ts, dbg, false, false, uns, (uns ?? 0) > 0 ? new[] { "Driver X" } : Array.Empty<string>(),
                    vg, eac, AntiCheatPresence.NotInstalled, AntiCheatPresence.NotInstalled);
            var acReady = AntiCheatRules.Evaluate(Pc(vg: AntiCheatPresence.Running, eac: AntiCheatPresence.Installed));
            var acNoSb = AntiCheatRules.Evaluate(Pc(sb: false));
            var acTest = AntiCheatRules.Evaluate(Pc(ts: true));
            var acVg = AntiCheatRules.Evaluate(Pc(vg: AntiCheatRules.VanguardFrom(true, false, true)));
            var acUnread = AntiCheatRules.Evaluate(Pc(tpm: null, sb: null, ts: null, dbg: null, uns: null));
            var acHvci = acReady.System.Single(x => x.Id == "ac-hvci");
            check(acReady.Score == 100 && acReady.Status == "Pronto"
                  && acNoSb.Status == "Pode bloquear jogos" && acNoSb.Score < 100 && acNoSb.Summary.Contains("Secure Boot")
                  && acTest.Status == "Pode bloquear jogos" && acTest.Summary.Contains("modo de teste")
                  && acTest.System.Single(x => x.Id == "ac-testmode").HowTo!.Contains("bcdedit /set testsigning off")
                  && acVg.Status == "Pode melhorar" && acVg.Summary.Contains("reinicie")
                  && acUnread.Score == null && acUnread.Status == "Não lido" && acUnread.System.Count(x => x.Level == AntiCheatLevel.Unread) == 4
                  && acHvci.Max == 0 && acHvci.Level == AntiCheatLevel.Info
                  && AntiCheatRules.ParseStartOptions(" NOEXECUTE=OPTIN  TESTSIGNING  NODEBUG") == (true, false)
                  && AntiCheatRules.ParseStartOptions(" NOEXECUTE=OPTIN  NODEBUG") == (false, false)
                  && AntiCheatRules.ParseStartOptions(" DEBUG  DEBUGPORT=COM1") == (false, true)
                  && AntiCheatRules.VanguardFrom(false, false, false) == AntiCheatPresence.NotInstalled
                  && DiagnosticShortcuts.For(AntiCheatRules.ToFinding(acHvci))?.File == "windowsdefender://coreisolation",
                "Anti-Cheat: Secure Boot/TPM/modo de teste bloqueiam; vgk parado pede reinício; EAC parado é normal; " +
                "Integridade de Memória só informa; o que não foi lido fica fora da nota; NODEBUG não conta como DEBUG");

            var fixReady = AntiCheatFixPlan.From(acReady);
            var fixTest = AntiCheatFixPlan.From(acTest);
            var fixSb = AntiCheatFixPlan.From(acNoSb);
            var fixVg = AntiCheatFixPlan.From(acVg);
            var fixDrivers = AntiCheatFixPlan.From(AntiCheatRules.Evaluate(Pc(uns: 2)));
            var fixUnread = AntiCheatFixPlan.From(acUnread);
            check(fixReady.IsEmpty && fixReady.ButtonText.StartsWith("TUDO ATIVADO")
                  && fixTest.TurnOffTestMode && fixTest.NeedsRestart && !fixTest.NeedsFirmware && fixTest.ButtonText == "ATIVAR O QUE ESTÁ DESLIGADO"
                  && fixSb.NeedsFirmware && !fixSb.TurnOffTestMode && fixSb.Manual.Single().Contains("Secure Boot") && !fixSb.Manual[0].Contains("TPM")
                  && fixSb.ConfirmText().Contains("BIOS")
                  && fixVg.NeedsRestart && !fixVg.NeedsFirmware && !fixVg.TurnOffTestMode
                  && !fixDrivers.HasAction && fixDrivers.Manual.Count == 1 && !fixDrivers.IsEmpty
                  && fixUnread.IsEmpty,
                "Corrigir tudo: modo de teste é desligado pelo app; TPM/Secure Boot reiniciam na BIOS com o passo a fazer lá; " +
                "Vanguard só pede reinício; driver sem assinatura vira passo manual; nada lido = nada a corrigir");
        }

        {
            DiagnosticFinding F(string id, string detail = "") =>
                new(id, "t", detail, DiagnosticSeverity.Warning, DiagnosticFix.Guide, "1) Clique no botão abaixo. 2) Desligue. 3) OK.");
            var steps = DiagnosticShortcuts.Steps("1) Clique no botão abaixo. 2) Desligue \"X\". 3) Clique em OK.");
            // AMD (dono, 14 Dez): página do MODELO com o instalador completo; integrada pelo processador; antiga cai na página geral.
            const string amdBase = "https://www.amd.com/pt/support/downloads/drivers.html/";
            check(AmdDriverPage.ProductUrl("AMD Radeon RX 7900 XTX", null) == amdBase + "graphics/radeon-rx/radeon-rx-7000-series/amd-radeon-rx-7900-xtx.html"
                  && AmdDriverPage.ProductUrl("AMD Radeon RX 6600", "AMD Ryzen 5 5600X") == amdBase + "graphics/radeon-rx/radeon-rx-6000-series/amd-radeon-rx-6600.html"
                  && AmdDriverPage.ProductUrl("AMD Radeon(TM) Graphics", "AMD Ryzen 5 5600GT with Radeon Graphics         ") == amdBase + "processors/ryzen/ryzen-5000-series/amd-ryzen-5-5600gt.html"
                  && AmdDriverPage.ProductUrl("AMD Radeon 780M Graphics", "AMD Ryzen 7 8845HS w/ Radeon 780M Graphics") == amdBase + "processors/ryzen/ryzen-8000-series/amd-ryzen-7-8845hs.html"
                  && AmdDriverPage.ProductUrl("Radeon RX 580 Series", "AMD Ryzen 5 3600") is null
                  && AmdDriverPage.ProductUrl("AMD Radeon(TM) Graphics", "AMD Ryzen 5 PRO 5650G") is null
                  && AmdDriverPage.ProductUrl("AMD Radeon(TM) Graphics", "Intel Core i5") is null,
                "AMD: link da página do modelo (instalador completo) só para famílias conferidas; o resto vai para a página geral");
            DiagnosticShortcuts.CpuName = () => "AMD Ryzen 5 5600GT with Radeon Graphics";
            var amdApu = DiagnosticShortcuts.For(F("gpu-old-driver", "AMD Radeon(TM) Graphics"))!;
            DiagnosticShortcuts.CpuName = () => "AMD Ryzen 5 PRO 5650G";
            var amdOther = DiagnosticShortcuts.For(F("gpu-old-driver", "AMD Radeon(TM) Graphics"))!;
            check(amdApu.ButtonText == "BAIXAR DRIVER COMPLETO DA AMD" && amdApu.File.EndsWith("amd-ryzen-5-5600gt.html")
                  && DiagnosticShortcuts.StartInfo(amdApu).ArgumentList.Last().EndsWith("amd-ryzen-5-5600gt.html")
                  && amdOther.File == AmdDriverPage.Generic,
                "Vídeo integrado AMD abre a página do processador; sem modelo conhecido, a página geral");
            var oneLine = DiagnosticShortcuts.Steps("Troque o pente de RAM.");
            var keyboardGuide = DiagnosticShortcuts.KeyboardGuide;
            var stepsKb = DiagnosticShortcuts.Steps(keyboardGuide.HowTo);
            check(stepsKb.Count == 5 && stepsKb[0].Contains("pincel") &&
                DiagnosticShortcuts.For(keyboardGuide) is { File: "devmgmt.msc", Arguments: "" },
                "Keyboard guide starts with cleaning and only opens Device Manager");
            var micGuide = DiagnosticShortcuts.MicrophoneGuide;
            check(DiagnosticShortcuts.Steps(micGuide.HowTo).Count == 4 &&
                DiagnosticShortcuts.For(micGuide) is { File: "devmgmt.msc", Arguments: "" },
                "Microphone guide has four manual steps and only opens Device Manager");
            check(DiagnosticShortcuts.For(F("mouse-acceleration"))?.Command == "control.exe main.cpl,,2"
                  && DiagnosticShortcuts.For(F("keyboard-accessibility-hotkeys"))?.Command == "ms-settings:easeofaccess-keyboard"
                  && DiagnosticShortcuts.For(F("devices-error"))?.File == "devmgmt.msc"
                  && DiagnosticShortcuts.For(F("stability-bsod"))?.Command == "perfmon.exe /rel"
                  && DiagnosticShortcuts.For(F("gpu-old-driver", "NVIDIA GeForce RTX 3060"))!.File.Contains("nvidia.com")
                  && DiagnosticShortcuts.For(F("gpu-old-driver", "AMD Radeon RX 6600"))!.File.Contains("amd.com")
                  && DiagnosticShortcuts.For(F("gpu-old-driver", "Placa X"))!.File.StartsWith("ms-settings:")
                  && DiagnosticShortcuts.For(F("ram-below-rated")) is null
                  && steps.Count == 3 && steps[0] == "Clique no botão abaixo." && steps[2] == "Clique em OK."
                  && oneLine.Count == 1 && DiagnosticShortcuts.Steps(null).Count == 0,
                "Como resolver: cada achado abre a tela certa do Windows (comando mostrado); RAM/BIOS sem atalho; passos 1) 2) 3) viram linhas");
        }

        {
            int measured = 0;
            var lat = new System.Collections.Generic.Dictionary<string, double?> { ["cloudflare"] = 20, ["google"] = 9, ["quad9"] = null, ["inventado"] = 1 };
            System.Collections.Generic.IReadOnlyDictionary<string, double?> Measure() { measured++; return lat; }
            var chosen = NexDnsOptimizationEngine.ChooseProvider("quad9", Measure);
            var auto = NexDnsOptimizationEngine.ChooseProvider(null, Measure);
            var bad = NexDnsOptimizationEngine.ChooseProvider("inventado", Measure);
            var none = NexDnsOptimizationEngine.ChooseProvider(null, () => new System.Collections.Generic.Dictionary<string, double?> { ["google"] = null });
            check(chosen == "quad9" && auto == "google" && bad == "google" && measured == 2 && none is null,
                "DNS: o escolhido no cartão vale sem medir; Automático (ou escolha inválida) mede e usa o mais rápido; nada respondeu = nulo");
        }

        {
            // Estabilidade: diz o período real; 0 eventos = conferido (Good), nunca "estável há 30 dias" com 15 h de log.
            var ok = PcDiagnostics.AnalyzeStability(new StabilityReading(TimeSpan.FromHours(15), 0, 0, 0)).Single();
            var bad = PcDiagnostics.AnalyzeStability(new StabilityReading(TimeSpan.FromDays(30), 3, 1, 2)).ToList();
            var unread = PcDiagnostics.AnalyzeStability(null).Single();
            check(ok.Severity == DiagnosticSeverity.Good && ok.Detail.Contains("15 horas") && ok.Detail.Contains("histórico curto")
                  && bad.Count == 3 && bad.Single(f => f.Id == "stability-bsod").Severity == DiagnosticSeverity.Critical
                  && bad.Single(f => f.Id == "stability-shutdown").Title == "1 desligamento inesperado"
                  && unread.Severity == DiagnosticSeverity.Good && unread.Id == "stability-unread",
                "Diagnóstico: telas azuis/desligamentos/WHEA com o período real do histórico; sem log = 'não lido', não 'tudo certo'");

            // Dispositivos: desativado (22) e desconectado (45) não contam; 28 = sem driver.
            var dev = PcDiagnostics.AnalyzeDevices(new[] { new DeviceProblem("Wi-Fi X", 28), new DeviceProblem("Velho", 22), new DeviceProblem("USB", 45) }).Single();
            var devOk = PcDiagnostics.AnalyzeDevices(new[] { new DeviceProblem("Velho", 22) }).Single();
            check(dev.Title == "1 dispositivo com problema" && dev.Detail.Contains("sem driver") && devOk.Severity == DiagnosticSeverity.Good
                  && !PcDiagnostics.AnalyzeDevices(null).Any(),
                "Diagnóstico: dispositivos com erro contam só os reais (desativado/desconectado ficam fora)");

            // Rede: driver da Microsoft numa placa Realtek = genérico; do fabricante = conferido.
            var generic = PcDiagnostics.AnalyzeNetwork(new NetworkDriverReading("Realtek PCIe GbE", false, "Microsoft", "10.1")).Single();
            var vendor = PcDiagnostics.AnalyzeNetwork(new NetworkDriverReading("Realtek RTL8852BE Wi-Fi", true, "Realtek Semiconductor Corp.", "6001.16")).Single();
            check(generic.Id == "network-generic-driver" && vendor.Severity == DiagnosticSeverity.Good && vendor.Detail.Contains("Wi-Fi"),
                "Diagnóstico: driver genérico da Microsoft na placa de rede vira aviso; o do fabricante, conferido");

            // Monitor: 60 de 144 Hz avisa; no máximo, conferido; sem leitura, nada.
            var low = PcDiagnostics.AnalyzeMonitor(new MonitorReading(1920, 1080, 60, 144)).Single();
            var max = PcDiagnostics.AnalyzeMonitor(new MonitorReading(1920, 1080, 144, 144)).Single();
            var near = PcDiagnostics.AnalyzeMonitor(new MonitorReading(1920, 1080, 59, 60)).Single();
            check(low.Id == "monitor-low-hz" && low.Detail.Contains("144") && max.Severity == DiagnosticSeverity.Good
                  && near.Severity == DiagnosticSeverity.Good && !PcDiagnostics.AnalyzeMonitor(new MonitorReading(0, 0, 0, 0)).Any(),
                "Diagnóstico: monitor abaixo do Hz máximo na mesma resolução avisa (59/60 não)");

            // TPM/Secure Boot: avisa, mas não desconta da nota; conferido quando os dois estão ok.
            var sec = PcDiagnostics.AnalyzeSecurity(new SecurityReading(0, false)).Single();
            var secOk = PcDiagnostics.AnalyzeSecurity(new SecurityReading(2, true)).Single();
            var withSec = PcDiagnostics.ScoreHealth(true, new[] { sec, secOk, ok });
            check(!sec.Scored && sec.Detail.Contains("TPM não encontrado") && secOk.Severity == DiagnosticSeverity.Good
                  && withSec.Now == 100 && !PcDiagnostics.AnalyzeSecurity(new SecurityReading(null, null)).Any(),
                "Diagnóstico: TPM/Secure Boot e itens conferidos não mexem na nota");
        }

        {
            var now = new System.DateTime(2026, 12, 3);
            var gpu = PcDiagnostics.AnalyzeGpuDrivers(new[]
            {
                new GpuDriverReading("NVIDIA GeForce RTX 3060", "32.0.15.6094", new System.DateTime(2025, 3, 10), false),
                new GpuDriverReading("Intel(R) Iris(R) Xe Graphics", "32.0.101.7088", new System.DateTime(2026, 6, 16), false),
                new GpuDriverReading("Adaptador de Vídeo Básico da Microsoft", null, null, true),
            }, now).ToList();
            check(gpu[0].Id == "gpu-old-driver" && gpu[0].Detail.Contains("10 Mar 2025")
                  && gpu[1].Severity == DiagnosticSeverity.Good && gpu[1].Detail.Contains("16 Jun 2026")
                  && gpu[2].Id == "gpu-no-driver" && gpu[2].Severity == DiagnosticSeverity.Critical,
                "Diagnóstico: driver de vídeo com mais de 6 meses avisa, adaptador básico é crítico, recente é conferido");

            // Compressão de vídeo na placa (14 Dez 2026): conferido quando existe; sem ela, o motivo certo e sem descontar nota.
            var rtx = new[] { new GpuDriverReading("NVIDIA GeForce RTX 3060", "32.0", null, false) };
            var encOk = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(true, "Intel(R) Core(TM) i5-12400F"), rtx).Single();
            var encNone = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(null, null), rtx).ToList();
            var encBasic = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(false, null),
                new[] { new GpuDriverReading("Adaptador de Vídeo Básico da Microsoft", null, null, true) }).Single();
            var encGt = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(false, "AMD Ryzen 5 5600"),
                new[] { new GpuDriverReading("NVIDIA GeForce GT 1030", "32.0", null, false) }).Single();
            var encIgpuOff = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(false, "12th Gen Intel(R) Core(TM) i5-12400"), rtx).Single();
            var encF = PcDiagnostics.AnalyzeVideoEncoder(new VideoEncoderReading(false, "12th Gen Intel(R) Core(TM) i5-12400F"), rtx).Single();
            check(encOk.Severity == DiagnosticSeverity.Good && encNone.Count == 0
                  && encBasic.Id == "video-encoder-missing" && encBasic.Detail.Contains("sem driver") && !encBasic.Scored
                  && encGt.Detail.Contains("GT 1030") && encGt.Detail.Contains("NVENC")
                  && encIgpuOff.Detail.Contains("desligado") && encIgpuOff.HowTo!.Contains("BIOS")
                  && encF.Detail.Contains("driver de vídeo com problema")
                  && PcDiagnostics.IntelHasGraphics("Intel(R) Core(TM) Ultra 7 265K") && !PcDiagnostics.IntelHasGraphics("Intel(R) Core(TM) Ultra 7 265KF")
                  && !PcDiagnostics.IntelHasGraphics("AMD Ryzen 7 7800X3D"),
                "Diagnóstico: sem compressão de vídeo explica o motivo (sem driver, GT 1030, Intel integrado desligado, driver) e não desconta nota");

            var accel = PcDiagnostics.AnalyzeInput(new InputReading(true, false, true, false)).ToList();
            var inputOk = PcDiagnostics.AnalyzeInput(new InputReading(false, false, false, false)).Single();
            check(accel.Any(f => f.Id == "mouse-acceleration" && !f.Scored)
                  && accel.Any(f => f.Id == "keyboard-accessibility-hotkeys" && f.Detail.Contains("Shift 5 vezes"))
                  && inputOk.Id == "input-ok" && !PcDiagnostics.AnalyzeInput(null).Any()
                  && PcDiagnostics.ScoreHealth(true, accel).Now == 100,
                "Diagnóstico: aceleração do mouse e atalhos de acessibilidade avisam sem mexer na nota");
        }

        {
            var none = GpuDriverReset.MustClose(null, new[] { "explorer.exe", "Discord", "vgc.exe" });
            var all = GpuDriverReset.MustClose("VALORANT", new[] { "obs64.exe", "RiotClientServices.exe", "chrome" });
            var obsOnly = GpuDriverReset.MustClose("", new[] { "OBS64" });
            check(none.Count == 0
                  && all.SequenceEqual(new[] { "VALORANT", "OBS", "Riot Client" })
                  && obsOnly.SequenceEqual(new[] { "OBS" })
                  && GpuDriverReset.CloseFirstText(all).StartsWith("Feche VALORANT, OBS e Riot Client primeiro")
                  && GpuDriverReset.CloseFirstText(obsOnly).StartsWith("Feche OBS primeiro"),
                "Modo de Jogo (reinicia o vídeo no fim): pede para fechar jogo, OBS e Riot Client antes; Vanguard e o resto não travam");
        }

        check(UiScale.ForWindow(1440, 900) == 1 && UiScale.ForWindow(1800, 900) == 1 && UiScale.ForWindow(1152, 720) == 0.8
              && UiScale.ForWindow(800, 500) == UiScale.Min && UiScale.ForWindow(3840, 2400) == UiScale.Max && UiScale.ForWindow(0, 900) == 1
              && UiScale.FitToHeight(1, 900, 1000) == 0.9 && UiScale.FitToHeight(0.9, 900, 800, 1.2) > 1.0
              && UiScale.FitToHeight(0.9, 900, 800, 0.95) == 0.95 && UiScale.FitToHeight(1, 1000, 985) == 1
              && UiScale.FitToHeight(0.75, 500, 1000) == UiScale.Min && UiScale.FitToHeight(1, 0, 1000) == 1,
            "Tela: escala segue o lado mais apertado da janela (0,72–1,30); Dashboard encolhe se não cabe e cresce se sobra espaço");

        {
            var (w1, h1) = UiScale.StartSize(1920, 1032);   // Full HD com barra de tarefas
            var (w2, h2) = UiScale.StartSize(1366, 728);    // notebook pequeno
            var (w3, h3) = UiScale.StartSize(3440, 1400);   // ultrawide
            check(w1 is > 1600 and <= 1904 && h1 is > 900 and <= 1016 && w2 <= 1350 && h2 <= 712 && w3 <= h3 * 1.9 + 1,
                "Tela: janela abre proporcional à área de trabalho do monitor, sem passar das bordas nem esticar no ultrawide");
        }

        check(PcDiagnostics.AnalyzeMemory(null).Any() == false && PcDiagnostics.AnalyzeMemory(System.Array.Empty<MemoryModuleReading>()).Any() == false,
            "Diagnóstico: sem leitura de memória, nenhum achado (sem falso alarme)");

        // ---- Nota do PC (ScoreHealth): honesta, "depois" só com o que o app entrega ----
        var clean = PcDiagnostics.ScoreHealth(optimizationApplied: true, System.Array.Empty<DiagnosticFinding>());
        check(clean.Now == 100 && clean.Potential == 100 && clean.Band == PcDiagnostics.HealthBand.Great && clean.AppActions == 0,
            "Nota: PC otimizado e sem achados tira 100 (Ótimo), sem ações pendentes");

        var fresh = PcDiagnostics.ScoreHealth(optimizationApplied: false, System.Array.Empty<DiagnosticFinding>());
        check(fresh.Now == 75 && fresh.Potential == 100 && fresh.AppActions == 1,
            "Nota: só falta otimizar → 75 agora, 100 depois, 1 ação do app");

        var startup = new DiagnosticFinding("startup-heavy", "t", "d", DiagnosticSeverity.Warning, DiagnosticFix.AutoFix);
        var single = new DiagnosticFinding("ram-single-channel", "t", "d", DiagnosticSeverity.Critical, DiagnosticFix.Guide);
        var xmp = new DiagnosticFinding("ram-xmp-off", "t", "d", DiagnosticSeverity.Warning, DiagnosticFix.Guide);
        var messy = PcDiagnostics.ScoreHealth(optimizationApplied: false, new[] { single, xmp, startup });
        check(messy.Now == 41 && messy.Potential == 74 && messy.Band == PcDiagnostics.HealthBand.Weak && messy.AppActions == 2,
            "Nota: PC ruim → 41 (Fraco); o app leva a 74 (otimizar + inicialização), hardware/BIOS fica fora do 'depois'");

        var onlyHardware = PcDiagnostics.ScoreHealth(optimizationApplied: true, new[] { single });
        check(onlyHardware.Now == 82 && onlyHardware.Potential == 82 && onlyHardware.AppActions == 0,
            "Nota: já otimizado, só sobra hardware (Guide) → o app não promete ganho (agora == depois)");
    }
}
