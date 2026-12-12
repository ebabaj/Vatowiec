using System.Xml.Linq;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Stabilizacja 3 (docs/stabilizacja-etap-3.md): jedno źródło kodów i reguł. Testy porównują wspólne definicje z oficjalnym
// XSD i z wartościami sprzed refaktoryzacji (zapisanymi tu wprost), żeby żadna lista nie zmieniła się po cichu.
public sealed class Stabilization3Tests
{
    private static readonly XNamespace Xsd = "http://www.w3.org/2001/XMLSchema";

    // Nazwy elementów wiersza ewidencji w kolejności dokumentu XSD (z zagnieżdżonymi sekwencjami i wyborami).
    private static List<string> XsdRow(string form, string row)
    {
        using var stream = typeof(JpkV7Writer).Assembly.GetManifestResourceStream($"Vatowiec.Schemas.JPKV7.{form}_3.xsd")!;
        var schema = XDocument.Load(stream);
        var element = schema.Descendants(Xsd + "element").First(x => (string?)x.Attribute("name") == row);
        return [.. element.Descendants(Xsd + "element").Select(x => (string?)x.Attribute("name")).OfType<string>()];
    }

    private static void AssertInXsdOrder(List<string> sequence, IEnumerable<string> fields)
    {
        var positions = fields.Select(field => (field, index: sequence.IndexOf(field))).ToList();
        Assert.All(positions, x => Assert.True(x.index >= 0, $"Pola {x.field} nie ma w XSD."));
        Assert.Equal(positions.OrderBy(x => x.index).Select(x => x.field), positions.Select(x => x.field));
    }

    [Theory]
    [InlineData("JPK_V7M")]
    [InlineData("JPK_V7K")]
    public void JpkV7Fields_FollowTheOfficialXsdOrder(string form)
    {
        var sale = XsdRow(form, "SprzedazWiersz");
        var purchase = XsdRow(form, "ZakupWiersz");
        AssertInXsdOrder(sale, JpkV7Fields.SaleAmounts);
        AssertInXsdOrder(sale, [.. JpkV7Fields.Gtu, .. JpkV7Fields.SaleProcedures, JpkV7Fields.BasisCorrection]);
        AssertInXsdOrder(purchase, JpkV7Fields.PurchaseAmounts);
        Assert.Contains(JpkV7Fields.Import, purchase);
        foreach (var (net, vat) in JpkV7Fields.RowPairs)
            Assert.Equal(1, (sale.Contains(net) ? sale : purchase).IndexOf(vat) - (sale.Contains(net) ? sale : purchase).IndexOf(net));
    }

    // Wartości sprzed refaktoryzacji (literały z JpkV7Writer, JpkV7Declarations, JpkV7Rows, VatJpkOrder, VatBadDebtCalculator).
    [Fact]
    public void JpkV7Fields_KeepTheValuesUsedBeforeConsolidation()
    {
        Assert.Equal(
            ["GTU_01", "GTU_02", "GTU_03", "GTU_04", "GTU_05", "GTU_06", "GTU_07", "GTU_08", "GTU_09", "GTU_10", "GTU_11", "GTU_12", "GTU_13",
             "WSTO_EE", "IED", "TP", "TT_WNT", "TT_D", "MR_T", "MR_UZ", "I_42", "I_63", "B_SPV", "B_SPV_DOSTAWA", "B_MPV_PROWIZJA"],
            [.. JpkV7Fields.Gtu, .. JpkV7Fields.SaleProcedures]);
        Assert.Equal(["RO", "WEW", "FP"], JpkV7Fields.SaleDocumentTypes);
        Assert.Equal(["MK", "VAT_RR", "WEW"], JpkV7Fields.PurchaseDocumentTypes);
        Assert.Equal(["RO", "WEW", "FP", "MK", "VAT_RR"], JpkV7Fields.DocumentTypes);
        Assert.Equal(JpkV7Fields.SaleDocumentTypes, VatJpkOrder.ProofMarkers(VatRegisterKind.Sale));
        Assert.Equal(JpkV7Fields.PurchaseDocumentTypes, VatJpkOrder.ProofMarkers(VatRegisterKind.Purchase));
        Assert.Equal(
            ["K_10", "K_11", "K_12", "K_13", "K_14", "K_15", "K_16", "K_17", "K_18", "K_19", "K_20", "K_21", "K_22", "K_23", "K_24", "K_25",
             "K_26", "K_27", "K_28", "K_29", "K_30", "K_31", "K_32", "K_33", "K_34", "K_35", "K_36", "K_360", "K_40", "K_41", "K_42", "K_43",
             "K_44", "K_45", "K_46", "K_47"],
            JpkV7Fields.DeclarationSources);
        Assert.Equal([("K_15", "K_16"), ("K_17", "K_18"), ("K_19", "K_20")], JpkV7Fields.DomesticRatePairs);
        Assert.Equal(["K_41", "K_43"], JpkV7Fields.DeductedTax);
        Assert.Equal(["K_44", "K_45", "K_46", "K_47"], JpkV7Fields.DeductionCorrections);
        Assert.Equal(("K_40", "K_41"), JpkV7Fields.FixedAssetsPurchase);
        Assert.Equal(("K_42", "K_43"), JpkV7Fields.OtherPurchase);
        // Zbiory dozwolonych oznaczeń wiersza — ta sama zawartość co dawne listy (kolejność nie ma znaczenia).
        Assert.Equal(
            new HashSet<string>(["GTU_01", "GTU_02", "GTU_03", "GTU_04", "GTU_05", "GTU_06", "GTU_07", "GTU_08", "GTU_09", "GTU_10", "GTU_11",
                "GTU_12", "GTU_13", "WSTO_EE", "IED", "TT_D", "TT_WNT", "I_42", "I_63", "B_SPV", "B_SPV_DOSTAWA", "B_MPV_PROWIZJA", "TP", "MR_T",
                "MR_UZ", "KorektaPodstawyOpodt", "RO", "WEW", "FP"]),
            JpkV7Fields.SaleMarkers.ToHashSet());
        Assert.Equal(JpkV7Fields.SaleMarkers.Count, JpkV7Fields.SaleMarkers.Distinct().Count());
        Assert.Equal(new HashSet<string>(["IMP", "MK", "VAT_RR", "WEW"]), JpkV7Fields.PurchaseMarkers.ToHashSet());
        Assert.Equal(new HashSet<string>(["OFF", "BFK", "DI"]), JpkV7Fields.KsefMarkers.ToHashSet());
    }

