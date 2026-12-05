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
        // Data wpływu: dokument bez daty otrzymania jest „bez daty” — na górze w każdym miesiącu.
        Assert.Equal(new[] { N(1), N(3), N(2) }, await Numbers(TablePeriods.Received, 209912, 209912));
        // Zakres miesięcy; sortowanie użytkownika nie przesuwa dokumentów bez daty z góry.
        Assert.Equal(new[] { N(3), N(2), N(1) }, await Numbers(TablePeriods.Issue, 209911, 209912, [new("Number", true)]));
        // Autofiltr: kontrahent (nazwa na dzień wystawienia) i zakres kwoty.
        Assert.Equal(new[] { N(2) }, await Numbers(TablePeriods.Issue, 209911, 209912, filters: [new("CounterpartyName", ["Nabywca tabeli"])]));
        var amounts = await Numbers(TablePeriods.Issue, 209911, 209912, filters: [new("TotalAmount", From: "200")]);
        Assert.Equal(new[] { N(2) }, amounts);

        // Każda kolumna: sortowanie w obu kierunkach, lista wartości z liczbami.
        foreach (var column in TableCatalog.Documents.Columns)
        {
            foreach (var descending in new[] { false, true })
                Assert.Equal(3, (await Numbers(TablePeriods.Issue, 209911, 209912, [new(column.Id, descending)])).Length);
            var (rows, _) = DocumentTableQuery.Search(db, new DocumentSearchRequest(tag, Period: new(TablePeriods.Issue, 209911, 209912)), column.Id)!.Value;
            var values = await TableFiltering.Values(rows, column.Id, DocumentTableQuery.SortKey(column.Id), null, default);
            Assert.Equal(3, values.Values.Sum(v => v.Count));
        }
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
