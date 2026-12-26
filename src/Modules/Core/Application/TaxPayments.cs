using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Wpłacający do urzędu: Problem — czego brakuje, żeby znać jego rachunek.
public sealed record TaxPayer(string? TaxId, string? Account, string? Office, string? Problem = null);

// ADR-101: przelew podatkowy — numer mikrorachunku, symbol, okres i tytuł. Rozwiązania przejęte z eLiczydła (licencja MIT) i sprawdzone w źródłach:
// budowa numeru — odpowiedzi MF o mikrorachunku, symbole — Dz.U. 2026 poz. 1510 (do końca 2026 r. Dz.U. 2025 poz. 1305), zapis okresu — Dz.U. 2026 poz. 537.
public static class TaxPayments
{
    public const string Scale = "PIT", Linear = "PPL", LumpSum = "PPE", VatMonthly = "JPK-V7M", VatQuarterly = "JPK-V7K";
    private const string Office = "10100071", Supplement = "222", NipMark = "2";

    // Mikrorachunek podatnika z NIP (26 cyfr). Cyfry kontrolne wskazuje wspólny walidator rachunków — nie liczymy ich osobno.
    public static string? Account(string? taxId, IBankAccountValidator accounts)
    {
        if (!PolishNip.IsValid(taxId)) return null;
        var body = Office + Supplement + NipMark + taxId + "00";
        return Enumerable.Range(2, 97).Select(x => x.ToString("00", CultureInfo.InvariantCulture) + body)
            .First(x => accounts.Validate(x).Status == BankAccountStatus.ValidIban);
    }

    public static TaxPayer Company(string? taxId, string? office, IBankAccountValidator accounts) => Account(PolishNip.Digits(taxId), accounts) is { } account
        ? new(PolishNip.Digits(taxId), account, office)
        : new(null, null, office, "Brakuje poprawnego NIP na karcie Twojej firmy.");

    // Podatek dochodowy płaci właściciel. NIP firmy jest jego numerem tylko wtedy, gdy firma to jedna osoba fizyczna; wspólnika program nie zgaduje.
    public static TaxPayer Owner(string? ownerTaxId, string? companyTaxId, bool isNaturalPerson, int owners, string? office, IBankAccountValidator accounts)
    {
        var own = PolishNip.Digits(ownerTaxId);
        var taxId = own ?? (isNaturalPerson && owners <= 1 ? PolishNip.Digits(companyTaxId) : null);
        return Account(taxId, accounts) is { } account ? new(taxId, account, office)
            : new(null, null, office, own is null && isNaturalPerson && owners <= 1 ? "Brakuje poprawnego NIP na karcie Twojej firmy."
                : "Brakuje NIP właściciela. Wpisz go na karcie Twojej firmy, w kontakcie „Właściciel”.");
    }

    public static string Month(int period) => $"{period / 100 % 100:00}M{period % 100:00}";
    public static string Quarter(int period) => $"{period / 100 % 100:00}K{(period % 100 + 2) / 3:00}";
    public static string Year(int year) => $"{year % 100:00}R";

    public static TaxPayment Create(TaxPayer payer, string symbol, string period, string? note = null) => new(payer.Account, payer.Office, symbol, period,
        payer.TaxId is null ? null : $"{symbol} {period} / NIP {payer.TaxId}", payer.Problem, note);
}
