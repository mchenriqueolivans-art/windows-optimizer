using Microsoft.Win32;

namespace ResetExplode;

/// <summary>One line of the payment history, as the payment provider reports it.</summary>
public sealed record AccountPayment(DateTimeOffset Date, string Description, string Amount, string Status);

/// <summary>
/// What the account panel shows. The app never stores or asks for a card number: the payment method
/// arrives already masked from the provider, and changing it happens on the provider's page.
/// </summary>
public interface IAccountInfo
{
    /// <summary>False while there is no account server or nobody signed in: every field below is then empty.</summary>
    bool IsConnected { get; }
    string? Email { get; }
    string? AccountName { get; }
    string? DiscordLogin { get; }
    string? PlanName { get; }
    DateTimeOffset? ValidUntil { get; }
    /// <summary>Already masked by the provider, e.g. the card brand and its last four digits.</summary>
    string? MaskedPaymentMethod { get; }
    IReadOnlyList<AccountPayment> Payments { get; }

    // Ações: só ficam habilitadas quando existe quem as execute.
    bool CanSignIn { get; }
    bool CanManagePayment { get; }
    bool CanReenableWindowsUpdate { get; }
    bool CanUninstall { get; }
}

/// <summary>Current implementation: there is no account server yet, so it reports exactly that.</summary>
public sealed class DisconnectedAccount : IAccountInfo
{
    public bool IsConnected => false;
    public string? Email => null;
    public string? AccountName => null;
    public string? DiscordLogin => null;
    public string? PlanName => null;
    public DateTimeOffset? ValidUntil => null;
    public string? MaskedPaymentMethod => null;
    public IReadOnlyList<AccountPayment> Payments { get; } = Array.Empty<AccountPayment>();
    public bool CanSignIn => false;
    public bool CanManagePayment => false;
    public bool CanReenableWindowsUpdate => false;
    public bool CanUninstall => false;
}

/// <summary>Texts of the account panel, derived from <see cref="IAccountInfo"/> without inventing anything.</summary>
public sealed record AccountView(
    string StatusBadge, string Email, string AccountName, string Discord,
    string Plan, string Validity, string PaymentMethod, string PaymentHistoryEmpty)
{
    public const string NotConnected = "Não conectado";

    public static AccountView From(IAccountInfo account)
    {
        static string Show(string? value) => string.IsNullOrWhiteSpace(value) ? NotConnected : value;
        if (!account.IsConnected)
            return new AccountView("NÃO CONECTADO", NotConnected, NotConnected, NotConnected,
                NotConnected, NotConnected, NotConnected, NotConnected);
        return new AccountView("CONECTADO", Show(account.Email), Show(account.AccountName), Show(account.DiscordLogin),
            Show(account.PlanName),
            account.ValidUntil is { } until ? ShortDate.Day(until.ToLocalTime()) : "Indisponível",
            string.IsNullOrWhiteSpace(account.MaskedPaymentMethod) ? "Indisponível" : account.MaskedPaymentMethod,
            "Sem pagamentos");
    }
}

/// <summary>
/// Short dates used across the interface, in the interface language: "5 Jan" / "30 Nov 2027" (pt), "Jan 5" (en),
/// "5 ene" (es), "5 जन॰" (hi), "1月5日" (ja), "1월 5일" (ko). Month names follow the CLDR short forms.
/// </summary>
public static class ShortDate
{
    private static readonly string[] Months = { "Jan", "Fev", "Mar", "Abr", "Mai", "Jun", "Jul", "Ago", "Set", "Out", "Nov", "Dez" };
    private static readonly string[] EnMonths = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    private static readonly string[] EsMonths = { "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sept", "oct", "nov", "dic" };
    private static readonly string[] HiMonths = { "जन॰", "फ़र॰", "मार्च", "अप्रैल", "मई", "जून", "जुल॰", "अग॰", "सित॰", "अक्टू॰", "नव॰", "दिस॰" };

    public static string Day(DateTimeOffset date, DateTimeOffset? today = null) => Day(date, today, Loc.Current);

    public static string Day(DateTimeOffset date, DateTimeOffset? today, string language)
    {
        var reference = today ?? DateTimeOffset.Now;
        bool sameYear = date.Year == reference.Year;
        int d = date.Day, m = date.Month, y = date.Year;
        return language switch
        {
            "en" => sameYear ? $"{EnMonths[m - 1]} {d}" : $"{EnMonths[m - 1]} {d}, {y}",
            "es" => sameYear ? $"{d} {EsMonths[m - 1]}" : $"{d} {EsMonths[m - 1]} {y}",
            "hi" => sameYear ? $"{d} {HiMonths[m - 1]}" : $"{d} {HiMonths[m - 1]} {y}",
            "ja" => sameYear ? $"{m}月{d}日" : $"{y}年{m}月{d}日",
            "ko" => sameYear ? $"{m}월 {d}일" : $"{y}년 {m}월 {d}일",
            _ => sameYear ? $"{d} {Months[m - 1]}" : $"{d} {Months[m - 1]} {y}",
        };
    }
}

/// <summary>Whether Windows Update is running or blocked on this PC, read from Windows (never assumed).</summary>
public enum WindowsUpdateState { Unknown, Active, Blocked }

public static class WindowsUpdateStatus
{
    /// <summary>
    /// Blocked when the update service is disabled or the "no automatic updates" policy is set.
    /// Read-only: nothing is written here.
    /// </summary>
    public static WindowsUpdateState Read()
    {
        try
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\wuauserv");
            if (service?.GetValue("Start") is not int start) return WindowsUpdateState.Unknown;
            using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU");
            return From(start, policy?.GetValue("NoAutoUpdate") as int?);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return WindowsUpdateState.Unknown;
        }
    }

    /// <summary>Service start type 4 means disabled; policy value 1 turns automatic updates off.</summary>
    public static WindowsUpdateState From(int serviceStart, int? noAutoUpdatePolicy) =>
        serviceStart == 4 || noAutoUpdatePolicy == 1 ? WindowsUpdateState.Blocked : WindowsUpdateState.Active;

    public static string Text(WindowsUpdateState state) => state switch
    {
        WindowsUpdateState.Active => "Ativo",
        WindowsUpdateState.Blocked => "Bloqueado",
        _ => "Indisponível",
    };
}
