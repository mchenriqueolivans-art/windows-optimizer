using System.Security.Cryptography;
using System.Text;

namespace ResetExplode;

/// <summary>
/// Segredo de 32 bytes da máquina. No aplicativo ele fica protegido pelo DPAPI (escopo da máquina, com entropia
/// adicional) dentro da pasta só de administradores; nos testes é um valor em memória.
/// </summary>
public interface IMachineSecretStore
{
    /// <summary>Lê o segredo; cria um novo só quando ele ainda não existe. Lança quando existe e não pode ser lido.</summary>
    byte[] GetOrCreateSecret();
}

/// <summary>Arquivo protegido que não passou na verificação: adulterado, de outra chave ou ilegível.</summary>
public sealed class UntrustedDataException : CryptographicException
{
    public UntrustedDataException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Formato dos arquivos que o restaurador elevado lê (diário, cópia, arquivados, leitura inicial, relógio da assinatura).
/// <code>
/// "BHSE" | versão (1 byte) | nonce (12) | etiqueta GCM (16) | conteúdo cifrado (n) | HMAC-SHA256 (32)
/// </code>
/// Conteúdo cifrado com AES-256-GCM (nonce aleatório novo a cada gravação); dados associados = cabeçalho + finalidade
/// do arquivo, para um arquivo não poder ser trocado por outro. O HMAC-SHA256 cobre tudo antes dele e é conferido
/// antes de decifrar. As duas chaves saem do segredo da máquina por HKDF-SHA256. A versão no cabeçalho permite
/// migrar o formato: versão desconhecida = não confiável.
/// </summary>
public sealed class SecureEnvelope
{
    public const byte FormatVersion = 1;
    private static readonly byte[] Magic = "BHSE"u8.ToArray();
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MacSize = 32;
    private const int HeaderSize = 4 + 1;
    private const int Overhead = HeaderSize + NonceSize + TagSize + MacSize;

    private readonly IMachineSecretStore _secrets;
    private (byte[] Cipher, byte[] Mac)? _keys;

    public SecureEnvelope(IMachineSecretStore secrets) => _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));

    public static bool LooksSealed(ReadOnlySpan<byte> data) =>
        data.Length >= Overhead && data[..4].SequenceEqual(Magic);

    /// <summary>O nonce de um arquivo selado (para conferência; nunca é reaproveitado).</summary>
    public static byte[] NonceOf(ReadOnlySpan<byte> sealedData) =>
        LooksSealed(sealedData) ? sealedData.Slice(HeaderSize, NonceSize).ToArray() : throw new ArgumentException("Dados não selados.");

    public byte[] Seal(string purpose, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        var (cipherKey, macKey) = Keys();
        var plain = Encoding.UTF8.GetBytes(plaintext ?? "");
        var output = new byte[Overhead + plain.Length];
        Magic.CopyTo(output, 0);
        output[4] = FormatVersion;
        var nonce = output.AsSpan(HeaderSize, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        var tag = output.AsSpan(HeaderSize + NonceSize, TagSize);
        var cipher = output.AsSpan(HeaderSize + NonceSize + TagSize, plain.Length);
        using (var aes = new AesGcm(cipherKey, TagSize))
            aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(output[4], purpose));
        CryptographicOperations.ZeroMemory(plain);
        var macInput = output.AsSpan(0, output.Length - MacSize);
        HMACSHA256.HashData(macKey, MacPayload(macInput, purpose), output.AsSpan(output.Length - MacSize));
        return output;
    }

    /// <summary>Confere e decifra. Lança <see cref="UntrustedDataException"/> em qualquer falha.</summary>
    public string Open(string purpose, byte[] sealedData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        if (sealedData is null || !LooksSealed(sealedData)) throw new UntrustedDataException("arquivo sem selo de autenticidade");
        if (sealedData[4] != FormatVersion) throw new UntrustedDataException($"versão de formato desconhecida ({sealedData[4]})");

        (byte[] Cipher, byte[] Mac) keys;
        try { keys = Keys(); }
        catch (Exception ex) when (ex is not UntrustedDataException)
        {
            throw new UntrustedDataException("a chave da máquina não pôde ser lida", ex);
        }

        var macInput = sealedData.AsSpan(0, sealedData.Length - MacSize);
        var expected = HMACSHA256.HashData(keys.Mac, MacPayload(macInput, purpose));
        if (!CryptographicOperations.FixedTimeEquals(expected, sealedData.AsSpan(sealedData.Length - MacSize)))
            throw new UntrustedDataException("assinatura HMAC não confere (arquivo alterado ou de outra chave)");

        var nonce = sealedData.AsSpan(HeaderSize, NonceSize);
        var tag = sealedData.AsSpan(HeaderSize + NonceSize, TagSize);
        var cipher = sealedData.AsSpan(HeaderSize + NonceSize + TagSize, sealedData.Length - Overhead);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(keys.Cipher, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, AssociatedData(sealedData[4], purpose));
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException ex)
        {
            throw new UntrustedDataException("conteúdo cifrado não confere", ex);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private (byte[] Cipher, byte[] Mac) Keys()
    {
        if (_keys is { } cached) return cached;
        var secret = _secrets.GetOrCreateSecret();
        if (secret is not { Length: >= 32 }) throw new UntrustedDataException("a chave da máquina tem tamanho inválido");
        try
        {
            var keys = (
                HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "BLACKHOLE/diario/aes-256-gcm/v1"u8.ToArray()),
                HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: "BLACKHOLE/diario/hmac-sha256/v1"u8.ToArray()));
            _keys = keys;
            return keys;
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private static byte[] AssociatedData(byte version, string purpose) =>
        Magic.Concat(new[] { version }).Concat(Encoding.UTF8.GetBytes(purpose)).ToArray();

    private static byte[] MacPayload(ReadOnlySpan<byte> body, string purpose)
    {
        var purposeBytes = Encoding.UTF8.GetBytes(purpose);
        var payload = new byte[4 + purposeBytes.Length + body.Length];
        BitConverter.TryWriteBytes(payload.AsSpan(0, 4), purposeBytes.Length);
        purposeBytes.CopyTo(payload, 4);
        body.CopyTo(payload.AsSpan(4 + purposeBytes.Length));
        return payload;
    }
}
