using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-069 krok 1: słownik rejestrów VAT, mapa pól JPK_V7(3) w ref.VatFaMappings i klasyfikacja wierszy z importu.
public sealed class VatRegisterRulesTests
{
    private static JpkVatRow Row(string register, string[] markers, (string Field, decimal Value)[] amounts, DateOnly? due = null, DateOnly? paid = null) =>
        new(register, 1, "PL", "1234563218", "Fikcyjna", "FV/1", new DateOnly(2099, 10, 1), null, null, null, null,
            markers, amounts.ToDictionary(x => x.Field, x => x.Value), due, paid);

    [Fact]
    public void ImportedRows_AreClassifiedOnlyWhenUnambiguous()
    {
        Assert.Equal("Regular", JpkVatMapping.EventKind(Row("Sale", ["GTU_13"], [("K_19", 100m), ("K_20", 23m)])));
        Assert.Equal("Regular", JpkVatMapping.EventKind(Row("Purchase", [], [("K_42", 100m), ("K_43", 23m)])));
        Assert.Equal("BadDebt", JpkVatMapping.EventKind(Row("Sale", ["KorektaPodstawyOpodt"], [("K_19", -100m), ("K_20", -23m)], due: new DateOnly(2099, 6, 1))));
        Assert.Equal("BadDebtPaid", JpkVatMapping.EventKind(Row("Sale", ["KorektaPodstawyOpodt"], [("K_19", 100m), ("K_20", 23m)], paid: new DateOnly(2099, 9, 1))));
        Assert.Equal("DebtorCorr", JpkVatMapping.EventKind(Row("Purchase", [], [("K_46", -23m)])));
        Assert.Equal("DebtorPaid", JpkVatMapping.EventKind(Row("Purchase", [], [("K_47", 23m)])));
        // Niejednoznaczne: oznaczenie korekty bez dat albo korekty odliczenia K_44/K_45 obok zwykłych kwot.
        Assert.Equal("Imported", JpkVatMapping.EventKind(Row("Sale", ["KorektaPodstawyOpodt"], [("K_19", -100m)])));
        Assert.Equal("Imported", JpkVatMapping.EventKind(Row("Purchase", [], [("K_42", 100m), ("K_43", 23m), ("K_44", 5m)])));
    }

    [Fact]
    public void JpkMapRows_AcceptOnlyFieldCodesOfTheirSide()
    {
        var map = DocumentDictionaries.Find("VatFaMappings")!;
        Dictionary<string, string[]> Check(params (string Column, string Value)[] values) =>
            DocumentDictionaries.Validate(map, values.Append(("SchemaVersion", JpkV7Fields.SchemaVersion)).Append(("VatCategoryId", "1"))
                .ToDictionary(x => x.Item1, x => (string?)x.Item2));

        Assert.Empty(Check(("NetField", "K_19"), ("VatField", "K_20")));
        Assert.Empty(Check(("NetField", "K_11"), ("NetSubsetField", "K_12")));
        Assert.Empty(Check(("BuyerNetField", "K_31"), ("BuyerVatField", "K_32"), ("NetField", "K_10")));
        Assert.Empty(Check(("NetField", JpkV7Fields.SaleMargin), ("AnnotationField", "MR_UZ")));
        Assert.Contains("NetField", Check(("NetField", "K_20")).Keys);
        Assert.Contains("BuyerVatField", Check(("BuyerNetField", "K_23"), ("BuyerVatField", "K_16")).Keys);
        Assert.Contains("NetSubsetField", Check(("NetSubsetField", "K_12")).Keys);
        Assert.Contains("VatPlnField", Check(("NetField", "K_19"), ("VatPlnField", "P_14_1W")).Keys);
        Assert.Contains("AnnotationField", Check(("AnnotationField", "GTU_01")).Keys);
        // Wiersze mapy FA(3) nie mają pól strony nabywcy ani pola „w tym”.
        Assert.Contains("BuyerNetField", DocumentDictionaries.Validate(map, new Dictionary<string, string?>
        { ["SchemaVersion"] = "FA(3)", ["VatCategoryId"] = "1", ["BuyerNetField"] = "K_23" }).Keys);
        // Kod pola sprzedaży marżowej mieści się w kolumnie varchar(32) (wcześniej varchar(16)).
        Assert.True(JpkV7Fields.SaleMargin.Length is > 16 and <= 32);
    }

    [Fact]
    public void Registers_AndDocumentKinds_CheckPurchaseOnlySettingsAndProofCodes()
    {
        var registers = DocumentDictionaries.Find("VatRegisters")!;
        Assert.Empty(DocumentDictionaries.Validate(registers, new Dictionary<string, string?>
        { ["Code"] = "PALIWO", ["Name"] = "Paliwo", ["Kind"] = "Purchase", ["DeductionPercent"] = "50", ["ApplyProportion"] = "true" }));
        var sale = DocumentDictionaries.Validate(registers, new Dictionary<string, string?>
        { ["Code"] = "EKSPORT", ["Kind"] = "Sale", ["DeductionPercent"] = "100", ["MarginPurchases"] = "true", ["FixedAssets"] = "false" });
        Assert.Equal(new[] { "DeductionPercent", "MarginPurchases" }, sale.Keys.Order());
        Assert.Contains("Kind", DocumentDictionaries.Validate(registers, new Dictionary<string, string?> { ["Code"] = "X" }).Keys);
        Assert.Contains("Kind", DocumentDictionaries.Validate(registers, new Dictionary<string, string?> { ["Code"] = "X", ["Kind"] = "Both" }).Keys);

        var kinds = DocumentDictionaries.Find("DocumentKinds")!;
        Dictionary<string, string[]> Kind(string direction, string proof) => DocumentDictionaries.Validate(kinds, new Dictionary<string, string?>
        { ["Symbol"] = "XX", ["Name"] = "Fikcyjny", ["Direction"] = direction, ["JpkProofCode"] = proof });
        Assert.DoesNotContain("JpkProofCode", Kind("Sale", "RO").Keys);
        Assert.Contains("JpkProofCode", Kind("Purchase", "RO").Keys);
        Assert.Contains("JpkProofCode", Kind("Sale", "VAT_RR").Keys);
        Assert.DoesNotContain("JpkProofCode", Kind("Purchase", "VAT_RR").Keys);
        Assert.Contains("JpkProofCode", Kind("Sale", "XYZ").Keys);
    }
}
