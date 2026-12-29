using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §4.1–4.3: zmiana jednego pola dokumentu bez bazy — reszta treści zostaje, suma stopki VAT się nie zmienia.
public sealed class DocumentFieldEditsTests
{
    private const int Buyer = 2;

    private static DocumentData Data(params DocumentLineData[] lines) => new(new DocumentHeaderData(1, Number: "F/1"), Lines: lines,
        VatSummaries: [.. lines.GroupBy(x => (x.VatCategoryId, x.VatRateId)).Select(g => new DocumentVatSummaryData(g.Key.VatCategoryId!.Value, g.Key.VatRateId, g.Sum(x => x.NetAmount), g.Sum(x => x.VatAmount)))]);
    private static DocumentLineData Line(int number, decimal net, decimal vat, int? category = 1, int? rate = 5) =>
        new(LineNumber: number, VatCategoryId: category, VatRateId: rate, NetAmount: net, VatAmount: vat);
    private static string? Current(DocumentData data, string field, int? line = null) => DocumentFieldEdits.Current(data, field, line, Buyer);
    private static DocumentData Apply(DocumentData data, string field, string? value, int? line = null) => DocumentFieldEdits.Apply(data, field, value, line, Buyer);
    private static string Refused(Action action) => Assert.Throws<DocumentFieldException>(action).Code;

    [Fact]
    public void LineCategory_SplitsSummaryExactly_AndMergesBack()
    {
        var data = Data(Line(1, 100, 23), Line(2, 50, 11.50m));
        var split = Apply(data, DocumentFields.VatCategory, "7", 2);
        Assert.Equal("1,7", Current(split, DocumentFields.VatCategory));
        Assert.Equal([(1, 100m, 23m), (7, 50m, 11.50m)], split.VatSummaries!.Select(x => (x.VatCategoryId, x.NetAmount!.Value, x.VatAmount!.Value)));
        var merged = Apply(split, DocumentFields.VatCategory, "1", 2);
        Assert.Equal((1, 150m, 34.50m), (merged.VatSummaries!.Single().VatCategoryId, merged.VatSummaries!.Single().NetAmount, merged.VatSummaries!.Single().VatAmount));
        Assert.Equal("7", Current(Apply(split, DocumentFields.VatCategory, "7"), DocumentFields.VatCategory));
    }

    // §11.15: „tylko puste” wpisuje opis wyłącznie dokumentowi bez opisu.
    [Fact]
    public void Fill_DescriptionOnlyWhenEmpty()
    {
        var data = Data(Line(1, 100, 23));
        Assert.Equal("Najem", DocumentFieldEdits.Fill(data, DocumentFields.Description, "Najem").Header.Description);
        var described = data with { Header = data.Header with { Description = "Własny" } };
        Assert.Equal(described, DocumentFieldEdits.Fill(described, DocumentFields.Description, "Najem"));
        Assert.Equal(data, DocumentFieldEdits.Fill(data, DocumentFields.Description, null));
    }

    // §4.7: „tylko puste” nie zastępuje żadnej wypełnionej kategorii, także pojedynczej pozycji.
    [Fact]
    public void Fill_CompletesOnlyEmptyCategories()
    {
        static DocumentData Fill(DocumentData data, string field, string value) => DocumentFieldEdits.Fill(data, field, value);
        var data = Data(Line(1, 100, 23), Line(2, 50, 11.50m));
        Assert.Equal(data, Fill(data, DocumentFields.VatCategory, "7"));
        var partly = data with { Lines = [data.Lines![0] with { AccountingCategoryId = 4 }, data.Lines[1]] };
        Assert.Equal([4, 9], Fill(partly, DocumentFields.AccountingCategory, "9").Lines!.Select(x => x.AccountingCategoryId!.Value));
        // Pozycja bez kategorii: podsumowanie zostaje, jeśli ma już jej grupę; innej grupy program nie wymyśla.
        var open = data with { Lines = [data.Lines[0], data.Lines[1] with { VatCategoryId = null }] };
        var filled = Fill(open, DocumentFields.VatCategory, "1");
        Assert.Equal((1, data.VatSummaries), (filled.Lines![1].VatCategoryId, filled.VatSummaries));
        Assert.Equal("vat_summary_split", Refused(() => Fill(open, DocumentFields.VatCategory, "7")));
        // Kategoria tylko w podsumowaniu to dokument wypełniony; bez żadnej kategorii uzupełniają się wszystkie pozycje.
        var bare = data with { Lines = [.. data.Lines.Select(x => x with { VatCategoryId = null })] };
        Assert.Equal(bare, Fill(bare, DocumentFields.VatCategory, "7"));
        Assert.Equal("7", Current(Fill(bare with { VatSummaries = null }, DocumentFields.VatCategory, "7"), DocumentFields.VatCategory));
        // Dokument bez treści (dodany jako wiersz listy) dostaje pierwszą pozycję; z samym podsumowaniem VAT — nie.
        Assert.Equal(new DocumentLineData(1, AccountingCategoryId: 9), Assert.Single(Fill(Data(), DocumentFields.AccountingCategory, "9").Lines!));
        Assert.Equal("document_without_lines", Refused(() => Fill(data with { Lines = [] }, DocumentFields.AccountingCategory, "9")));
    }

