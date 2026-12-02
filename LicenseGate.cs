namespace ResetExplode;

/// <summary>Como o app está liberado no boot: travado (precisa ativar), ativo (recibo pago), em tolerância, ou liberado no modo teste.</summary>
public enum ActivationStatus { Locked, Active, Grace, TestActive }

/// <summary>
/// Decide, no boot, se o app abre ou mostra a tela de ativação. Junta o veredito do recibo assinado (conta + PC,
/// emitido pelo servidor e conferido offline) com a liberação local de teste ("pagamento fake"). PURO: mesma entrada,
/// mesma decisão. A trava de verdade é a assinatura do servidor — não forjável; o modo teste só existe enquanto a chave
/// pública ainda é a provisória (ou seja, antes de haver servidor de pagamento), e some em produção.
/// </summary>
public static class LicenseGate
{
    public static ActivationStatus Decide(SubscriptionVerdict receipt, bool testActivated) => receipt switch
    {
        SubscriptionVerdict.Valid => ActivationStatus.Active,
        SubscriptionVerdict.InGrace => ActivationStatus.Grace,
        _ when testActivated => ActivationStatus.TestActive,
        _ => ActivationStatus.Locked,
    };

    /// <summary>O app abre a tela principal em tudo, menos travado.</summary>
    public static bool HasAccess(ActivationStatus status) => status != ActivationStatus.Locked;

    /// <summary>
    /// O botão "liberar no modo teste" só aparece enquanto NÃO há verificação real (chave pública ainda provisória):
    /// assim que o dono põe a chave do servidor, o pagamento fake desaparece e só o recibo pago abre o app.
    /// </summary>
    public static bool AllowsTestActivation(bool verificationEnabled) => !verificationEnabled;
}
