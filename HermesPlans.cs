using System.Globalization;

namespace ResetExplode;

public enum PaymentMethodChoice { Pix, Card }

/// <summary>Um plano à venda. Preço em centavos (nunca double). Slug = o produto cadastrado na loja do site.</summary>
public sealed record HermesPlan(string Slug, string Name, int Days, int Months, int PriceCents, bool BestValue = false,
    bool Lifetime = false, int WasCents = 0)
{
    /// <summary>Quanto sai por mês: preço ÷ meses do plano (15 dias conta como meio mês), arredondado ao centavo. Vitalício: o preço todo.</summary>
    public int MonthlyCents => Lifetime ? PriceCents : (int)Math.Round(PriceCents / (Months > 0 ? Months : Days / 30.0), MidpointRounding.AwayFromZero);
}

/// <summary>
/// Planos do Hermes (pedido do dono, 3 Dez 2026; preços de lançamento da tela do NEX). Contas feitas aqui, testadas:
/// o NEX mostrava "R$ 23,01/mês" no plano de 1 ano (dividia 365 dias em blocos de 30); por mês de calendário,
/// R$ 279,90 ÷ 12 = R$ 23,33 — é o que mostramos.
/// O pagamento é no site (Mercado Pago, Pix ou cartão); o app nunca vê dado de cartão nem a chave do Mercado Pago.
/// </summary>
public static class HermesPlans
{
    public const string StoreUrl = "https://blackholecup.com.br";

    // HIDRA MAX (vitalício) em promoção: R$ 380 até 10 Fev 2027, 23h59 de Brasília; depois volta a R$ 830.
    // Mesmas datas e valores do site (src/promo-natal.js), que é onde o pagamento acontece (dono, 16 Dez 2026).
    public static readonly DateTime MaxPromoEndsUtc = new(2027, 2, 11, 3, 0, 0, DateTimeKind.Utc);
    public const int MaxFullCents = 83000, MaxPromoCents = 38000;
    public const string MaxPromoEndText = "10 Fev";

    public static HermesPlan Max(DateTime utcNow) => utcNow < MaxPromoEndsUtc
        ? new HermesPlan("hermes-max", "HIDRA MAX", 0, 0, MaxPromoCents, Lifetime: true, WasCents: MaxFullCents)
        : new HermesPlan("hermes-max", "HIDRA MAX", 0, 0, MaxFullCents, Lifetime: true);

    /// <summary>Os planos à venda, nos preços do site (15 dias = R$ 21,90 desde 7 Dez).</summary>
    public static IReadOnlyList<HermesPlan> All => new[]
    {
        new HermesPlan("hermes-15-dias", "15 dias", 15, 0, 2190),
        new HermesPlan("hermes-30-dias", "30 dias", 30, 1, 3458),
        new HermesPlan("hermes-3-meses", "3 meses", 90, 3, 8990),
        new HermesPlan("hermes-6-meses", "6 meses", 180, 6, 15990),
        new HermesPlan("hermes-1-ano", "1 ano", 365, 12, 27990, BestValue: true),
        Max(DateTime.UtcNow),
    };

    /// <summary>O plano que aparece escolhido ao abrir: o de 30 dias.</summary>
    public static HermesPlan Default => All[1];

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string Money(int cents) => (cents / 100m).ToString("C2", PtBr).Replace(' ', ' ');

    /// <summary>Economia sobre pagar 30 dias de cada vez, em % inteiro. 0 para planos de 30 dias ou menos.</summary>
    public static int SavingsPercent(HermesPlan plan)
    {
        var baseMonthly = All.First(p => p.Days == 30).PriceCents;
        if (plan.Lifetime || plan.Days <= 30) return 0;
        return (int)Math.Round((1 - plan.MonthlyCents / (double)baseMonthly) * 100, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Página da loja no site com o plano e a forma de pagamento. Só o produto e o método vão no endereço:
    /// nada pessoal (nem e-mail, nem identificação do PC).
    /// </summary>
    public static string CheckoutUrl(HermesPlan plan, PaymentMethodChoice method) =>
        $"{StoreUrl}/loja?produto={Uri.EscapeDataString(plan.Slug)}&pagamento={(method == PaymentMethodChoice.Pix ? "pix" : "cartao")}";

    public static string PayButtonText(HermesPlan plan, PaymentMethodChoice method) =>
        (method == PaymentMethodChoice.Pix ? "PAGAR COM PIX · " : "PAGAR COM CARTÃO · ") + Money(plan.PriceCents);
}