    [Fact]
    public void RowFields_ChangeOneCell_AppendAtTheEnd_AndRejectWrongValues()
    {
        const string net = DocumentRowFields.LinePrefix + "NetAmount", summary = DocumentRowFields.SummaryPrefix;
        var data = Data(Line(1, 100, 23), Line(5, 50, 11.50m));
        var changed = Apply(data, net, "120.5", 1);
        Assert.Equal("120.5", Current(changed, net, 1));
        Assert.Equal(data.Lines![0] with { NetAmount = 120.5m, GrossAmount = 143.5m }, changed.Lines![0]); // stawka nieznana: kwota VAT zostaje
        Assert.Same(data.Lines[1], changed.Lines[1]);
        Assert.Same(data.VatSummaries, changed.VatSummaries); // podsumowanie idzie za pozycjami osobno (DocumentListAmounts.Follow)
        Assert.Null(Current(data, net, 3));
        Assert.Equal((6, 7m), (Apply(data, net, "7", 3).Lines![2].LineNumber, Apply(data, net, "7", 3).Lines![2].NetAmount));
        Assert.Equal("document_line_not_found", Refused(() => Current(data, net, 4)));
        Assert.Equal("validation_failed", Refused(() => Apply(data, net, "sto", 1)));
        Assert.Equal("validation_failed", Refused(() => Apply(data, summary + "NetAmount", "1", 2)));
        Assert.Equal(7, Apply(data, summary + "VatCategory", "7", 2).VatSummaries![1].VatCategoryId);
        Assert.Equal("validation_failed", Refused(() => Apply(data, summary + "VatCategory", null, 1)));
        // Każda kolumna tabel pod listą ma swoje pole; kategorie pozycji idą osobnymi polami, bo zmieniają też podsumowanie i księgę.
        Assert.Equal(TableCatalog.DocumentLines.Columns.Select(x => x.Id).Except(DocumentFields.Lines).Order(), DocumentRowFields.LineColumns.Order());
        Assert.Equal(TableCatalog.DocumentVatSummaries.Columns.Select(x => x.Id).Order(), DocumentRowFields.SummaryColumns.Order());
    }

    [Fact]
    public void LineCategory_WhenSummaryDoesNotMatchLines_IsRefused()
    {
        // Faktura z błędem wystawcy: 100 + 22 — program kwot sam nie rozkłada, ale całą grupę przenosi.
        var data = Data(Line(1, 100, 23), Line(2, 50, 11.50m)) with { VatSummaries = [new(1, 5, 150, 34)] };
        Assert.Equal("vat_summary_split", Refused(() => Apply(data, DocumentFields.VatCategory, "7", 2)));
        Assert.Equal((7, 34m), (Apply(data, DocumentFields.VatCategory, "7").VatSummaries!.Single().VatCategoryId, Apply(data, DocumentFields.VatCategory, "7").VatSummaries!.Single().VatAmount));
    }

