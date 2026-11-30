using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Tests;

// ADR-049: model tabel dokumentów w bazie firmy (etap „tylko baza”).
public sealed class DocumentModelTests
{
    private static CompanyDbContext Company() => new CompanyDbContextFactory().CreateDbContext([]);

    [Fact]
    public void DocumentTables_LiveInCompanySchemasWithoutCompanyIdOrCascades()
    {
        using var company = Company();
        var documentTypes = new[] { typeof(Document), typeof(DocumentLine), typeof(DocumentVatSummary), typeof(DocumentParty),
            typeof(DocumentRelation), typeof(DocumentDescription), typeof(DocumentBankAccount), typeof(DocumentPayment),
            typeof(DocumentSettlement), typeof(DocumentExchangeRate), typeof(DocumentKind), typeof(DocumentPartyRole),
            typeof(DocumentRelationKind), typeof(NumberingSeries), typeof(NumberingCounter) };
        foreach (var type in documentTypes)
        {
            var entity = company.Model.FindEntityType(type)!;
            Assert.Equal("doc", entity.GetSchema());
            Assert.Null(entity.FindProperty("CompanyId"));
            Assert.Equal(new[] { "Id" }, entity.FindPrimaryKey()!.Properties.Select(x => x.Name));
        }
        foreach (var type in new[] { typeof(VatRate), typeof(VatCategory), typeof(VatFaMapping), typeof(GtuCode), typeof(ProcedureCode),
                     typeof(AccountingCategory), typeof(DocumentDescriptionKind), typeof(ExchangeRateKind) })
            Assert.Equal("ref", company.Model.FindEntityType(type)!.GetSchema());
        Assert.Equal("core", company.Model.FindEntityType(typeof(Product))!.GetSchema());
        Assert.Equal("core", company.Model.FindEntityType(typeof(ProductGroup))!.GetSchema());
        var newTypes = documentTypes.Concat(new[] { typeof(VatRate), typeof(VatCategory), typeof(VatFaMapping), typeof(GtuCode),
            typeof(ProcedureCode), typeof(AccountingCategory), typeof(DocumentDescriptionKind), typeof(ExchangeRateKind), typeof(Product), typeof(ProductGroup) });
        foreach (var fk in newTypes.SelectMany(x => company.Model.FindEntityType(x)!.GetForeignKeys()))
            Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior);
    }

    [Fact]
    public void VatRegisterTables_AreSeparateFromDocumentAndKeyedByJpkCodes()
    {
        // ADR-051: rejestr VAT w oddzielnych tabelach, kwoty i oznaczenia kodami pól JPK.
        using var company = Company();
        var types = new[] { typeof(VatRegisterImport), typeof(VatRegisterEntry), typeof(VatRegisterAmount), typeof(VatRegisterMarker), typeof(VatRegisterImportContractor) };
        foreach (var type in types)
        {
            var entity = company.Model.FindEntityType(type)!;
            Assert.Equal("doc", entity.GetSchema());
            Assert.Null(entity.FindProperty("CompanyId"));
            Assert.All(entity.GetForeignKeys(), x => Assert.Equal(DeleteBehavior.NoAction, x.DeleteBehavior));
        }
        Assert.Null(company.Model.FindEntityType(typeof(Document))!.FindProperty("Period"));
        var entry = company.Model.FindEntityType(typeof(VatRegisterEntry))!;
        Assert.True(entry.FindProperty(nameof(VatRegisterEntry.ImportId))!.IsNullable);
        Assert.Contains(entry.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(Document));
        Assert.Contains(company.Model.FindEntityType(typeof(VatRegisterAmount))!.GetIndexes(),
            x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(new[] { "EntryId", "Field" }));
        Assert.Contains(company.Model.FindEntityType(typeof(VatRegisterMarker))!.GetIndexes(),
            x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(new[] { "EntryId", "Code" }));
    }

    [Fact]
    public void LineAndPaymentReferences_StayInsideTheSameDocument()
    {
        using var company = Company();
        static string[] Columns(IForeignKey fk) => fk.Properties.Select(x => x.Name).ToArray();
        var lines = company.Model.FindEntityType(typeof(DocumentLine))!;
        var payments = company.Model.FindEntityType(typeof(DocumentPayment))!;
        Assert.Contains(lines.GetKeys(), x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "DocumentId", "Id" }));
        Assert.Contains(payments.GetKeys(), x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "DocumentId", "Id" }));
        var description = company.Model.FindEntityType(typeof(DocumentDescription))!.GetForeignKeys().Single(x => x.PrincipalEntityType == lines);
        Assert.Equal(new[] { "DocumentId", "DocumentLineId" }, Columns(description));
        var rates = company.Model.FindEntityType(typeof(DocumentExchangeRate))!.GetForeignKeys().ToArray();
        Assert.Equal(new[] { "DocumentId", "DocumentLineId" }, Columns(rates.Single(x => x.PrincipalEntityType == lines)));
        Assert.Equal(new[] { "DocumentId", "DocumentPaymentId" }, Columns(rates.Single(x => x.PrincipalEntityType == payments)));
    }

    [Fact]
    public void Header_RequiresOnlyKindAndTechnicalColumns()
    {
        using var company = Company();
        var header = company.Model.FindEntityType(typeof(Document))!;
        var required = header.GetProperties().Where(x => !x.IsNullable).Select(x => x.Name).OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(new[] { "CreatedAtUtc", "DocumentKindId", "Id", "RowVersion", "UpdatedAtUtc" }, required);
        var normalized = header.FindProperty(nameof(Document.NumberNormalized))!;
        Assert.Contains("UPPER(REPLACE([Number]", normalized.GetComputedColumnSql());
        Assert.True(normalized.GetIsStored());
        var ksef = header.GetIndexes().Single(x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "KsefNumber" }));
        Assert.True(ksef.IsUnique);
        Assert.Equal("[KsefNumber] IS NOT NULL", ksef.GetFilter());
    }

    [Fact]
    public void Script_HasInternalChecksSeedsAndOwnCompany()
    {
        using var company = Company();
        var sql = company.GetService<IMigrator>().GenerateScript();
        foreach (var expected in new[]
                 {
                     "[doc].[Documents]", "[doc].[DocumentLines]", "[doc].[DocumentVatSummaries]", "[doc].[DocumentParties]",
                     "[doc].[DocumentRelations]", "[doc].[DocumentDescriptions]", "[doc].[DocumentBankAccounts]",
                     "[doc].[DocumentPayments]", "[doc].[DocumentSettlements]", "[doc].[DocumentExchangeRates]",
                     "[doc].[NumberingSeries]", "[doc].[NumberingCounters]", "[ref].[VatFaMappings]", "[core].[Products]",
                     "CK_DocumentKinds_Direction", "CK_DocumentPayments_Kind", "CK_DocumentSettlements_Kind",
                     "CK_NumberingSeries_ResetPeriod", "CK_NumberingSeries_DateSource", "CK_Products_ProductType",
                     "CK_Contractors_OwnCompanyActive", "SET IDENTITY_INSERT core.Contractors ON", "N'Moja firma'",
                     "('MOBILE', N'Płatność mobilna'", "P_PMarzy_3_3", "Adnotacje/NoweSrodkiTransportu/P_42_5", "GTU_13", "B_MPV_PROWIZJA"
                 })
            Assert.Contains(expected, sql);
        // Wartości ze wzoru FA(3) bez zamkniętych list w bazie (ADR-049 zasada 3).
        Assert.DoesNotContain("CK_DocumentKinds_InvoiceKind", sql);
        Assert.Contains(Contractor.OwnCompanyPlaceholderName, sql);
    }

    [Fact]
    public void Seeds_MatchAdr049StartingDictionaries()
    {
        using var company = Company();
        var model = company.GetService<IDesignTimeModel>().Model;
        int Count<T>() => model.FindEntityType(typeof(T))!.GetSeedData().Count();
        Assert.Equal(29, Count<DocumentKind>());
        Assert.Equal(18, Count<DocumentPartyRole>());
        Assert.Equal(4, Count<DocumentRelationKind>());
        Assert.Equal(27, Count<DocumentDescriptionKind>());
        Assert.Equal(5, Count<ExchangeRateKind>());
        Assert.Equal(10, Count<VatRate>());
        Assert.Equal(15, Count<VatCategory>());
        Assert.Equal(18, Count<VatFaMapping>());
        Assert.Equal(13, Count<GtuCode>());
        Assert.Equal(8, Count<ProcedureCode>());
        var kinds = model.FindEntityType(typeof(DocumentKind))!.GetSeedData().ToArray();
        // Dokument pierwotny wskazuje rodzaj korekty (FS → FKS), korekta nie wskazuje niczego.
        Assert.Equal(2, kinds.Single(x => (string)x["Symbol"]! == "FS")["CorrectionKindId"]);
        Assert.Null(kinds.Single(x => (string)x["Symbol"]! == "FKS")["CorrectionKindId"]);
        var categories = model.FindEntityType(typeof(VatCategory))!.GetSeedData()
            .Where(x => (bool)x["RequiresVatEu"]!).Select(x => (string)x["Code"]!).OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(new[] { "EU_SERV", "WDT" }, categories);
        var methods = model.FindEntityType(typeof(PaymentMethod))!.GetSeedData().ToDictionary(x => (string)x["Code"]!, x => (byte?)x["FaPaymentForm"]);
        Assert.Equal((byte)6, methods["TRANSFER"]); Assert.Equal((byte)1, methods["CASH"]); Assert.Equal((byte)2, methods["CARD"]);
        Assert.Null(methods["OFFSET"]); Assert.Null(methods["OTHER"]);
    }

    [Fact]
    public void ContractorDetails_AcceptOwnCompanyId()
    {
        Assert.Equal(0, Contractor.OwnCompanyId);
        _ = new ContractorBankAccount(Contractor.OwnCompanyId, "PL61109010140000071219812874");
        _ = new ContractorContact(Contractor.OwnCompanyId, "Księgowość");
        _ = new ContractorTradeTerms(Contractor.OwnCompanyId, "Sale");
        Assert.Throws<ArgumentException>(() => new ContractorBankAccount(-1, "PL61109010140000071219812874"));
    }
}