    // Chwila UTC → dzień w Polsce: przełom doby, miesiąca i roku w czasie zimowym (+01:00) i letnim (+02:00).
    [Theory]
    [InlineData("2026-03-31T21:59:59Z", "2026-03-31")]
    [InlineData("2026-03-31T22:00:00Z", "2026-04-01")]
    [InlineData("2026-12-31T22:59:59Z", "2026-12-31")]
    [InlineData("2026-12-31T23:00:00Z", "2027-01-01")]
    [InlineData("2026-06-30T22:00:00Z", "2026-07-01")]
    [InlineData("2026-10-31T23:00:00+00:00", "2026-11-01")]
    [InlineData("2026-01-15T10:00:00+05:00", "2026-01-15")]
    public void PolishTime_Date_UsesPolishCalendarDay(string instant, string day)
    {
        var at = DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), PolishTime.Date(at));
        Assert.Equal(PolishTime.Date(at), PolishTime.Today(new FixedClock(at)));
    }

    [Fact]
    public void PolishTime_HandlesDaylightSavingChanges()
    {
        // 29 marca 2026: 02:00 → 03:00 (godzina 02:30 nie istnieje); 25 października 2026: 03:00 → 02:00 (02:30 dwa razy).
        Assert.True(PolishTime.IsAmbiguous(new DateTime(2026, 3, 29, 2, 30, 0)));
        Assert.True(PolishTime.IsAmbiguous(new DateTime(2026, 10, 25, 2, 30, 0)));
        Assert.False(PolishTime.IsAmbiguous(new DateTime(2026, 3, 29, 3, 30, 0)));
        Assert.Equal(TimeSpan.FromHours(1), PolishTime.FromLocal(new DateTime(2026, 3, 29, 1, 59, 0)).Offset);
        Assert.Equal(TimeSpan.FromHours(2), PolishTime.FromLocal(new DateTime(2026, 3, 29, 3, 0, 0)).Offset);
        Assert.Equal(TimeSpan.FromHours(1), PolishTime.FromLocal(new DateTime(2026, 10, 25, 3, 0, 0)).Offset);
        Assert.Equal(new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero), PolishTime.StartOfDay(new DateOnly(2026, 3, 29)));
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero), PolishTime.StartOfDay(new DateOnly(2026, 3, 30)));
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 23, 0, 0, TimeSpan.Zero), PolishTime.StartOfDay(new DateOnly(2026, 10, 26)));
        Assert.Equal(TimeSpan.Zero, PolishTime.StartOfDay(new DateOnly(2026, 7, 1)).Offset);
        // Doba zmiany czasu ma 23 i 25 godzin — tak liczy KSeF „od północy” i harmonogram NBP.
        Assert.Equal(TimeSpan.FromHours(23), PolishTime.StartOfDay(new DateOnly(2026, 3, 30)) - PolishTime.StartOfDay(new DateOnly(2026, 3, 29)));
        Assert.Equal(TimeSpan.FromHours(25), PolishTime.StartOfDay(new DateOnly(2026, 10, 26)) - PolishTime.StartOfDay(new DateOnly(2026, 10, 25)));
        Assert.Equal(PolishTime.StartOfDay(new DateOnly(2026, 1, 1)), KsefSync.Start(null, new DateOnly(2026, 1, 1)));
        Assert.Same(PolishTime.Zone, ExchangeRateSchedule.Warsaw);
    }

    // Wspólny rdzeń liczb użytkownika; reguły pól (pełne złote, kropki tysięcy kwoty przychodu) bez zmian.
    [Theory]
    [InlineData("1234,56", "1234.56")]
    [InlineData("1234.56", "1234.56")]
    [InlineData("1 234,56", "1234.56")]
    [InlineData("1 234,56", "1234.56")]
    [InlineData("-0,5", "-0.5")]
    [InlineData("1,234", "1.234")]
    public void UserNumbers_ParseDocumentAmounts(string text, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Vatowiec.Desktop.ViewModels.DocumentText.Decimal(text, "Kwota"));
    }

    [Theory]
    [InlineData("1.234,56")]
    [InlineData("1,234.56")]
    [InlineData("12a")]
    public void UserNumbers_RejectAmbiguousSeparators(string text)
    {
        Assert.Throws<ArgumentException>(() => Vatowiec.Desktop.ViewModels.DocumentText.Decimal(text, "Kwota"));
        Assert.False(Vatowiec.Desktop.ViewModels.UserNumbers.TryDecimal(text, out _));
    }

    [Fact]
    public void DeclarationAmount_KeepsItsOwnThousandsRule()
    {
        Assert.Equal(1234.56m, Vatowiec.Desktop.ViewModels.DeclarationSubmissionViewModel.ParseAmount("1.234,56"));
        Assert.Equal(1234.56m, Vatowiec.Desktop.ViewModels.DeclarationSubmissionViewModel.ParseAmount("1 234,56"));
        Assert.Equal(1234.56m, Vatowiec.Desktop.ViewModels.DeclarationSubmissionViewModel.ParseAmount("1234.56"));
        Assert.Null(Vatowiec.Desktop.ViewModels.DeclarationSubmissionViewModel.ParseAmount("-5"));
        Assert.Null(Vatowiec.Desktop.ViewModels.DeclarationSubmissionViewModel.ParseAmount(" "));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    // Domain (serwer) i SharedContracts (klient, kontrakt API) nie mają wspólnej zależności — stałe rodzajów zdarzeń
    // i stron rejestru są w obu, więc pilnuje ich zgodności ten test.
    [Fact]
    public void EventKindsAndRegisterSides_AreTheSameInDomainAndContracts()
    {
        Assert.Equal(
            [VatEntryEventKind.Regular, VatEntryEventKind.Correction, VatEntryEventKind.BadDebt, VatEntryEventKind.BadDebtPaid,
             VatEntryEventKind.DebtorCorr, VatEntryEventKind.DebtorPaid, VatEntryEventKind.Imported],
            [VatEntryEventKinds.Regular, VatEntryEventKinds.Correction, VatEntryEventKinds.BadDebt, VatEntryEventKinds.BadDebtPaid,
             VatEntryEventKinds.DebtorCorr, VatEntryEventKinds.DebtorPaid, VatEntryEventKinds.Imported]);
        Assert.Equal(7, VatEntryEventKind.All.Length);
        Assert.Equal((VatRegisterKind.Sale, VatRegisterKind.Purchase), (VatRegisterSides.Sale, VatRegisterSides.Purchase));
        Assert.Equal((DocumentDirection.Sale, DocumentDirection.Purchase), (VatRegisterSides.Sale, VatRegisterSides.Purchase));
    }

    // §7.1: ustawienia instalacji (np. AllowedHosts z nazwą serwera firmy) z nieśledzonego appsettings.Local.json —
    // nadpisują appsettings*.json, ale nie zmienne środowiska; brak pliku niczego nie zmienia.
    [Fact]
    public void LocalSettingsOverrideJsonButNotEnvironment()
    {
        var root = Path.Combine(Path.GetTempPath(), "VatowiecLocalSettings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "appsettings.json"), """{ "AllowedHosts": "localhost", "A": "json", "B": "json" }""");
            using var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(root);
            Microsoft.Extensions.Configuration.IConfigurationRoot Build(bool withLocal)
            {
                var builder = new Microsoft.Extensions.Configuration.ConfigurationBuilder();
                Microsoft.Extensions.Configuration.JsonConfigurationExtensions.AddJsonFile(builder, files, "appsettings.json", false, false);
                Microsoft.Extensions.Configuration.MemoryConfigurationBuilderExtensions.AddInMemoryCollection(builder,
                    new Dictionary<string, string?> { ["B"] = "environment" });
                if (withLocal) Vatowiec.Api.Hosting.LocalSettings.Add(builder, files);
                return builder.Build();
            }
            Assert.Equal("localhost", Build(true)["AllowedHosts"]); // bez pliku lokalnego
            File.WriteAllText(Path.Combine(root, "appsettings.Local.json"), """{ "AllowedHosts": "localhost;serwer.przyklad.local", "B": "local" }""");
            var config = Build(true);
            Assert.Equal("localhost;serwer.przyklad.local", config["AllowedHosts"]);
            Assert.Equal("json", config["A"]);
            Assert.Equal("environment", config["B"]);
            Assert.Equal("localhost", Build(false)["AllowedHosts"]);
        }
        finally { Directory.Delete(root, true); }
    }
}
