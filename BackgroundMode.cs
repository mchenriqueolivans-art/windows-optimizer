namespace HIDRA;

/// <summary>
/// Modo leve (pedido do dono, 3 Dez 2026): com a janela minimizada ou só na bandeja, o Hermes não pode pesar no PC
/// de quem está jogando. Aqui ficam só as decisões (testáveis); as chamadas ao Windows estão em <see cref="ProcessQos"/>.
///
/// O que o modo leve faz, tudo no PRÓPRIO processo do Hermes (nunca em outro programa):
/// - para as animações (o anel do Modo de Jogo na barra lateral era o que ainda gastava CPU escondido);
/// - pede ao Windows o modo de eficiência (EcoQoS + prioridade baixa), o mesmo da folhinha verde do Gerenciador de Tarefas;
/// - devolve a memória que a janela não está usando (coleta + corte do próprio conjunto de trabalho).
/// O timer fino (0,5 ms) e a Manutenção Programada continuam valendo.
/// </summary>
public static class BackgroundModeRules
{
    /// <summary>Leve quando ninguém está olhando a janela e nada que mexe no Windows está rodando.</summary>
    public static bool ShouldBeLight(bool hidden, bool minimized, bool busy) => (hidden || minimized) && !busy;

    /// <summary>Animações só com a janela à vista (nem minimizada, nem na bandeja).</summary>
    public static bool ShouldAnimate(bool hidden, bool minimized) => !hidden && !minimized;

    /// <summary>Espera antes de devolver a memória: minimizar e voltar logo em seguida não deve custar nada.</summary>
    public static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(3);
}

/// <summary>
/// Quem desenha a janela. Pela placa de vídeo, só o driver dela ocupa mais de 100 MB de RAM dentro do app e disputa a
/// placa com o jogo. As telas são quase paradas: até 2560 x 1440 o processador desenha com a mesma fluidez (medido em
/// 25 Dez 2026). Acima disso são pixels demais, e a placa continua sendo usada.
/// </summary>
public static class RenderPolicy
{
    public const long MaxSoftwarePixels = 2560L * 1440;

    public static bool UseSoftware(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= MaxSoftwarePixels;
}
