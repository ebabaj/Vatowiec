using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.11: kwoty liczone przy wpisywaniu dokumentu ręcznie. Dane fikcyjne.
public sealed class DocumentAmountsTests
{
    private const int Taxable = 1, Exempt = 2, Rate23 = 1, Rate8 = 2, RateZw = 3;

    private static DocumentChoices Choices() => new(new DocumentLookups(
        [new(1, "FS", "Faktura sprzedaży", "Sale", null, null, null, true)], [], [], [], [],
        [new(Rate23, "23", 23m, "23%", true), new(Rate8, "8", 8m, "8%", true), new(RateZw, "ZW", null, "zw", true)],
        [new(Taxable, "TAXABLE", "Opodatkowana", true), new(Exempt, "EXEMPT", "Zwolniona", true)], [], [], [], [], [], ["PLN"]));

    private static DocumentEditor Editor(DocumentData? data = null)
    {
        var choices = Choices();
        return data is null ? new DocumentEditor(choices, null, 1) : new DocumentEditor(choices, new DocumentResponse(7, Guid.Empty, data, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AA=="));
    }

    private static LineRow Line(DocumentEditor editor, int category = Taxable, int rate = Rate23)
    {
        editor.AddLine();
        var row = editor.Lines[^1];
        row.VatCategory = editor.Choices.Find(editor.Choices.VatCategories, category);
        row.VatRate = editor.Choices.Find(editor.Choices.VatRates, rate);
        return row;
    }

    [Fact]
    public void Rules_RoundHalfUp_AndFooterFromSumsPerRate()
    {
        Assert.Equal(0.01m, DocumentAmounts.VatFromNet(0.03m, 23m)); // 0,0069 → 0,01
        Assert.Equal(0.12m, DocumentAmounts.VatFromNet(0.5m, 23m));  // 0,115 → 0,12
        Assert.Equal(18.70m, DocumentAmounts.VatFromGross(100m, 23m));
        // Podatek od sumy netto grupy, nie suma podatków pozycji: 3 × 0,03 netto → 0,02 VAT (a nie 3 × 0,01).
        var lines = Enumerable.Repeat(new DocumentAmounts.Line(Taxable, Rate23, 0.03m, 0.01m, 0.04m, false, false), 3).ToArray();
        var rates = new Dictionary<int, decimal?> { [Rate23] = 23m, [RateZw] = null };
        Assert.Equal([new DocumentAmounts.Summary(Taxable, Rate23, 0.09m, 0.02m)], DocumentAmounts.Summaries(lines, rates)!);
        // Korekta: stan przed ze znakiem minus; pozycja bez kategorii — podsumowania nie da się policzyć.
        Assert.Equal(-50m, DocumentAmounts.Summaries([new(Taxable, Rate23, 100m, null, null, false, true), new(Taxable, Rate23, 50m, null, null, false, false)], rates)![0].Net);
        Assert.Null(DocumentAmounts.Summaries([new(null, Rate23, 100m, null, null, false, false)], rates));
    }

    // Decyzja właściciela 2026-12-24 (G2): wartość liczona po zmianie użytkownika odejmuje rabat; rabat jest kwotą na pozycję.
    [Fact]
    public void Discount_IsSubtractedFromLineValue_OnlyAfterUserChange()
    {
        var editor = Editor();
        var row = Line(editor);
        row.Quantity = "2";
        row.UnitPriceNet = "100";
        row.Discount = "50";
        Assert.Equal(("150,00", "34,50", "184,50"), (row.NetAmount, row.VatAmount, row.GrossAmount));
        Assert.Equal("184,50", editor.TotalAmount);
        row.Discount = "dziesięć"; // nieczytelny — program niczego nie zgaduje
        Assert.Equal("150,00", row.NetAmount);
        row.Discount = "";
        Assert.Equal("200,00", row.NetAmount);

        var gross = Line(editor);
        gross.Discount = "23";
        gross.Quantity = "1";
        gross.UnitPriceGross = "146";
        Assert.Equal(("100,00", "23,00", "123,00"), (gross.NetAmount, gross.VatAmount, gross.GrossAmount));

        // Zapisany dokument (np. z importu) po otwarciu się nie zmienia, także gdy wystawca nie odjął rabatu.
        var saved = Editor(new DocumentData(new DocumentHeaderData(1, TotalAmount: 246m),
            Lines: [new(1, Name: "Usługa", Quantity: 2m, UnitPriceNet: 100m, Discount: 50m, NetAmount: 200m, VatAmount: 46m, VatRateId: Rate23, VatCategoryId: Taxable)]));
        Assert.Equal("200", saved.Lines[0].NetAmount);
        Assert.Equal("246", saved.TotalAmount);
    }

    [Fact]
    public void NewDocument_PriceAndQuantity_FillLineFooterAndTotal()
    {
        var editor = Editor();
        var row = Line(editor);
        row.Quantity = "3";
        row.UnitPriceNet = "10,10";
        Assert.Equal(("30,30", "6,97", "37,27"), (row.NetAmount, row.VatAmount, row.GrossAmount));
        var footer = Assert.Single(editor.VatSummaries);
        Assert.Equal((Taxable, (int?)Rate23, "30,30", "6,97"), (footer.VatCategory.Id!.Value, footer.VatRate.Id, footer.NetAmount, footer.VatAmount));
        Assert.Equal("37,27", editor.TotalAmount);

        var second = Line(editor, Exempt, RateZw);
        second.Quantity = "1";
        second.UnitPriceNet = "100";
        Assert.Equal(("100,00", "0,00", "100,00"), (second.NetAmount, second.VatAmount, second.GrossAmount));
        Assert.Equal(2, editor.VatSummaries.Count);
        Assert.Equal("137,27", editor.TotalAmount);

        row.VatRate = editor.Choices.Find(editor.Choices.VatRates, Rate8); // zmiana stawki liczy pozycję i podsumowanie od nowa
        Assert.Equal(("2,42", "32,72"), (row.VatAmount, row.GrossAmount));
        Assert.Equal("132,72", editor.TotalAmount);
        Assert.False(editor.HasAmountsNotice);
    }

    [Fact]
    public void GrossPrice_LineAndFooterFromGross()
    {
        var editor = Editor();
        var row = Line(editor);
        row.Quantity = "2";
        row.UnitPriceGross = "61,50";
        Assert.Equal(("100,00", "23,00", "123,00", true), (row.NetAmount, row.VatAmount, row.GrossAmount, row.FromGross));
        row.GrossAmount = "100"; // wpisana wartość brutto zostaje, netto i VAT z niej
        Assert.Equal(("81,30", "18,70", "100"), (row.NetAmount, row.VatAmount, row.GrossAmount));
        Assert.Equal(("81,30", "18,70", "100,00"), (editor.VatSummaries[0].NetAmount, editor.VatSummaries[0].VatAmount, editor.TotalAmount));
    }

    [Fact]
    public void LineWithoutCategory_FooterWaits_WithNotice()
    {
        var editor = Editor();
        editor.AddLine();
        var row = editor.Lines[0];
        row.VatRate = editor.Choices.Find(editor.Choices.VatRates, Rate23);
        row.Quantity = "1";
        row.UnitPriceNet = "10";
        Assert.Equal(("10,00", "2,30"), (row.NetAmount, row.VatAmount));
        Assert.Empty(editor.VatSummaries);
        Assert.Contains("kategorię VAT", editor.AmountsNotice, StringComparison.Ordinal);
        row.VatCategory = editor.Choices.Find(editor.Choices.VatCategories, Taxable);
        Assert.Equal("2,30", Assert.Single(editor.VatSummaries).VatAmount);
        Assert.False(editor.HasAmountsNotice);
    }

    // Dokument z KSeF albo z importu: odczyt niczego nie liczy, a podsumowanie poprawione przez wystawcę (inne niż z pozycji) nie idzie za pozycjami.
    [Fact]
    public void SavedDocument_NotChangedOnRead_OwnFooterStays()
    {
        var data = new DocumentData(new DocumentHeaderData(1, TotalAmount: 123.01m),
            [new DocumentLineData(1, null, "Usługa", null, 1m, 100m, null, Taxable, Rate23, null, 100m, 23m, 123m)],
            [new DocumentVatSummaryData(Taxable, Rate23, 100m, 23.01m, null)]);
        var editor = Editor(data);
        Assert.False(editor.IsDirty);
        Assert.Equal(("23.01", "123.01"), (editor.VatSummaries[0].VatAmount.Replace(',', '.'), editor.TotalAmount.Replace(',', '.')));
        Assert.True(editor.HasAmountsNotice);

        editor.Lines[0].Quantity = "2";
        Assert.Equal("200,00", editor.Lines[0].NetAmount);
        Assert.Equal("23.01", editor.VatSummaries[0].VatAmount.Replace(',', '.')); // podsumowanie wystawcy zostaje
        Assert.True(editor.CanRecalculate);
        editor.Recalculate();
        Assert.Equal(("200,00", "46,00", "246,00"), (editor.VatSummaries[0].NetAmount, editor.VatSummaries[0].VatAmount, editor.TotalAmount));
        Assert.False(editor.CanRecalculate);
    }

    // Podsumowanie zgodne z pozycjami (np. dokument skopiowany) idzie za nimi; poprawione ręcznie — przestaje.
    [Fact]
    public void ConsistentFooter_Follows_UntilEditedByHand()
    {
        var data = new DocumentData(new DocumentHeaderData(1, TotalAmount: 123m),
            [new DocumentLineData(1, null, "Usługa", null, 1m, 100m, null, Taxable, Rate23, null, 100m, 23m, 123m)],
            [new DocumentVatSummaryData(Taxable, Rate23, 100m, 23m, null)]);
        var editor = Editor(data);
        Assert.False(editor.HasAmountsNotice);
        editor.Lines[0].UnitPriceNet = "50";
        Assert.Equal(("50,00", "11,50", "61,50"), (editor.VatSummaries[0].NetAmount, editor.VatSummaries[0].VatAmount, editor.TotalAmount));
        editor.VatSummaries[0].VatAmount = "11,49";
        editor.Lines[0].UnitPriceNet = "60";
        Assert.Equal("11,49", editor.VatSummaries[0].VatAmount);
        Assert.True(editor.HasAmountsNotice);
    }

    // §11.22: dokument z kwotami w pozycjach, ale bez podsumowania VAT i wartości brutto (zapisany w tabeli przed poprawką) — braki uzupełnia otwarcie.
    [Fact]
    public void UnfinishedDocument_GetsMissingAmounts_OthersStay()
    {
        DocumentLineData line = new(1, null, "Odlew", null, 25m, 150m, null, Taxable, Rate23, null, 3750m, 862.5m, 4612.5m);
        var editor = Editor(new DocumentData(new DocumentHeaderData(1), [line, line with { LineNumber = 2, Quantity = 1m, UnitPriceNet = 100m, NetAmount = null, VatAmount = null, GrossAmount = null }]));
        Assert.True(editor.CompleteAmounts());
        Assert.Equal(("100,00", "23,00", "123,00"), (editor.Lines[1].NetAmount, editor.Lines[1].VatAmount, editor.Lines[1].GrossAmount));
        Assert.Equal((3850m, 885.5m, 4735.5m), (editor.Data().VatSummaries![0].NetAmount, editor.Data().VatSummaries![0].VatAmount, editor.Data().Header.TotalAmount));
        Assert.True(editor.IsDirty);
        DocumentData[] kept = [new(new DocumentHeaderData(1, KsefNumber: "1111111111-20990307-ABCDEF123456-01"), [line]), new(new DocumentHeaderData(1, TotalAmount: 5m), [line]),
            new(new DocumentHeaderData(1), [line], [new DocumentVatSummaryData(Taxable, Rate23, 1m, 1m, null)])];
        foreach (var data in kept) { var other = Editor(data); Assert.False(other.CompleteAmounts()); Assert.False(other.IsDirty); }
    }

    [Fact]
    public void CopyOfDocument_IsNewAndUnsaved_AmountsFollowNewPrices()
    {
        var data = new DocumentData(new DocumentHeaderData(1, Number: "FV 1/2026", TotalAmount: 123m),
            [new DocumentLineData(1, null, "Usługa", null, 1m, 100m, null, Taxable, Rate23, null, 100m, 23m, 123m)],
            [new DocumentVatSummaryData(Taxable, Rate23, 100m, 23m, null)]);
        var copy = DocumentEditor.Copy(Choices(), new DocumentResponse(7, Guid.Empty, data, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AA=="));
        Assert.Equal((true, true, "", true), (copy.IsNew, copy.IsDirty, copy.Number, copy.HasCopyNotice));
        Assert.Contains("FV 1/2026", copy.CopyNotice, StringComparison.Ordinal);
        copy.Lines[0].UnitPriceNet = "200";
        Assert.Equal(("200,00", "46,00", "246,00"), (copy.VatSummaries[0].NetAmount, copy.VatSummaries[0].VatAmount, copy.TotalAmount));
    }

    // ADR-092 §11.13: pusta data pozycji pokazuje datę z nagłówka, ale dokument jej nie dostaje.
    [Fact]
    public void EmptyLineDate_ShowsHeaderDate_NotSaved()
    {
        var editor = Editor();
        editor.IssueDate = new DateTime(2026, 12, 10);
        var row = Line(editor);
        Assert.Equal(new DateOnly(2026, 12, 10), row.Cell("LineSaleDate"));
        editor.SaleDate = new DateTime(2026, 11, 30);
        Assert.Equal(new DateOnly(2026, 11, 30), row.Cell("LineSaleDate"));
        Assert.Null(editor.Data().Lines![0].LineSaleDate);
        row.LineSaleDate = new DateTime(2026, 11, 5);
        Assert.Equal((new DateOnly(2026, 11, 5), new DateOnly(2026, 11, 5)), ((DateOnly)row.Cell("LineSaleDate")!, editor.Data().Lines![0].LineSaleDate!.Value));
    }
}

// ADR-092 §11.12: kopia dokumentu. Dane fikcyjne.
public sealed class DocumentCopyTests
{
    [Fact]
    public void Copy_KeepsContent_DropsWhatBelongsToSource()
    {
        var source = new DocumentData(
            new DocumentHeaderData(1, "1234563218-20261201-ABCDEF-01", "PLN", null, new DateOnly(2026, 12, 1), "Kraków", "FV 1/12/2026", new DateOnly(2026, 12, 1),
                TotalAmount: 123m, KsefAssignedAt: DateTimeOffset.UtcNow, Description: "Usługi", InternalNumber: "S/1/2026", Attention: "Sprawdź"),
            [new DocumentLineData(1, null, "Usługa", "usł", 1m, 100m, null, 1, 1, 4, 100m, 23m, 123m, LineUid: "uid-1")],
            [new DocumentVatSummaryData(1, 1, 100m, 23m, null)],
            [new DocumentPartyData(1, 0), new DocumentPartyData(2, 5)],
            [new DocumentRelationData(1, RelatedNumber: "FV 0/2026")],
            Payments: [new DocumentPaymentData("DUE", new DateOnly(2026, 12, 15)), new DocumentPaymentData("PAID", new DateOnly(2026, 12, 10), 123m)],
            ExchangeRates: [new DocumentExchangeRateData(1, 4.2m)]);
        var copy = DocumentCopy.Of(source);
        Assert.Equal((null, null, null, null, (string?)null), (copy.Header.KsefNumber, copy.Header.Number, copy.Header.InternalNumber, copy.Header.Attention, copy.Header.KsefAssignedAt?.ToString()));
        Assert.Equal((new DateOnly(2026, 12, 1), "Usługi", 123m, "Kraków"), (copy.Header.IssueDate!.Value, copy.Header.Description!, copy.Header.TotalAmount!.Value, copy.Header.IssuePlace!));
        Assert.Equal(("Usługa", 100m, (string?)null), (copy.Lines![0].Name!, copy.Lines[0].NetAmount!.Value, copy.Lines[0].LineUid));
        Assert.Equal(source.VatSummaries, copy.VatSummaries);
        Assert.Equal(source.Parties, copy.Parties);
        Assert.Empty(copy.Relations!);
        Assert.Empty(copy.ExchangeRates!);
        Assert.Equal("DUE", Assert.Single(copy.Payments!).PaymentKind);
    }
}
