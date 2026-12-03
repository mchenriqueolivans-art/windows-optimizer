namespace ResetExplode;

/// <summary>
/// Versão de teste para mostrar a amigos (3 Dez 2026): um .exe só, gerado com <c>-p:HermesDemo=true</c>.
/// Sempre em modo teste (não altera nada no Windows), com o login do Discord funcionando, sem pedir
/// administrador e sem instalar. O build normal não muda: <see cref="IsOn"/> é falso.
/// </summary>
public static class DemoBuild
{
#if DEMO_BUILD
    public static bool IsOn { get; } = true;
#else
    public static bool IsOn { get; } = false;
#endif
}
