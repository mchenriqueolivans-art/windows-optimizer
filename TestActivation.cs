namespace ResetExplode;

/// <summary>
/// Marcador local do "pagamento fake" (modo teste), guardado SELADO na pasta protegida (ativacao-teste.bhse) e preso a
/// ESTE PC: além do selo ser da máquina, o conteúdo traz o MachineId, então copiar o arquivo para outro PC não libera.
/// É só para testar o fluxo enquanto não há servidor de pagamento; em produção (chave real) ele é ignorado.
/// </summary>
public static class TestActivation
{
    public const string FileName = "ativacao-teste.bhse";
    public const string Purpose = "ativacao-teste";
    private const string Token = "liberado-no-modo-teste";

    /// <summary>Sela "liberado + MachineId" para este PC.</summary>
    public static byte[] Seal(SecureEnvelope envelope, string machineId)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrWhiteSpace(machineId) || machineId.Length > 128 || machineId.Any(char.IsControl))
            throw new ArgumentException("MachineId inválido.", nameof(machineId));
        return envelope.Seal(Purpose, Token + "\n" + machineId);
    }

    /// <summary>Verdadeiro só quando o selo é desta máquina E traz o token e o MachineId deste PC.</summary>
    public static bool IsActivated(SecureEnvelope envelope, byte[]? sealedData, string machineId)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (sealedData is null || sealedData.Length == 0) return false;
        try { return IsActivatedPayload(envelope.Open(Purpose, sealedData), machineId); }
        catch (Exception ex) when (ex is UntrustedDataException or System.Security.Cryptography.CryptographicException or ArgumentException or FormatException) { return false; }
    }

    /// <summary>Parte pura da conferência: o conteúdo aberto precisa ser "token\nMachineId" deste PC. Sem envelope, testável.</summary>
    public static bool IsActivatedPayload(string? opened, string machineId)
    {
        if (string.IsNullOrEmpty(opened) || string.IsNullOrWhiteSpace(machineId)) return false;
        var parts = opened.Split('\n');
        return parts.Length == 2 && parts[0] == Token && string.Equals(parts[1], machineId, StringComparison.OrdinalIgnoreCase);
    }
}
