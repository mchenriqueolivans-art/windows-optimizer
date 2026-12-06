using System.IO;
using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// Reiniciar o driver de vídeo (pedido do dono, 3 Dez 2026, como no P3ninha): última etapa AUTOMÁTICA do Modo de Jogo.
/// Pede ao Windows o atalho Win + Ctrl + Shift + B (a tela pisca preta por um ou dois segundos). Não desinstala nem troca
/// driver, não mexe no registro. Como pode derrubar o jogo, a captura do OBS e o Riot Client, o Modo de Jogo só começa com
/// eles fechados (<see cref="MustClose"/>). O Windows não devolve confirmação: o resultado é dito como pedido enviado.
/// </summary>
public static class GpuDriverReset
{
    private static readonly string[] Obs = { "obs64", "obs32", "obs" };
    private static readonly string[] Riot = { "riotclientservices", "riotclientux", "riotclientuxrender" };

    /// <summary>
    /// O que precisa ser fechado antes do Modo de Jogo (regra pura, testada sem Windows): o jogo aberto, o OBS e o
    /// Riot Client. Lista vazia = pode seguir.
    /// </summary>
    public static IReadOnlyList<string> MustClose(string? runningGame, IEnumerable<string> processNames)
    {
        var names = processNames.Select(n => Path.GetFileNameWithoutExtension(n ?? "").ToLowerInvariant()).ToHashSet();
        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(runningGame)) list.Add(runningGame);
        if (names.Overlaps(Obs)) list.Add("OBS");
        if (names.Overlaps(Riot)) list.Add("Riot Client");
        return list;
    }

    /// <summary>A mensagem do aviso: o que fechar e por quê.</summary>
    public static string CloseFirstText(IReadOnlyList<string> mustClose) =>
        $"Feche {Join(mustClose)} primeiro para usar o Modo de Jogo. No fim ele reinicia o driver de vídeo " +
        "(a tela pisca 1 ou 2 segundos), e com isso aberto o jogo pode cair e a captura do OBS pode parar.";

    private static string Join(IReadOnlyList<string> items) =>
        items.Count <= 1 ? string.Concat(items) : string.Join(", ", items.Take(items.Count - 1)) + " e " + items[^1];

    /// <summary>Envia Win + Ctrl + Shift + B. Devolve false se o Windows recusou a entrada (nada foi enviado).</summary>
    public static bool Send()
    {
        ushort[] keys = { VkLeftWin, VkLeftControl, VkLeftShift, VkB };
        var inputs = new INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = Key(keys[i], up: false);
            inputs[inputs.Length - 1 - i] = Key(keys[i], up: true);
        }
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) == inputs.Length;
    }

    private const ushort VkLeftWin = 0x5B, VkLeftControl = 0xA2, VkLeftShift = 0xA0, VkB = 0x42;
    private const uint InputKeyboard = 1, KeyEventKeyUp = 0x0002, KeyEventExtended = 0x0001;

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = InputKeyboard,
        u = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = (up ? KeyEventKeyUp : 0) | (vk == VkLeftWin ? KeyEventExtended : 0),
            },
        },
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);
}
