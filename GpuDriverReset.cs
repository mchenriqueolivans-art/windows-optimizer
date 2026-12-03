using System.Runtime.InteropServices;

namespace ResetExplode;

/// <summary>
/// "Reiniciar vídeo" (pedido do dono, 3 Dez 2026, ideia vista no relatório do P3ninha): pede ao Windows o atalho
/// Win + Ctrl + Shift + B, que reinicia o driver de vídeo (a tela pisca preta por um ou dois segundos). Não desinstala nem
/// troca driver, não mexe no registro. É uma ação separada, fora do Modo de Jogo, e não roda com jogo aberto ou com o
/// OBS gravando/transmitindo. O Windows não devolve confirmação: o resultado é dito como pedido enviado, nunca como "corrigido".
/// </summary>
public static class GpuDriverReset
{
    public enum Block { None, GameRunning, Recording, Busy }

    /// <summary>Se pode pedir agora e, se não, por quê (regra pura, testada sem Windows).</summary>
    public static Block Check(bool otherOperationRunning, bool gameRunning, DetectionState obs) =>
        otherOperationRunning ? Block.Busy
        : gameRunning ? Block.GameRunning
        : obs == DetectionState.Yes ? Block.Recording
        : Block.None;

    public static string Reason(Block block) => block switch
    {
        Block.GameRunning => "Feche o jogo antes. Reiniciar o vídeo com o jogo aberto pode derrubar o jogo.",
        Block.Recording => "O OBS está gravando ou transmitindo. Pare antes, porque a tela pisca e a captura pode cair.",
        Block.Busy => "Espere a operação em andamento terminar.",
        _ => "",
    };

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
