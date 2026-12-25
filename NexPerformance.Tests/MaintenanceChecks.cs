using System.Linq;
using ResetExplode;

/// <summary>Testes da Manutenção Programada: horários, atraso (PC desligado), textos e histórico.</summary>
static class MaintenanceChecks
{
    public static void Run(Action<bool, string> check)
    {
        // Qui, 3 Dez 2026, 15:00.
        var wed = new DateTime(2026, 12, 3, 15, 0, 0);
        var weekly = new MaintenanceSettings { Enabled = true, Frequency = MaintenanceFrequency.Weekly, Day = DayOfWeek.Sunday, Hour = 20 };
        check(MaintenanceRules.LastSlot(weekly, wed) == new DateTime(2026, 11, 29, 20, 0, 0)
              && MaintenanceRules.NextSlot(weekly, wed) == new DateTime(2026, 12, 6, 20, 0, 0),
            "Manutenção: semanal no domingo 20h — último 29 Nov, próximo 6 Dez");

        var sundayEarly = new DateTime(2026, 12, 6, 19, 59, 0);
        check(MaintenanceRules.LastSlot(weekly, sundayEarly) == new DateTime(2026, 11, 29, 20, 0, 0)
              && MaintenanceRules.LastSlot(weekly, new DateTime(2026, 12, 6, 20, 0, 0)) == new DateTime(2026, 12, 6, 20, 0, 0),
            "Manutenção: no próprio domingo, antes das 20h ainda vale a semana passada; às 20h vira hoje");

        var daily = new MaintenanceSettings { Enabled = true, Frequency = MaintenanceFrequency.Daily, Hour = 9 };
        check(MaintenanceRules.LastSlot(daily, new DateTime(2026, 12, 3, 8, 0, 0)) == new DateTime(2026, 12, 2, 9, 0, 0)
              && MaintenanceRules.NextSlot(daily, new DateTime(2026, 12, 3, 8, 0, 0)) == new DateTime(2026, 12, 3, 9, 0, 0),
            "Manutenção: diária às 9h — às 8h o próximo é hoje às 9h");

        var monthly = new MaintenanceSettings { Enabled = true, Frequency = MaintenanceFrequency.Monthly, Hour = 14 };
        check(MaintenanceRules.LastSlot(monthly, wed) == new DateTime(2026, 12, 1, 14, 0, 0)
              && MaintenanceRules.NextSlot(monthly, wed) == new DateTime(2027, 1, 1, 14, 0, 0)
              && MaintenanceRules.LastSlot(monthly, new DateTime(2026, 12, 1, 10, 0, 0)) == new DateTime(2026, 11, 1, 14, 0, 0),
            "Manutenção: mensal no dia 1 às 14h, virando o ano certo");

        // Atraso: ligada antes do horário e PC desligado na hora → roda ao abrir; uma vez só.
        weekly.EnabledAt = new DateTime(2026, 11, 28, 10, 0, 0);
        check(MaintenanceRules.IsDue(weekly, wed), "Manutenção: horário de domingo perdido (PC desligado) roda ao abrir");
        weekly.Record(new MaintenanceRunRecord { At = wed, Automatic = true });
        check(!MaintenanceRules.IsDue(weekly, wed.AddHours(2)), "Manutenção: depois de rodar, não roda de novo até o próximo horário");
        check(MaintenanceRules.IsDue(weekly, new DateTime(2026, 12, 6, 20, 1, 0)), "Manutenção: no próximo domingo 20h roda de novo");
        check(MaintenanceRules.WaitForGame(false, "VALORANT") && MaintenanceRules.WaitForGame(true, null)
              && !MaintenanceRules.WaitForGame(false, null) && !MaintenanceRules.WaitForGame(false, " "),
            "Manutenção: com jogo aberto ou tela cheia, espera e roda depois que o jogo fechar");
        RunningGame G(string name, string exe, bool window) => new(new ProcessSnapshot(100, name, exe, 1, window, 1, 1 << 20), name, "Steam", 80, "");
        check(MaintenanceRules.CountsAsGame(G("cs2.exe", @"D:\Steam\steamapps\common\cs2\cs2.exe", true))
              && !MaintenanceRules.CountsAsGame(G("wallpaper32.exe", @"D:\Steam\steamapps\common\wallpaper_engine\wallpaper32.exe", true))
              && !MaintenanceRules.CountsAsGame(G("cs2.exe", @"D:\Steam\steamapps\common\cs2\cs2.exe", false))
              && !MaintenanceRules.CountsAsGame(null),
            "Manutenção: Wallpaper Engine e programas sem janela não seguram a manutenção para sempre");

        var fresh = new MaintenanceSettings { Enabled = true, EnabledAt = wed, Frequency = MaintenanceFrequency.Weekly, Day = DayOfWeek.Sunday, Hour = 20 };
        check(!MaintenanceRules.IsDue(fresh, wed.AddMinutes(5)), "Manutenção: ligar agora não dispara por um horário que já passou");
        check(!MaintenanceRules.IsDue(new MaintenanceSettings { Enabled = false }, wed), "Manutenção: desligada nunca roda");
        var none = new MaintenanceSettings { Enabled = true, CleanTemp = false, FlushDns = false, HealthCheck = false };
        check(!MaintenanceRules.IsDue(none, wed), "Manutenção: sem nenhuma tarefa escolhida não roda");

        var ten = new MaintenanceSettings { Enabled = true, Frequency = MaintenanceFrequency.TenDays, Hour = 20, EnabledAt = new DateTime(2026, 12, 3, 21, 0, 0) };
        check(MaintenanceRules.NextSlot(ten, new DateTime(2026, 12, 3, 21, 5, 0)) == new DateTime(2026, 12, 13, 20, 0, 0)
              && !MaintenanceRules.IsDue(ten, new DateTime(2026, 12, 12, 23, 0, 0))
              && MaintenanceRules.IsDue(ten, new DateTime(2026, 12, 13, 20, 1, 0))
              && MaintenanceRules.ScheduleText(ten) == "A cada 10 dias às 20h",
            "Manutenção: a cada 10 dias conta a partir de quando foi ligada (ligou 3 Dez às 21h → 13 Dez às 20h)");

        check(MaintenanceRules.ScheduleText(new MaintenanceSettings()) == "Toda semana, domingo às 20h"
              && MaintenanceRules.ScheduleText(daily) == "Todo dia às 9h"
              && MaintenanceRules.ScheduleText(monthly) == "Todo mês, no dia 1 às 14h",
            "Manutenção: textos do agendamento em português simples");

        check(MaintenanceRules.WhenText(new DateTime(2026, 12, 3, 20, 0, 0), wed) == "Hoje às 20h"
              && MaintenanceRules.WhenText(new DateTime(2026, 12, 4, 9, 0, 0), wed) == "Amanhã às 9h"
              && MaintenanceRules.WhenText(new DateTime(2026, 12, 6, 20, 0, 0), wed) == "Dom, 6 Dez às 20h"
              && MaintenanceRules.WhenText(new DateTime(2027, 1, 1, 14, 0, 0), wed) == "Sex, 1 Jan 2027 às 14h",
            "Manutenção: próxima vez em data curta (Hoje / Amanhã / Dom, 6 Dez)");

        var run = new MaintenanceRunRecord
        {
            Steps =
            {
                new MaintenanceStepRecord { Task = MaintenanceTask.CleanTemp, Ok = true, Bytes = 245L * 1024 * 1024 },
                new MaintenanceStepRecord { Task = MaintenanceTask.FlushDns, Ok = false },
                new MaintenanceStepRecord { Task = MaintenanceTask.HealthCheck, Ok = true },
            },
        };
        check(MaintenanceRules.Summary(run) == "2 de 3 feitas · 245 MB liberados"
              && MaintenanceRules.Summary(new MaintenanceRunRecord()) == "Nada para fazer",
            "Manutenção: resumo conta só o que foi feito e o espaço medido");

        var history = new MaintenanceSettings();
        for (int i = 0; i < 13; i++) history.Record(new MaintenanceRunRecord { At = wed.AddDays(i) });
        check(history.History.Count == 1 && history.History[0].At == wed.AddDays(12)
              && history.LastRun == wed.AddDays(12),
            "Manutenção: o histórico mostra só a última feita");

        check(!MaintenanceRules.AllTasks.Contains(MaintenanceTask.AntiCheatCheck) &&
              MaintenanceRules.Catalog.Select(x => x.Task).SequenceEqual(MaintenanceRules.AllTasks),
            "Manutenção: apenas tarefas visíveis podem ser agendadas");
        check(MaintenanceRules.Catalog.Count == 3 && MaintenanceRules.Catalog.All(info => info.Explain.Length > 20)
              && new MaintenanceSettings().ChosenTasks().Count == 3,
            "Manutenção: três tarefas, todas explicadas e ligadas por padrão");

        const string launcher = @"C:\Program Files\HIDRA\HIDRA.exe";
        const string sid = "S-1-5-21-111-222-333-1001";
        var taskXml = AutoStart.TaskXml(launcher, sid);
        bool Rejects(string path, string user)
        {
            try { AutoStart.TaskXml(path, user); return false; }
            catch (ArgumentException) { return true; }
        }
        check(taskXml.Contains("<LogonTrigger>", StringComparison.Ordinal)
              && taskXml.Contains("<UserId>" + sid + "</UserId>", StringComparison.Ordinal)
              && taskXml.Contains("<LogonType>InteractiveToken</LogonType>", StringComparison.Ordinal)
              && taskXml.Contains("<RunLevel>HighestAvailable</RunLevel>", StringComparison.Ordinal)
              && taskXml.Contains("<Command>" + launcher + "</Command>", StringComparison.Ordinal)
              && taskXml.Contains("<Arguments>--tray</Arguments>", StringComparison.Ordinal)
              && taskXml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.Ordinal)
              && taskXml.Contains("<Priority>5</Priority>", StringComparison.Ordinal)
              && !taskXml.Contains("S-1-5-18", StringComparison.Ordinal)
              && Rejects(@"HIDRA.exe", sid) && Rejects(@"C:\x\HIDRA.Core.exe", sid) && Rejects(@"C:\x\""HIDRA.exe", sid)
              && Rejects(launcher, "S-1-5-18") && Rejects(launcher, "")
              && AutoStart.IsTrayStart(new[] { "--TRAY" }) && !AutoStart.IsTrayStart(new[] { "--install" })
              && SetupCommands.Parse(new[] { "--tray" }).Action == SetupAction.None
              && HeadlessCommands.Parse(new[] { "--tray" }) == HeadlessCommand.None
              && !Fix2Checks.Source("AutoStart.cs").Contains("key.SetValue", StringComparison.Ordinal),
            "Manutenção: abre com o Windows por tarefa de logon da própria conta (privilégio mais alto, sem limite de tempo) no lançador com --tray; chave Run só é apagada");
    }
}
