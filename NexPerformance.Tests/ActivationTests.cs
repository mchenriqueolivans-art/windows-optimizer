using ResetExplode;

/// <summary>Trava de ativação: o decisor puro (LicenseGate) e o marcador de "pagamento fake" preso ao PC (TestActivation).</summary>
static class ActivationTests
{
    public static void Run(Action<bool, string> check)
    {
        // LicenseGate: recibo pago manda; sem ele, só a liberação de teste abre.
        check(LicenseGate.Decide(SubscriptionVerdict.Valid, testActivated: false) == ActivationStatus.Active
              && LicenseGate.Decide(SubscriptionVerdict.InGrace, false) == ActivationStatus.Grace
              && LicenseGate.Decide(SubscriptionVerdict.Valid, true) == ActivationStatus.Active,
            "Ativação: recibo pago (válido/tolerância) abre o app, mesmo com liberação de teste junto");
        check(LicenseGate.Decide(SubscriptionVerdict.Missing, false) == ActivationStatus.Locked
              && LicenseGate.Decide(SubscriptionVerdict.Invalid, false) == ActivationStatus.Locked
              && LicenseGate.Decide(SubscriptionVerdict.Disabled, false) == ActivationStatus.Locked
              && LicenseGate.Decide(SubscriptionVerdict.Expired, false) == ActivationStatus.Locked,
            "Ativação: sem recibo pago nem liberação de teste, o app fica travado");
        check(LicenseGate.Decide(SubscriptionVerdict.Missing, true) == ActivationStatus.TestActive
              && LicenseGate.Decide(SubscriptionVerdict.Disabled, true) == ActivationStatus.TestActive,
            "Ativação: sem recibo, a liberação de teste (pagamento fake) abre o app");
        check(!LicenseGate.HasAccess(ActivationStatus.Locked)
              && LicenseGate.HasAccess(ActivationStatus.Active) && LicenseGate.HasAccess(ActivationStatus.Grace)
              && LicenseGate.HasAccess(ActivationStatus.TestActive),
            "Ativação: só 'Locked' segura o app; os outros abrem");
        check(LicenseGate.AllowsTestActivation(verificationEnabled: false)
              && !LicenseGate.AllowsTestActivation(verificationEnabled: true),
            "Ativação: o 'pagamento fake' só existe enquanto não há chave real (sem servidor); some em produção");

        // TestActivation: o marcador é selado e preso ao MachineId deste PC.
        var env = new SecureEnvelope(new FakeSecretStore());
        var sealed1 = TestActivation.Seal(env, "pc-1");
        check(TestActivation.IsActivated(env, sealed1, "pc-1")
              && TestActivation.IsActivated(env, sealed1, "PC-1"),
            "Ativação teste: o selo deste PC libera (MachineId igual, sem diferenciar maiúsculas)");
        check(!TestActivation.IsActivated(env, sealed1, "pc-2")
              && !TestActivation.IsActivated(new SecureEnvelope(new FakeSecretStore()), sealed1, "pc-1")
              && !TestActivation.IsActivated(env, System.Text.Encoding.UTF8.GetBytes("lixo"), "pc-1")
              && !TestActivation.IsActivated(env, null, "pc-1"),
            "Ativação teste: outro PC, outra máquina (selo), lixo ou vazio não liberam");
        check(TestActivation.IsActivatedPayload("liberado-no-modo-teste\npc-1", "pc-1")
              && !TestActivation.IsActivatedPayload("liberado-no-modo-teste\npc-1", "pc-2")
              && !TestActivation.IsActivatedPayload("outro\npc-1", "pc-1")
              && !TestActivation.IsActivatedPayload(null, "pc-1")
              && !TestActivation.IsActivatedPayload("liberado-no-modo-teste\npc-1", ""),
            "Ativação teste: a conferência pura exige token + MachineId deste PC");
    }
}