    [Fact]
    public void PaymentAndCounterparty_ChangeOnlyTheirRow()
    {
        var data = Data(Line(1, 100, 23)) with
        {
            Parties = [new(1, 0), new(Buyer, 10)],
            Payments = [new(DocumentPaymentKind.Due, PaymentMethodCode: "TRANSFER")]
        };
        var due = Apply(data, DocumentFields.PaymentDue, "2026-12-24");
        Assert.Equal(("TRANSFER", new DateOnly(2026, 12, 24)), (due.Payments!.Single().PaymentMethodCode, due.Payments!.Single().Date!.Value));
        // ADR-069 §7.3: data zapłaty ma własny wiersz; termin i forma zostają, a wyczyszczona data usuwa pusty wiersz.
        var paid = Apply(data, DocumentFields.PaidDate, "2026-12-27");
        Assert.Equal([new(DocumentPaymentKind.Due, PaymentMethodCode: "TRANSFER"), new(DocumentPaymentKind.Paid, new(2026, 12, 27))], paid.Payments!);
        Assert.Equal("2026-12-27", Current(paid, DocumentFields.PaidDate));
        Assert.Equal(data.Payments!, Apply(paid, DocumentFields.PaidDate, null).Payments!);
        var part = data with { Payments = [new(DocumentPaymentKind.Paid, new(2026, 12, 1), 50)] };
        Assert.Equal(new DocumentPaymentData(DocumentPaymentKind.Paid, null, 50), Apply(part, DocumentFields.PaidDate, null).Payments!.Single());
        Assert.Equal("document_field_form", Refused(() => Apply(data with { Payments = [new(DocumentPaymentKind.Paid), new(DocumentPaymentKind.Paid)] }, DocumentFields.PaidDate, "2026-12-24")));
        // ADR-049 §7.3: sama forma płatności (bez terminu) — zmiana w tym samym wierszu, wyczyszczenie usuwa pusty wiersz, a zapłata nie zmienia formy dokumentu.
        var only = data with { Payments = [new(DocumentPaymentKind.Paid, new(2026, 12, 1), 50), new(DocumentPaymentKind.Method, PaymentMethodCode: "CARD")] };
        Assert.Equal("CARD", Current(only, DocumentFields.PaymentMethod));
        Assert.Equal([only.Payments![0], new(DocumentPaymentKind.Method, PaymentMethodCode: "CASH")], Apply(only, DocumentFields.PaymentMethod, "CASH").Payments!);
        Assert.Equal([only.Payments[0]], Apply(only, DocumentFields.PaymentMethod, null).Payments!);
        Assert.Equal("CARD", Current(only with { Payments = [new(DocumentPaymentKind.Paid, PaymentMethodCode: "CASH"), only.Payments[1]] }, DocumentFields.PaymentMethod));
        Assert.Equal([0, 11], Apply(data, DocumentFields.Counterparty, "11").Parties!.Select(x => x.ContractorId));
        Assert.Equal("document_field_form", Refused(() => Apply(data with { Parties = [.. data.Parties!, new(Buyer, 12)] }, DocumentFields.Counterparty, "11")));
        Assert.Equal("document_field_form", Refused(() => Apply(data with { Payments = [new(DocumentPaymentKind.Due), new(DocumentPaymentKind.Due)] }, DocumentFields.PaymentDue, "2026-12-24")));
        Assert.Equal("validation_failed", Refused(() => Apply(data, DocumentFields.IssueDate, "24.12.2026")));
        Assert.Equal("document_line_not_found", Refused(() => Current(data, DocumentFields.VatCategory, 2)));
        Assert.Equal("document_without_lines", Refused(() => Apply(data with { Lines = null }, DocumentFields.AccountingCategory, "3")));
    }

    [Fact]
    public async Task Questions_RepeatRequestWithToken_AndStopWithoutConsent()
    {
        var tokens = new List<string?>();
        Task<string> Save(string? token)
        {
            tokens.Add(token);
            return tokens.Count > 2 ? Task.FromResult("zapisano") : throw new ApiException(409, "Pytanie")
            {
                Code = DocumentConfirmation.Code,
                Confirmation = new("t" + tokens.Count, [new("vat_sent", "Zmienić?")])
            };
        }
        Assert.Equal("zapisano", await DocumentQuestions.Ask(Save, _ => Task.FromResult(true)));
        Assert.Equal([null, "t1", "t2"], tokens);
        tokens.Clear();
        Assert.Null(await DocumentQuestions.Ask(Save, _ => Task.FromResult(false)));
        Assert.Null(await DocumentQuestions.Ask(Save, null));
    }
}
