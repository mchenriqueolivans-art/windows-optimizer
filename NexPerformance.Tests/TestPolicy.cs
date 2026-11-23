using ResetExplode;

/// <summary>Política dos testes de comportamento: aceita qualquer alvo (os alvos de teste ficam em chaves fictícias).</summary>
sealed class TestPolicy : IRestoreTargetPolicy
{
    public static TestPolicy Any { get; } = new();

    public string? Reject(ChangeTarget target, ChangeValue value) => null;
}
