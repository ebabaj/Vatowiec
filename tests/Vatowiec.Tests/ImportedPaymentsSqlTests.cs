using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// ADR-049 §7.3: forma płatności z importu w dokumencie i na liście dokumentów. Dane fikcyjne, transakcja wycofywana.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class ImportedPaymentsSqlTests
{
    private const string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private const string Term = "<TerminPlatnosci><Termin>2099-01-20</Termin></TerminPlatnosci>", Form = "<FormaPlatnosci>6</FormaPlatnosci>";
    private const string Other = "<PlatnoscInna>1</PlatnoscInna><OpisPlatnosci>Barter fikcyjny</OpisPlatnosci>";

    [PreservedVatSqlFact]
    public async Task Ksef_FormWithoutTerm_IsSavedAndListed()
    {
        await using var f = await Fixture.Open();
        async Task<(DocumentResponse Document, DocumentListItem Item)> Import(Func<string, string> change)
        {
            var number = "FP/" + Guid.NewGuid().ToString("N")[..8];
            var document = await Review20261224SqlTests.FromKsef(f, number, new(2099, 1, 5), change);
            using var response = await f.Edit.PostAsJsonAsync(Root + "/documents/search", new DocumentSearchRequest(number, Limit: 10));
            return (document, Assert.Single((await response.Content.ReadFromJsonAsync<DocumentListItem[]>(Web))!));
        }
        var method = await f.Db.PaymentMethods.ToDictionaryAsync(x => x.Code, x => x.Name);

        var only = await Import(xml => xml.Replace(Term, ""));
        Assert.Equal([new(DocumentPaymentKind.Method, PaymentMethodCode: "TRANSFER")], only.Document.Data.Payments!);
        Assert.Equal(("TRANSFER", method["TRANSFER"], null), (only.Item.PaymentMethodCode, only.Item.PaymentMethodName, only.Item.PaymentDueDate));

        var other = await Import(xml => xml.Replace(Term, "").Replace(Form, Other));
        Assert.Equal([new(DocumentPaymentKind.Method, PaymentMethodCode: "OTHER")], other.Document.Data.Payments!);
        Assert.Contains("Barter fikcyjny", other.Document.Data.Header.Notes);
        Assert.Equal(method["OTHER"], other.Item.PaymentMethodName);

        // Zapłata częściowa z własną formą nie zmienia formy faktury; zapłata bez formy zostaje bez formy.
        var partial = await Import(xml => xml.Replace(Term, "<ZnacznikZaplatyCzesciowej>1</ZnacznikZaplatyCzesciowej><ZaplataCzesciowa><KwotaZaplatyCzesciowej>10.00</KwotaZaplatyCzesciowej>" +
            "<DataZaplatyCzesciowej>2099-01-06</DataZaplatyCzesciowej><FormaPlatnosci>1</FormaPlatnosci></ZaplataCzesciowa><ZaplataCzesciowa><KwotaZaplatyCzesciowej>20.00</KwotaZaplatyCzesciowej>" +
            "<DataZaplatyCzesciowej>2099-01-07</DataZaplatyCzesciowej></ZaplataCzesciowa>"));
        Assert.Equal([(DocumentPaymentKind.Paid, "CASH"), (DocumentPaymentKind.Paid, null), (DocumentPaymentKind.Method, "TRANSFER")],
            partial.Document.Data.Payments!.Select(x => (x.PaymentKind, x.PaymentMethodCode)));
        Assert.Equal("TRANSFER", partial.Item.PaymentMethodCode);

        var none = await Import(xml => xml.Replace(Form, ""));
        Assert.Equal((DocumentPaymentKind.Due, null), Assert.Single(none.Document.Data.Payments!.Select(x => (x.PaymentKind, x.PaymentMethodCode))));
        Assert.Null(none.Item.PaymentMethodName);
    }

    [PreservedVatSqlFact]
    public async Task FakturaXl_FormWithoutTerm_IsSaved_UnknownNameStaysInNotes()
    {
        await using var f = await Fixture.Open();
        static FakturaXlImporter.Staged Staged(long id, string number, string form)
        {
            var xml = FakturaXlTests.Document(0, false, number, "Fikcyjny Nabywca", FakturaXlTests.BuyerNip, 100m).Replace("<termin_platnosci_data>2099-10-19</termin_platnosci_data>", "")
                .Replace("<data_oplacenia>2099-10-10</data_oplacenia>", "")
                .Replace("<rodzaj_platnosci>Przelew</rodzaj_platnosci>", $"<rodzaj_platnosci>{form}</rodzaj_platnosci>");
            xml = Regex.Replace(xml, "<kwota_oplacona>.*?</kwota_oplacona>", "");
            return new(id, false, xml, FakturaXlImporter.Hash(xml));
        }
        var import = new VatRegisterImport { Period = 209910, FormCode = "FAKTURAXL", FileName = "FakturaXL", FileHash = new string('B', 64), ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" };
        f.Db.VatRegisterImports.Add(import);
        await f.Db.SaveChangesAsync();
        var importer = new FakturaXlImporter(f.Db, new IbanNetBankAccountValidator());
        var (plan, error) = await importer.Analyze([Staged(901, "FP 1/10/2099", "Przelew"), Staged(902, "FP 2/10/2099", "Przelewy24"), Staged(903, "FP 3/10/2099", "")], default);
        Assert.Null(error);
        Assert.Contains(plan!.Warnings, x => x.Contains("„Przelewy24”", StringComparison.Ordinal));
        await importer.Execute(plan, new FakeRates(), import.Id, f.Owner.Id, Guid.NewGuid(), "Fikcyjny", "fakturaxl-test", DateTimeOffset.UtcNow, default);
        f.Db.ChangeTracker.Clear();
        async Task<(string? Notes, string[] Payments)> Saved(string number)
        {
            var document = await f.Db.Documents.AsNoTracking().SingleAsync(x => x.Number == number);
            return (document.Notes, [.. (await f.Db.DocumentPayments.AsNoTracking().Where(x => x.DocumentId == document.Id).ToListAsync()).Select(x => x.PaymentKind + ":" + x.PaymentMethodCode)]);
        }
        var (known, unknown, none) = (await Saved("FP 1/10/2099"), await Saved("FP 2/10/2099"), await Saved("FP 3/10/2099"));
        Assert.Equal((null, "METHOD:TRANSFER"), (known.Notes, Assert.Single(known.Payments)));
        Assert.Contains("Forma płatności w FakturaXL: Przelewy24", unknown.Notes);
        Assert.Empty(unknown.Payments);
        Assert.Equal((null, 0), (none.Notes, none.Payments.Length));
    }
}
