using System.Text;
using Microsoft.Extensions.Options;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (docs/przeglad-kodu-2026-12-24.md): przykłady z ustaleń A–F bez bazy. Dane fikcyjne.
public sealed class Review20261224Tests
{
    private static readonly Dictionary<int, KpirCategory> Categories = new()
    {
        [1] = new(1, "KPIR-SPRZEDAZ", "Sprzedaż", IncomeTaxRules.SalesRevenue, false),
        [2] = new(2, "KPIR-WYDATKI", "Pozostałe wydatki", IncomeTaxRules.OtherExpenses, false),
        [5] = new(5, "NKUP", "Nie jest kosztem", null, false),
    };
    private static readonly KpirContext Ledger = new(Categories, _ => VatStatuses.Active, _ => IncomeTaxForms.Scale);

    private static KpirSource Document(string direction, decimal? deducted, string? kind, params (decimal Net, decimal Vat, int Category)[] lines) =>
        new(1, direction, false, "F 1/2026", null, new(2026, 12, 4), new(2026, 12, 4), new(2026, 12, 4), "PLN", null,
            [.. lines.Select((x, i) => new KpirSourceLine("Pozycja " + (i + 1), x.Net, x.Vat, x.Net + x.Vat, x.Category, false))],
            new("PL", "1111111111", null, "Fikcyjna Sp. z o.o.", null), deducted, kind);

    [Fact]
    public void A2_DeductedVatOfSkippedLineDoesNotLowerCost()
    {
        var x = KpirEntryCalculator.Propose(Document(DocumentDirection.Purchase, 253m, null, (100, 23, 2), (1000, 230, 5)), Ledger);
        Assert.Empty(x.Blocking);
        Assert.Equal(100m, x.Entries.Single().OtherExpenses);

        // Odliczenie tylko części VAT: nie wiadomo, której pozycji dotyczy — rozstrzyga użytkownik.
        Assert.Contains(KpirEntryCalculator.Propose(Document(DocumentDirection.Purchase, 23m, null, (100, 23, 2), (1000, 230, 5)), Ledger).Blocking, y => y.Contains("tylko w części"));
    }

    [Theory]
    [InlineData("ZAL", false)]
    [InlineData("KOR_ZAL", false)]
    [InlineData("VAT", true)]
    public void A3_AdvanceAndReceiptInvoicesWaitForUser(string kind, bool toReceipt)
    {
        var x = KpirEntryCalculator.Propose(Document(DocumentDirection.Sale, null, kind, (1000, 230, 1)) with { IsInvoiceToReceipt = toReceipt }, Ledger);
        Assert.NotEmpty(x.Blocking);
    }

    [Fact]
    public void A4_SettlingInvoiceDoesNotAddAdvanceVatToCost()
    {
        // Pozycje mają pełną wartość, stopka i odliczenie — resztę po zaliczce. Cały VAT stopki odliczony: koszt to netto pozycji.
        var source = Document(DocumentDirection.Purchase, 460m, "ROZ", (3000, 690, 2)) with { SummaryVat = 460m };
        var x = KpirEntryCalculator.Propose(source, Ledger);
        Assert.Empty(x.Blocking);
        Assert.Equal(3000m, x.Entries.Single().OtherExpenses);

        // Odliczenie częściowe: z faktury nie wynika VAT zaliczki, więc kwotę wpisuje użytkownik.
        Assert.Contains(KpirEntryCalculator.Propose(source with { DeductedVat = 230m }, Ledger).Blocking, y => y.Contains("różni się od VAT stopki"));
    }
}
