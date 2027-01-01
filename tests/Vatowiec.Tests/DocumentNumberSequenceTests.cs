using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.22: następny numer faktury z dotychczasowych numerów i jedna sztuka w wierszu listy (dane fikcyjne).
public sealed class DocumentNumberSequenceTests
{
    private static string? Next(string date, params (string Number, string Date)[] issued) =>
        DocumentNumberSequence.Next([.. issued.Select(x => new IssuedNumber(x.Number, DateOnly.Parse(x.Date)))], DateOnly.Parse(date));

    [Fact]
    public void NumberContinuesTheOnlyPossibleLayout()
    {
        Assert.Equal("15/2026", Next("2026-12-26", ("14/2026", "2026-12-15"), ("1/2026", "2026-01-10"), ("13/2026", "2026-11-30")));
        Assert.Equal("1/2027", Next("2027-01-02", ("14/2026", "2026-12-15"), ("13/2026", "2026-11-30")));
        Assert.Equal("FV 004/26", Next("2026-12-26", ("FV 003/26", "2026-12-15"), ("FV 002/26", "2026-11-15")));
        // Licznik miesięczny: dalej w tym samym miesiącu, od jedynki w następnym.
        (string, string)[] monthly = [("1/09/2026", "2026-09-02"), ("2/09/2026", "2026-09-20"), ("1/10/2026", "2026-10-05"), ("2/10/2026", "2026-10-06"), ("3/10/2026", "2026-10-07")];
        Assert.Equal("4/10/2026", Next("2026-10-31", monthly));
        Assert.Equal("1/11/2026", Next("2026-11-02", monthly));
    }

    // W styczniu jedynka z pierwszego numeru pasuje też do miesiąca; liczba równa rokowi nie jest wtedy licznikiem.
    [Fact]
    public void FirstNumberOfJanuary_IsContinued()
    {
        Assert.Equal("2/2027", Next("2027-01-02", ("1/2027", "2027-01-01")));
        Assert.Equal("FV 2/27", Next("2027-01-02", ("FV 1/27", "2027-01-01")));
        Assert.Equal("6/2027", Next("2027-06-02", ("4/2027", "2027-04-01"), ("5/2027", "2027-05-01")));
        // Licznik i miesiąc są tu nie do odróżnienia — numer wpisuje użytkownik.
        Assert.Null(Next("2027-01-02", ("1/1/2027", "2027-01-01")));
    }

    [Fact]
    public void AmbiguousNumbers_GiveNothing()
    {
        Assert.Null(Next("2026-12-26"));
        Assert.Null(Next("2026-12-26", ("1/2026", "2026-12-01"), ("FV/2", "2026-12-02")));
        Assert.Null(Next("2026-12-26", ("ABC", "2026-12-01")));
        // Ta sama liczba dwa razy: licznikiem jest coś innego, czego program nie zna.
        Assert.Null(Next("2026-12-26", ("5/2026", "2026-11-01"), ("5/2026", "2026-12-01")));
    }

    [Fact]
    public void OnePieceFollowsTheAmount_AndPriceTimesQuantityGivesTheValue()
    {
        var rates = new Dictionary<int, decimal?> { [1] = 23 };
        DocumentData Type(DocumentData data, string field, string? value) => DocumentListAmounts.Set(data, field, value, rates);
        var data = new DocumentData(new DocumentHeaderData(1), Lines: [new(1, Name: "Odlew", Quantity: 1, VatRateId: 1)]);
        data = Type(data, DocumentFields.NetTotal, "1000");
        data = data with { Lines = [DocumentListAmounts.WithPrice(data.Lines![0])] };
        Assert.Equal((1000m, 1230m), (data.Lines![0].UnitPriceNet, data.Header.TotalAmount));
        data = Type(data, DocumentFields.NetTotal, "1200");
        Assert.Equal((1200m, 1200m, 276m), (data.Lines![0].UnitPriceNet, data.Lines[0].NetAmount, data.Lines[0].VatAmount));
        data = Type(data, DocumentFields.ItemQuantity, "3");
        Assert.Equal((3600m, 4428m), (data.Lines![0].NetAmount, data.Header.TotalAmount));
        data = Type(data, DocumentFields.ItemPrice, "100");
        Assert.Equal((300m, 369m), (data.Lines![0].NetAmount, data.Header.TotalAmount));
        // Wpisana wartość zostaje, a cena idzie za nią także przy kilku sztukach (§11.31): 3 × 166,667 = 500,00.
        data = Type(data, DocumentFields.NetTotal, "500");
        Assert.Equal((500m, 166.667m, 615m), (data.Lines![0].NetAmount, data.Lines[0].UnitPriceNet, data.Header.TotalAmount));
    }
}
