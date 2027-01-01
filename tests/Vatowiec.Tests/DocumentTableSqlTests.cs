using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 5: tabele dokumentów i skrzynki KSeF na prawdziwym SQL Server (transakcje wycofywane):
// podział na miesiące wg wybranej daty, dokumenty bez daty na górze, sortowanie, autofiltr, każda kolumna.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentTableSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task Documents_MonthByDateKind_UndatedOnTop_SortFilterAndEveryColumn()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        var tag = "FX/TBL" + Guid.NewGuid().ToString("N")[..6] + "/";
        var kinds = await db.DocumentKinds.ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var buyer = new Contractor("FIXTURE-TBL-" + Guid.NewGuid().ToString("N")[..10], "Nabywca tabeli", "PL");
        db.Contractors.Add(buyer); await db.SaveChangesAsync();
        var november = new Document { DocumentKindId = kinds["FS"], Number = tag + "1", IssueDate = new(2099, 11, 15), TotalAmount = 100m };
        var december = new Document
        {
            DocumentKindId = kinds["FS"],
            Number = tag + "2",
            IssueDate = new(2099, 12, 3),
            SaleDate = new(2099, 11, 28),
            ReceivedDate = new(2099, 12, 5),
            TotalAmount = 250m
        };
        var undated = new Document { DocumentKindId = kinds["FS"], Number = tag + "3" };
        db.Documents.AddRange(november, december, undated); await db.SaveChangesAsync();
        db.DocumentParties.Add(new DocumentParty { DocumentId = december.Id, PartyRoleId = 2, ContractorId = buyer.Id });
        await db.SaveChangesAsync();

        async Task<string?[]> Numbers(string kind, int from, int to, TableSort[]? sort = null, TableFilter[]? filters = null)
        {
            var request = new DocumentSearchRequest(tag, Limit: 201, Period: new(kind, from, to), Sort: sort, Filters: filters);
            var (rows, leading) = DocumentTableQuery.Search(db, request, null)!.Value;
            return await TableSorting.Apply(rows, sort ?? [], DocumentTableQuery.SortKey, DocumentTableQuery.UniqueKey, leading)
                .Select(x => x.Document.Number).ToArrayAsync();
        }
        string N(int i) => tag + i;

        // Bez daty — w każdym miesiącu, na górze; potem rosnąco po dacie podziału.
        Assert.Equal(new[] { N(3), N(2) }, await Numbers(TablePeriods.Issue, 209912, 209912));
        Assert.Equal(new[] { N(3), N(1) }, await Numbers(TablePeriods.Issue, 209911, 209911));
        // Data operacji: brak → data wystawienia (listopad: 15.11 wystawienia, 28.11 operacji).
        Assert.Equal(new[] { N(3), N(1), N(2) }, await Numbers(TablePeriods.Operation, 209911, 209911));
        // Data wpływu (ADR-092 §11.25): sprzedaż — zawsze data wystawienia, choć dokument ma inną datę otrzymania; bez żadnej daty — w każdym miesiącu.
        Assert.Equal(new[] { N(3), N(2) }, await Numbers(TablePeriods.Received, 209912, 209912));
        Assert.Equal(new[] { N(3), N(1) }, await Numbers(TablePeriods.Received, 209911, 209911));
        // Zakup: z numerem KSeF — dzień nadania numeru w Polsce (30.11 23:30 UTC to już 1.12), bez niego data otrzymania, a bez niej wystawienia.
        var bought = tag + "Z";
        Document Purchase(int i, DateOnly? issued, DateOnly? received, string? ksef = null) => new()
        {
            DocumentKindId = kinds["FZ"],
            Number = bought + i,
            IssueDate = issued,
            ReceivedDate = received,
            KsefNumber = ksef,
            KsefAssignedAt = ksef is null ? null : new(2099, 11, 30, 23, 30, 0, TimeSpan.Zero)
        };
        db.Documents.AddRange(Purchase(1, new(2099, 11, 20), null, "FX-KSEF-" + tag), Purchase(2, new(2099, 11, 21), new(2099, 12, 4)), Purchase(3, new(2099, 11, 22), null),
            Purchase(4, new(2099, 11, 23), new(2099, 11, 25), "FX-KSEF4-" + tag));
        await db.SaveChangesAsync();
        async Task<string?[]> Bought(int month)
        {
            var (rows, leading) = DocumentTableQuery.Search(db, new DocumentSearchRequest(bought, Limit: 201, Period: new(TablePeriods.Received, month, month)), null)!.Value;
            return await TableSorting.Apply(rows, [], DocumentTableQuery.SortKey, DocumentTableQuery.UniqueKey, leading).Select(x => x.Document.Number).ToArrayAsync();
        }
        Assert.Equal(new[] { bought + 1, bought + 4, bought + 2 }, await Bought(209912));
        Assert.Equal(new[] { bought + 3 }, await Bought(209911));
        // Ta sama reguła w kliencie (§11.26, znak ⚠ przy miesiącu VAT).
        foreach (var kind in TablePeriods.DateKinds)
            foreach (var month in new[] { 209911, 209912 })
                foreach (var prefix in new[] { bought, tag })
                {
                    var (rows, _) = DocumentTableQuery.Search(db, new DocumentSearchRequest(prefix, Limit: 201, Period: new(kind, month, month)), null)!.Value;
                    Assert.All(await DocumentTableQuery.Items(db, rows, default), x => Assert.True(x.PeriodDate(kind) is not { } date || TablePeriods.Of(date) == month, $"{x.Number} {kind} {month}"));
                }
        // Liczby przy zakładkach miesięcy według tej samej daty.
        var counts = (await DocumentTableQuery.Months(db, new(TablePeriods.Received, 209911, 209912), default))!;
        Assert.Equal((2, 4), (counts.Single(x => x.Period == 209911).Total, counts.Single(x => x.Period == 209912).Total));
        db.Documents.RemoveRange(await db.Documents.Where(x => x.Number!.StartsWith(bought)).ToListAsync()); await db.SaveChangesAsync();
        // Zakres miesięcy; sortowanie użytkownika nie przesuwa dokumentów bez daty z góry.
        Assert.Equal(new[] { N(3), N(2), N(1) }, await Numbers(TablePeriods.Issue, 209911, 209912, [new("Number", true)]));
        // Autofiltr: kontrahent (nazwa na dzień wystawienia) i zakres kwoty.
        Assert.Equal(new[] { N(2) }, await Numbers(TablePeriods.Issue, 209911, 209912, filters: [new("CounterpartyName", ["Nabywca tabeli"])]));
        var amounts = await Numbers(TablePeriods.Issue, 209911, 209912, filters: [new("TotalAmount", From: "200")]);
        Assert.Equal(new[] { N(2) }, amounts);

        // ADR-079 §9: kolumny dodatkowe — adres rejestrowy kontrahenta na dzień wystawienia (nie nowszy), pierwsza pozycja
        // (bez pozycji „stan przed”), sumy stopki VAT i ewidencja VAT.
        var older = new ContractorAddress(buyer.Id, 1) { Street = "Fikcyjna", BuildingNo = "1", ApartmentNo = "7", City = "Testowo", ValidFrom = new(2099, 1, 1) };
        var newer = new ContractorAddress(buyer.Id, 1) { Street = "Nowa", ApartmentNo = "9", City = "Późniejsze", ValidFrom = new(2100, 1, 1) };
        db.ContractorAddresses.AddRange(older, newer);
        var category = await db.VatCategories.Select(x => x.Id).FirstAsync();
        db.DocumentLines.AddRange(
            new DocumentLine { DocumentId = december.Id, LineNumber = 1, Name = "Stan przed", IsBeforeCorrection = true },
            new DocumentLine { DocumentId = december.Id, LineNumber = 2, Name = "Usługa druga", Quantity = 1m },
            new DocumentLine { DocumentId = december.Id, LineNumber = 1, Name = "Usługa pierwsza", Quantity = 2.5m, Unit = "h", UnitPriceNet = 80m, NetAmount = 200m });
        db.DocumentVatSummaries.AddRange(
            new DocumentVatSummary { DocumentId = december.Id, VatCategoryId = category, NetAmount = 150m, VatAmount = 34.5m },
            new DocumentVatSummary { DocumentId = december.Id, VatCategoryId = category, NetAmount = 50m, VatAmount = 11.5m });
        await db.SaveChangesAsync();
        var row = await DocumentTableQuery.Rows(db).SingleAsync(x => x.Document.Id == december.Id);
        Assert.Equal(("Fikcyjna", "1", "7", "Testowo"), (row.CounterpartyStreet, row.CounterpartyBuildingNo, row.CounterpartyApartmentNo, row.CounterpartyCity));
        Assert.Equal((buyer.Code, "PL", "Sprzedaż"), (row.CounterpartyCode, row.CounterpartyCountry, row.DirectionName));
        Assert.Equal(("Usługa pierwsza", 2.5m, "h", 80m, 200m, 2), (row.FirstLineName, row.FirstLineQuantity, row.FirstLineUnit, row.FirstLineUnitPriceNet, row.FirstLineNetAmount, row.LineCount));
        Assert.Equal((200m, 46m, false, false), (row.NetTotal, row.VatTotal, row.InVatRegister, row.InLedger));
        var bare = await DocumentTableQuery.Rows(db).SingleAsync(x => x.Document.Id == november.Id);
        Assert.Equal(((decimal?)null, 0, (string?)null, (string?)null), (bare.NetTotal, bare.LineCount, bare.FirstLineName, bare.CounterpartyApartmentNo));
        Assert.Equal(new[] { N(2) }, await Numbers(TablePeriods.Issue, 209911, 209912, filters: [new("CounterpartyApartmentNo", ["7"])]));

        // Każda kolumna: sortowanie w obu kierunkach, lista wartości z liczbami.
        foreach (var column in TableCatalog.Documents.Columns)
        {
            foreach (var descending in new[] { false, true })
                Assert.Equal(3, (await Numbers(TablePeriods.Issue, 209911, 209912, [new(column.Id, descending)])).Length);
            var (rows, _) = DocumentTableQuery.Search(db, new DocumentSearchRequest(tag, Period: new(TablePeriods.Issue, 209911, 209912)), column.Id)!.Value;
            var values = await TableFiltering.Values(rows, column.Id, DocumentTableQuery.SortKey(column.Id), null, default);
            Assert.Equal(3, values.Values.Sum(v => v.Count));
        }

        // ADR-092 §11.21: dokumenty kontrahenta — wszystkie okresy, dowolna rola strony albo wystawca.
        var other = new Contractor("FIXTURE-TBL-" + Guid.NewGuid().ToString("N")[..10], "Inny kontrahent", "PL");
        db.Contractors.Add(other); await db.SaveChangesAsync();
        db.DocumentParties.Add(new DocumentParty { DocumentId = november.Id, PartyRoleId = 2, ContractorId = other.Id });
        var recipient = await db.DocumentPartyRoles.Where(x => x.Id != 1 && x.Id != 2).Select(x => x.Id).FirstAsync();
        db.DocumentParties.Add(new DocumentParty { DocumentId = november.Id, PartyRoleId = recipient, ContractorId = buyer.Id });
        undated.AuthorContractorId = buyer.Id;
        await db.SaveChangesAsync();
        async Task<string?[]> Of(int contractor) => await DocumentTableQuery.Search(db, new DocumentSearchRequest(ContractorId: contractor), null)!.Value.Rows
            .OrderBy(x => x.Document.Number).Select(x => x.Document.Number).ToArrayAsync();
        Assert.Equal(new[] { N(1), N(2), N(3) }, await Of(buyer.Id));
        Assert.Equal(new[] { N(1) }, await Of(other.Id));

        // ADR-092 §11.32: dokumenty towaru — tylko pozycje powiązane z kartoteką, sprzedaż i zakup, każdy dokument raz.
        var product = new Product { Name = "Towar " + tag }; var unused = new Product { Name = "Inny " + tag };
        db.Products.AddRange(product, unused); await db.SaveChangesAsync();
        db.DocumentLines.AddRange(new DocumentLine { DocumentId = december.Id, ProductId = product.Id, Name = "A" }, new DocumentLine { DocumentId = december.Id, ProductId = product.Id, Name = "B" },
            new DocumentLine { DocumentId = undated.Id, ProductId = product.Id }, new DocumentLine { DocumentId = november.Id, Name = product.Name });
        await db.SaveChangesAsync();
        async Task<int[]> With(int id) => await DocumentTableQuery.Search(db, new DocumentSearchRequest(ProductId: id), null)!.Value.Rows.Select(x => x.Document.Id).Order().ToArrayAsync();
        Assert.Equal(new[] { december.Id, undated.Id }.Order(), await With(product.Id));
        Assert.Empty(await With(unused.Id));

        Assert.Null(DocumentTableQuery.Search(db, new DocumentSearchRequest(Period: new("Paid", 209912, 209912)), null));
        Assert.Null(DocumentTableQuery.Search(db, new DocumentSearchRequest(Period: new(TablePeriods.Issue, 209912, 209911)), null));
        Assert.Null(DocumentTableQuery.Search(db, new DocumentSearchRequest(Sort: [new("RowVersion")]), null));
    }

    [PreservedVatSqlFact]
    public async Task KsefInbox_MonthByIssueOrAcquisition_SortFilterAndEveryColumn()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        var box = new KsefDownload { Status = KsefDownloadStatus.Done, RequestedAtUtc = DateTimeOffset.UtcNow };
        db.KsefDownloads.Add(box); await db.SaveChangesAsync();
        var tag = Guid.NewGuid().ToString("N")[..10];
        KsefInvoice Invoice(int i, DateOnly? issued, DateTimeOffset? acquired) => new()
        {
            KsefNumber = $"FX-{tag}-{i}",
            Role = KsefRoles.Buyer,
            InvoiceNumber = $"FV/{i}",
            InvoiceType = "Vat",
            IssueDate = issued,
            AcquisitionAtUtc = acquired,
            SellerName = "Dostawca " + i,
            GrossAmount = 100m * i,
            Currency = "PLN",
            DownloadId = box.Id
        };
        // 3: wystawiona 30.11, wpływ 1.12 00:30 czasu polskiego (30.11 23:30 UTC) — grudzień wg wpływu.
        db.KsefInvoices.AddRange(Invoice(1, new(2099, 11, 10), new(2099, 11, 10, 9, 0, 0, TimeSpan.Zero)),
            Invoice(2, null, null), Invoice(3, new(2099, 11, 30), new(2099, 11, 30, 23, 30, 0, TimeSpan.Zero)));
        await db.SaveChangesAsync();
        var mine = new TableFilter("KsefNumber", [$"FX-{tag}-1", $"FX-{tag}-2", $"FX-{tag}-3"]);

        async Task<string?[]> Numbers(string kind, int month, TableSort[]? sort = null, TableFilter? extra = null)
        {
            var request = new KsefInvoiceSearchRequest(KsefRoles.Buyer, new(kind, month, month), Sort: sort, Filters: extra == null ? [mine] : [mine, extra]);
            var (rows, leading) = KsefTableQuery.Search(db, request, null)!.Value;
            return await TableSorting.Apply(rows, sort ?? [], KsefTableQuery.SortKey, KsefTableQuery.UniqueKey, leading).Select(x => x.InvoiceNumber).ToArrayAsync();
        }

        Assert.Equal(new[] { "FV/2", "FV/1", "FV/3" }, await Numbers(TablePeriods.Issue, 209911));
        Assert.Equal(new[] { "FV/2", "FV/1" }, await Numbers(TablePeriods.Received, 209911));
        Assert.Equal(new[] { "FV/2", "FV/3" }, await Numbers(TablePeriods.Received, 209912));
        Assert.Equal(new[] { "FV/2", "FV/1", "FV/3" }, await Numbers(TablePeriods.Operation, 209911)); // brak daty operacji — data wystawienia
        Assert.Equal(new[] { "FV/2", "FV/3", "FV/1" }, await Numbers(TablePeriods.Issue, 209911, [new("GrossAmount", true)]));
        Assert.Equal(new[] { "FV/3" }, await Numbers(TablePeriods.Issue, 209911, extra: new("GrossAmount", From: "250")));
        Assert.Equal(new[] { "FV/2", "FV/1", "FV/3" }, await Numbers(TablePeriods.Issue, 209911, extra: new("InDocuments", ["false"])));

        foreach (var column in TableCatalog.KsefInvoices.Columns)
        {
            foreach (var descending in new[] { false, true })
                Assert.Equal(3, (await Numbers(TablePeriods.Issue, 209911, [new(column.Id, descending)])).Length);
            if (!TableFilters.HasValueList(column)) continue;
            var (rows, _) = KsefTableQuery.Search(db, new KsefInvoiceSearchRequest(KsefRoles.Buyer, new(TablePeriods.Issue, 209911, 209911), Filters: [mine]), column.Id)!.Value;
            var values = await TableFiltering.Values(rows, column.Id, KsefTableQuery.SortKey(column.Id), null, default);
            if (column.Id == "KsefNumber") Assert.True(values.Values.Sum(v => v.Count) >= 3); // bez własnego filtra — cały miesiąc
            else Assert.Equal(3, values.Values.Sum(v => v.Count));
        }
        Assert.Null(KsefTableQuery.Search(db, new KsefInvoiceSearchRequest("Other", new(TablePeriods.Issue, 209911, 209911)), null));
    }
}
