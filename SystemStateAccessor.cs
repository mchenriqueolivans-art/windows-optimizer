namespace ResetExplode;

/// <summary>
/// Única porta por onde o diário e o motor de restauração leem e escrevem o estado do Windows.
/// As implementações reais ficam fora dos testes; os testes usam versões em memória.
/// </summary>
public interface ISystemStateAccessor
{
    /// <summary>Valor atual do alvo; <see cref="ChangeValue.Missing"/> quando não existe.</summary>
    ChangeValue Read(ChangeTarget target);

    /// <summary>Grava o valor; um valor inexistente apaga o alvo.</summary>
    void Write(ChangeTarget target, ChangeValue value);
}

/// <summary>Encaminha cada alvo para o leitor/gravador do seu tipo.</summary>
public sealed class CompositeStateAccessor : ISystemStateAccessor
{
    private readonly Dictionary<ChangeKind, ISystemStateAccessor> _byKind = new();

    public CompositeStateAccessor Register(ChangeKind kind, ISystemStateAccessor accessor)
    {
        _byKind[kind] = accessor ?? throw new ArgumentNullException(nameof(accessor));
        return this;
    }

    public bool Supports(ChangeKind kind) => _byKind.ContainsKey(kind);

    public ChangeValue Read(ChangeTarget target) => Resolve(target).Read(target);

    public void Write(ChangeTarget target, ChangeValue value) => Resolve(target).Write(target, value);

    private ISystemStateAccessor Resolve(ChangeTarget target) =>
        _byKind.TryGetValue(target.Kind, out var accessor)
            ? accessor
            : throw new NotSupportedException($"Ainda não há leitura e restauração para alterações do tipo {target.Kind}.");
}
