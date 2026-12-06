using System.IO;

namespace ResetExplode;

public partial class MainWindow
{
    // O cartão "LIMPEZA REVERSÍVEL" saiu da página Otimizar (META do dono, 22 Nov 2026): não há mais lista,
    // quarentena manual nem escolha de snapshot na tela. O motor (NexCleanQuarantineEngine) continua intacto.
    // Estes campos ficam sem tela, como ponto de ligação para quando o botão 1 passar a rodar a limpeza;
    // _cleanBusy continua na trava única de operações.
#pragma warning disable CS0414, CS0649, IDE0052
    private readonly NexCleanQuarantineEngine _cleanEngine = new(Path.Combine(AppSettings.Folder, "quarantine", "clean"));
    private bool _cleanBusy;
#pragma warning restore CS0414, CS0649, IDE0052
}
