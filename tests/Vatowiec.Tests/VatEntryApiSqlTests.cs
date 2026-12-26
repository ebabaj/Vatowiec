using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-069 krok 2: „Do ewidencji” przez API na fikcyjnej fakturze — propozycja, prawa, zapis z idempotencją, ochrona przed
// podwójnym ujęciem pozycji, zmiana z wersją i audytem, ręczna zmiana kwot, wycofanie, „rozpatrzono w całości”
// i blokada usunięcia dokumentu. Wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class VatEntryApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    [PreservedVatSqlFact]
    public async Task ProposeSaveReplayUpdateWithdrawAndReview_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatentry-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatentry-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var readerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(readerClient, reader.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);
        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var fs = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS");
        Assert.Equal(VatRegister.SaleId, fs.DefaultSaleVatRegisterId);

        // Faktura sprzedaży z pozycją z listopada (P_6A) i pozycją bez daty (data sprzedaży z nagłówka — grudzień).
        var data = new DocumentData(new DocumentHeaderData(fs.Id, Number: "FIX-ADR069/" + Guid.NewGuid().ToString("N")[..8], IssueDate: new(2026, 12, 7),
                SaleDate: new(2026, 12, 1), AuthorContractorId: Contractor.OwnCompanyId),
            Lines: [new(LineNumber: 1, Name: "Usługa listopadowa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23, LineSaleDate: new(2026, 11, 19)),
                    new(LineNumber: 2, Name: "Usługa grudniowa", VatCategoryId: kr, VatRateId: rate, NetAmount: 200, VatAmount: 46)],
            VatSummaries: [new(kr, rate, 300, 69)]);
        using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        var register = root + $"/documents/{document.Id}/vat-register";

        // Propozycja: odczyt wystarczy; dwa wiersze — listopad i grudzień.
        using (var asReader = await readerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web))
            Assert.Equal(HttpStatusCode.OK, asReader.StatusCode);
        var proposal = (await (await ownerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
        Assert.Equal(new[] { (202611, 100m, 23m), (202612, 200m, 46m) },
            proposal.Entries.Select(x => (x.Period, x.Amounts.Single(a => a.Field == "K_19").Amount, x.Amounts.Single(a => a.Field == "K_20").Amount)));
        var save = new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries);
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PostAsJsonAsync(register, save, Web)).StatusCode);

        // Zapis, ponowienie tej samej operacji (ten sam wynik), ta sama operacja z inną treścią i drugi wpis tych samych pozycji.
        VatDocumentRegister saved;
        using (var response = await ownerClient.PostAsJsonAsync(register, save, Web))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            saved = (await response.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!;
        }
        Assert.Equal(2, saved.Entries.Length);
        Assert.Equal(VatCoverageStates.Full, Assert.Single(saved.Coverage).State);
        using (var replay = await ownerClient.PostAsJsonAsync(register, save, Web))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
            Assert.Equal(saved.Entries.Select(x => x.Id), (await replay.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!.Entries.Select(x => x.Id));
        }
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PostAsJsonAsync(register, save with { Entries = [save.Entries[0]] }, Web)).StatusCode);
        using (var twice = await ownerClient.PostAsJsonAsync(register, save with { OperationId = Guid.NewGuid() }, Web))
        {
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Contains("vat_entry_line_registered", await twice.Content.ReadAsStringAsync());
        }
        var again = (await (await ownerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
        Assert.Empty(again.Entries);
        Assert.Contains(again.Warnings, x => x.Contains("już w ewidencji sprzedaży"));
        var stored = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == document.Id).OrderBy(x => x.Period).ToListAsync();
        Assert.Equal((new DateOnly(2026, 11, 19), new DateOnly(2026, 12, 7), VatEntryEventKind.Regular), (stored[0].SaleDate!.Value, stored[0].IssueDate!.Value, stored[0].EventKind));
        Assert.Equal(1, await db.VatRegisterEntryLines.CountAsync(x => x.EntryId == stored[0].Id && x.Ordinal == 1));

        // Zmiana miesiąca i oznaczeń: wersja, audyt; nieaktualna wersja — konflikt.
        var december = saved.Entries.Single(x => x.Period == 202612);
        var change = new VatEntryUpdateRequest(december.RowVersion, 202701, december.VatRegisterId, december.SaleDate, december.Amounts, ["TP"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PutAsJsonAsync(root + $"/vat-register/entries/{december.Id}", change, Web)).StatusCode);
        VatDocumentRegister moved;
        using (var response = await ownerClient.PutAsJsonAsync(root + $"/vat-register/entries/{december.Id}", change, Web))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            moved = (await response.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!;
        }
        var movedEntry = moved.Entries.Single(x => x.Id == december.Id);
        Assert.Equal((202701, "TP", (DateTimeOffset?)null), (movedEntry.Period, string.Join(",", movedEntry.Markers), movedEntry.ManualChangedAtUtc));
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(root + $"/vat-register/entries/{december.Id}", change, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PutAsJsonAsync(root + $"/vat-register/entries/{december.Id}",
            change with { RowVersion = movedEntry.RowVersion, VatRegisterId = VatRegister.PurchaseId }, Web)).StatusCode);
        // Ręczna zmiana kwot bez zmiany objętej części stopki — dokument „do sprawdzenia”.
        using (var manual = await ownerClient.PutAsJsonAsync(root + $"/vat-register/entries/{december.Id}",
            change with { RowVersion = movedEntry.RowVersion, Amounts = [new("K_19", 150), new("K_20", 34.50m)] }, Web))
        {
            Assert.Equal(HttpStatusCode.OK, manual.StatusCode);
            var after = (await manual.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!;
            Assert.NotNull(after.Entries.Single(x => x.Id == december.Id).ManualChangedAtUtc);
            Assert.Equal(VatCoverageStates.Check, Assert.Single(after.Coverage).State);
            movedEntry = after.Entries.Single(x => x.Id == december.Id);
        }

        // Dokument z ewidencją: bez zgody nic się nie usuwa (ADR-092 §11.24).
        var documentVersion = Uri.EscapeDataString(Convert.ToBase64String((await db.Documents.AsNoTracking().SingleAsync(x => x.Id == document.Id)).RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.DeleteAsync(root + $"/documents/{document.Id}?rowVersion={documentVersion}")).StatusCode);

        // Wycofanie listopadowego wiersza — dokument ujęty częściowo; decyzja „rozpatrzono w całości” i jej wycofanie.
        var november = saved.Entries.Single(x => x.Period == 202611);
        using (var withdrawn = await ownerClient.DeleteAsync(root + $"/vat-register/entries/{november.Id}?rowVersion={Uri.EscapeDataString(november.RowVersion)}"))
        {
            Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
            Assert.DoesNotContain((await withdrawn.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!.Entries, x => x.Id == november.Id);
        }
        Assert.False(await db.VatRegisterEntryLines.AnyAsync(x => x.EntryId == november.Id));
        VatDocumentCoverage reviewed;
        using (var review = await ownerClient.PutAsJsonAsync(register + "/coverage/Sale", new VatCoverageRequest("Fikcyjna uwaga"), Web))
        {
            Assert.Equal(HttpStatusCode.OK, review.StatusCode);
            reviewed = Assert.Single((await review.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!.Coverage);
        }
        Assert.Equal((VatCoverageStates.Reviewed, "Fikcyjna uwaga"), (reviewed.State, reviewed.ReviewNote));
        Assert.Equal(HttpStatusCode.Conflict, (await ownerClient.PutAsJsonAsync(register + "/coverage/Sale", new VatCoverageRequest("Druga"), Web)).StatusCode);
        using (var undo = await ownerClient.DeleteAsync(register + $"/coverage/Sale?rowVersion={Uri.EscapeDataString(reviewed.ReviewRowVersion!)}"))
            Assert.Equal(VatCoverageStates.Check, Assert.Single((await undo.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!.Coverage).State);

        // Audyt: dwa wpisy, trzy zmiany (miesiąc, kwoty — zmiana bez różnicy nie liczy się), wycofanie, decyzja i jej wycofanie.
        var audit = await db.DocumentChanges.AsNoTracking().Where(x => x.ActorId == owner.Id && x.RecordType != "Document").ToListAsync();
        Assert.Equal(2, audit.Count(x => x.RecordType == "VatRegisterEntry" && x.BeforeJson == null));
        Assert.Equal(2, audit.Count(x => x.RecordType == "VatRegisterEntry" && x.BeforeJson != null && x.AfterJson != null));
        Assert.Single(audit, x => x.RecordType == "VatRegisterEntry" && x.AfterJson == null && x.RecordId == november.Id);
        Assert.Equal(2, audit.Count(x => x.RecordType == "VatRegisterCoverage"));

        // Po wycofaniu całej ewidencji dokument da się usunąć.
        using (var last = await ownerClient.DeleteAsync(root + $"/vat-register/entries/{december.Id}?rowVersion={Uri.EscapeDataString(movedEntry.RowVersion)}"))
            Assert.Equal(HttpStatusCode.OK, last.StatusCode);
        documentVersion = Uri.EscapeDataString(Convert.ToBase64String((await db.Documents.AsNoTracking().SingleAsync(x => x.Id == document.Id)).RowVersion));
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteAsync(root + $"/documents/{document.Id}?rowVersion={documentVersion}")).StatusCode);

        // WNT bez stawki. Starszy klient z kwotami, ale bez potwierdzenia stawki, nie może ominąć kontroli propozycji.
        var fz = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FZ");
        var wnt = await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "WNT");
        var purchase = new DocumentData(new DocumentHeaderData(fz.Id, Number: "WNT/" + Guid.NewGuid().ToString("N")[..8],
            IssueDate: new(2026, 12, 1), ReceivedDate: new(2026, 12, 1)), VatSummaries: [new(wnt.Id, null, 100, 0)]);
        using var createdPurchase = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(purchase, OperationId: Guid.NewGuid()), Web);
        Assert.True(createdPurchase.IsSuccessStatusCode, await createdPurchase.Content.ReadAsStringAsync());
        var id = (await createdPurchase.Content.ReadFromJsonAsync<DocumentResponse>(Web))!.Id;
        var path = root + $"/documents/{id}/vat-register";
        async Task<VatEntryProposal> WntProposal(int? rateId)
        {
            using var response = await ownerClient.PostAsJsonAsync(path + "/proposal",
                new VatEntryProposalRequest(VatRegister.SaleId, VatRegister.PurchaseId, BuyerRateId: rateId), Web);
            return (await response.Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
        }
        Assert.Empty((await WntProposal(null)).Entries);
        var chosen = await WntProposal(rate);
        Assert.Equal(2, chosen.Entries.Length);
        using var refused = await ownerClient.PostAsJsonAsync(path, new VatEntrySaveRequest(Guid.NewGuid(), chosen.DocumentRowVersion,
            [.. chosen.Entries.Select(x => x with { BuyerRateId = null })]), Web);
        Assert.Contains("vat_rate_required", await refused.Content.ReadAsStringAsync());
        Assert.False(await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == id));
        using var accepted = await ownerClient.PostAsJsonAsync(path, new VatEntrySaveRequest(Guid.NewGuid(), chosen.DocumentRowVersion, chosen.Entries), Web);
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());
    }

    // ADR-069 krok 3 (§8): ekran Rejestry VAT — lista pomocnicza, „Do ewidencji”, tabela z Lp. JPK i łączeniem części,
    // sortowanie i autofiltr kwot pól K na serwerze, sumy całego wyniku. Miesiące 2099 — poza danymi developerskimi.
    [PreservedVatSqlFact]
    public async Task RegistersScreenSearchTotalsAndPending_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatscreen-owner-" + Guid.NewGuid().ToString("N") };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatscreen-reader-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
            | CompanyPermission.ViewContractors | CompanyPermission.VerifyRegistries));
        system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
        await system.SaveChangesAsync();
        using var ownerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var readerClient = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(ownerClient, owner.UserName!, password); await GusConfigurationSqlTests.Login(readerClient, reader.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);
        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var fs = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS");
        Assert.True(await db.CompanyProfiles.AsNoTracking().Select(x => x.JpkMergeEntryParts).SingleAsync());

        async Task<DocumentResponse> Create(string number, DateOnly issue, params DocumentLineData[] lines)
        {
            var data = new DocumentData(new DocumentHeaderData(fs.Id, Number: number, IssueDate: issue, SaleDate: issue, AuthorContractorId: Contractor.OwnCompanyId),
                Lines: lines, VatSummaries: [new(kr, rate, lines.Sum(x => x.NetAmount), lines.Sum(x => x.VatAmount))]);
            using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            return (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        }
        var tag = Guid.NewGuid().ToString("N")[..6];
        var single = await Create("FIX-REJ-A/" + tag, new(2099, 10, 5), new DocumentLineData(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 100, VatAmount: 23));
        var parts = await Create("FIX-REJ-B/" + tag, new(2099, 10, 26),
            new DocumentLineData(LineNumber: 1, Name: "Część 1", VatCategoryId: kr, VatRateId: rate, NetAmount: 50, VatAmount: 11.50m, LineSaleDate: new(2099, 10, 2)),
            new DocumentLineData(LineNumber: 2, Name: "Część 2", VatCategoryId: kr, VatRateId: rate, NetAmount: 40, VatAmount: 9.20m, LineSaleDate: new(2099, 10, 25)));

        // Lista pomocnicza: oba dokumenty poza ewidencją (odczyt wystarczy).
        async Task<VatPendingDocument[]> Pending(HttpClient client)
        {
            using var response = await client.PostAsJsonAsync(root + "/vat-register/pending", new VatPendingRequest("Sale", 209910, 209910), Web);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return [.. (await response.Content.ReadFromJsonAsync<VatPendingDocument[]>(Web))!.Where(x => x.DocumentId == single.Id || x.DocumentId == parts.Id)];
        }
        var pending = await Pending(readerClient);
        Assert.Equal(2, pending.Length);
        Assert.All(pending, x => Assert.Equal(VatCoverageStates.None, x.State));
        Assert.Equal(90m, pending.Single(x => x.DocumentId == parts.Id).MissingNet);
        // ADR-092 §3.4: liczby przy zakładkach miesięcy.
        async Task<int> Waiting()
        {
            using var response = await readerClient.PostAsJsonAsync(root + "/vat-register/pending/months", new VatPendingRequest("Sale", 209901, 209912), Web);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<DocumentMonthCount[]>(Web))!.SingleOrDefault(x => x.Period == 209910)?.Incomplete ?? 0;
        }
        var waiting = await Waiting();
        Assert.True(waiting >= 2);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/vat-register/pending", new VatPendingRequest("Sale", 209913, 209913), Web)).StatusCode);

        foreach (var document in new[] { single, parts })
        {
            var register = root + $"/documents/{document.Id}/vat-register";
            var proposal = (await (await ownerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
            Assert.Empty(proposal.Blocking!);
            Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries), Web)).StatusCode);
        }
        Assert.Empty(await Pending(ownerClient));
        Assert.Equal(waiting - 2, await Waiting());

        // Tabela: kolejność pliku JPK — części dokumentu B mają wspólną Lp. i miejsce według najpóźniejszej daty (25.10).
        var period = new TablePeriod(TablePeriods.VatPeriod, 209910, 209910);
        var request = new VatEntrySearchRequest("Sale", null, period);
        async Task<VatEntryTableItem[]> Search(VatEntrySearchRequest value, HttpClient? client = null)
        {
            using var response = await (client ?? ownerClient).PostAsJsonAsync(root + "/vat-register/entries/search", value, Web);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return [.. (await response.Content.ReadFromJsonAsync<VatEntryTableItem[]>(Web))!.Where(x => x.DocumentId == single.Id || x.DocumentId == parts.Id)];
        }
        var rows = await Search(request, readerClient);
        Assert.Equal(new[] { single.Id, parts.Id, parts.Id }, rows.Select(x => x.DocumentId));
        Assert.Equal(rows[1].JpkLp, rows[2].JpkLp);
        Assert.Equal(rows[0].JpkLp + 1, rows[1].JpkLp);
        Assert.Equal((100m, 23m), (rows[0].Amounts.Single(a => a.Field == "K_19").Amount, rows[0].TaxTotal));
        Assert.Equal(VatRegister.SaleId, rows[0].VatRegisterId);
        Assert.Equal(new[] { new DateOnly(2099, 10, 2), new DateOnly(2099, 10, 25) }, rows.Skip(1).Select(x => x.SaleDate!.Value));

        // Sortowanie i autofiltr po kwocie pola K (podzapytanie po kodzie pola).
        var sorted = await Search(request with { Sort = [new("K_19", true)] });
        Assert.Equal(new[] { 100m, 50m, 40m }, sorted.Select(x => x.Amounts.Single(a => a.Field == "K_19").Amount));
        var filtered = await Search(request with { Filters = [new("K_19", From: "45")] });
        Assert.Equal(2, filtered.Length);
        Assert.Equal(new[] { single.Id }, (await Search(request with { Filters = [new("DocumentNumber", Values: ["FIX-REJ-A/" + tag])] })).Select(x => x.DocumentId));
        using (var values = await ownerClient.PostAsJsonAsync(root + "/vat-register/entries/column-values",
            new VatEntryColumnValuesRequest(request with { Filters = [new("DocumentNumber", Values: ["FIX-REJ-A/" + tag, "FIX-REJ-B/" + tag])] }, "K_19"), Web))
        {
            Assert.Equal(HttpStatusCode.OK, values.StatusCode);
            var list = (await values.Content.ReadFromJsonAsync<TableColumnValuesResponse>(Web))!;
            Assert.Equal(new[] { "40", "50", "100" }, list.Values.Where(x => x.Value != null).Select(x => decimal.Parse(x.Value!, System.Globalization.CultureInfo.InvariantCulture).ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/vat-register/entries/column-values",
            new VatEntryColumnValuesRequest(request, VatEntryTable.JpkLp), Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/vat-register/entries/search",
            request with { Register = "Purchase", Filters = [new("K_19", From: "1")] }, Web)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ownerClient.PostAsJsonAsync(root + "/vat-register/entries/search",
            request with { Period = period with { DateKind = TablePeriods.Issue } }, Web)).StatusCode);

        // Sumy całego wyniku (tu: tylko dokumenty testu): 3 wiersze ewidencji, 2 wiersze pliku JPK (łączenie części).
        using (var totals = await ownerClient.PostAsJsonAsync(root + "/vat-register/entries/totals",
            request with { Filters = [new("DocumentNumber", Values: ["FIX-REJ-A/" + tag, "FIX-REJ-B/" + tag])] }, Web))
        {
            Assert.Equal(HttpStatusCode.OK, totals.StatusCode);
            var sums = (await totals.Content.ReadFromJsonAsync<VatEntryTotals>(Web))!;
            Assert.Equal((3, 2, 190m, 43.70m, 43.70m), (sums.Rows, sums.JpkRows, sums.Amounts.Single(a => a.Field == "K_19").Amount,
                sums.Amounts.Single(a => a.Field == "K_20").Amount, sums.TaxTotal));
        }

        // Uwaga właściciela 2026-12-13: kolumny „wszystko, co się da” — numer faktury, ID wiersza i dokumentu, daty zapisu.
        var byDocument = await Search(request with
        {
            Filters = [new("DocumentId", Values: [single.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)])],
            Sort = [new("KsefNumber", false), new("CreatedAt", true)]
        });
        Assert.Equal(single.Id, Assert.Single(byDocument).DocumentId);
        Assert.Equal(("FIX-REJ-A/" + tag, (string?)null), (byDocument[0].InvoiceNumber, byDocument[0].KsefNumber));
        Assert.NotNull(byDocument[0].CreatedAt);

        // Status VAT dostawców okresu JPK: sprzedawcy dokumentów z wierszami rejestru zakupu (bez własnej firmy).
        var fz = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FZ");
        var sellerRole = (await db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Seller")).Id;
        var polish = new Contractor(null, "Fikcyjny dostawca " + tag, "PL"); polish.SetIdentifiers("1234563218", null, null);
        var foreign = new Contractor(null, "Fikcyjny dostawca DE " + tag, "DE");
        db.Contractors.AddRange(polish, foreign); await db.SaveChangesAsync();
        foreach (var supplier in new[] { polish, foreign })
        {
            var data = new DocumentData(new DocumentHeaderData(fz.Id, Number: $"FIX-ZAK/{supplier.Id}/{tag}", IssueDate: new(2099, 10, 3), ReceivedDate: new(2099, 10, 4)),
                Parties: [new DocumentPartyData(sellerRole, supplier.Id)], VatSummaries: [new(kr, rate, 10, 2.30m)]);
            using var created = await ownerClient.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
            var register = root + $"/documents/{(await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!.Id}/vat-register";
            var proposal = (await (await ownerClient.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
            Assert.Equal(HttpStatusCode.Created, (await ownerClient.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries), Web)).StatusCode);
        }
        async Task<VatSupplierItem[]> Suppliers(HttpClient client) =>
            [.. (await client.GetFromJsonAsync<VatSupplierItem[]>(root + "/vat-register/suppliers?from=209910&to=209910", Web))!.Where(x => x.ContractorId == polish.Id || x.ContractorId == foreign.Id)];
        var suppliers = await Suppliers(readerClient);
        Assert.Equal(2, suppliers.Length);
        var mf = suppliers.Single(x => x.ContractorId == polish.Id);
        Assert.Equal(("MfStatus", 1, (VerificationResponse?)null), (mf.Operation, mf.Entries, mf.LastCheck));
        var outside = suppliers.Single(x => x.ContractorId == foreign.Id);
        Assert.Null(outside.Operation); Assert.NotNull(outside.Note);
        Assert.Equal(HttpStatusCode.BadRequest, (await readerClient.GetAsync(root + "/vat-register/suppliers?from=209913&to=209913")).StatusCode);
        // Sprawdzenie zwykłym zapisem sprawdzenia kontrahenta (tu atrapa rejestru) — lista pokazuje je jako ostatnie.
        Assert.Equal(HttpStatusCode.Forbidden, (await readerClient.PostAsJsonAsync(root + $"/contractors/{polish.Id}/verifications",
            new VerificationRequest(Guid.NewGuid(), "MfStatus", mf.RowVersion, StateDate: new(2026, 12, 1)), Web)).StatusCode);
        using (var verified = await ownerClient.PostAsJsonAsync(root + $"/contractors/{polish.Id}/verifications",
            new VerificationRequest(Guid.NewGuid(), "MfStatus", mf.RowVersion, StateDate: new(2026, 12, 1)), Web))
            Assert.True(verified.IsSuccessStatusCode, await verified.Content.ReadAsStringAsync());
        var checkedSupplier = (await Suppliers(ownerClient)).Single(x => x.ContractorId == polish.Id);
        Assert.Equal(("MfStatus", "Mock", new DateOnly(2026, 12, 1)), (checkedSupplier.LastCheck!.Operation, checkedSupplier.LastCheck.Environment, checkedSupplier.LastCheck.StateDate));

        // Wycofanie części — dokument B ujęty częściowo na liście pomocniczej.
        var withdrawn = rows[1];
        Assert.Equal(HttpStatusCode.OK, (await ownerClient.DeleteAsync(root + $"/vat-register/entries/{withdrawn.Id}?rowVersion={Uri.EscapeDataString(withdrawn.RowVersion)}")).StatusCode);
        var partial = Assert.Single(await Pending(ownerClient));
        Assert.Equal((parts.Id, VatCoverageStates.Partial, 50m, 11.50m), (partial.DocumentId, partial.State, partial.MissingNet, partial.MissingVat));
    }

    // ADR-069 krok 4 (§7.11): ulga na złe długi przez API — propozycja (odczyt), zapis zmniejszenia z terminem płatności,
    // zapłata wskazująca zmniejszenie, blokada wycofania zmniejszenia z powiązaną zapłatą.
    [PreservedVatSqlFact]
    public async Task BadDebtReductionAndPayment_AllRolledBack()
    {
        await using var central = await PreservedSystemTransaction.Open();
        await using var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        var factory = new Contexts(first);
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(log => log.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SystemDbContext>(); services.AddScoped(_ => central.Context());
                services.RemoveAll<ICompanyDatabaseContextFactory>(); services.AddSingleton<ICompanyDatabaseContextFactory>(factory);
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddScoped(_ => ProductionRegistryTests.Settings("Mock"));
            });
        });
        using var scope = app.Services.CreateScope(); var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-vatbaddebt-owner-" + Guid.NewGuid().ToString("N") };
        Assert.True((await users.CreateAsync(owner, password)).Succeeded);
        system.CompanyAccesses.Add(new(owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments));
        await system.SaveChangesAsync();
        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(client, owner.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);
        var kr = (await db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == "KR")).Id;
        var rate = (await db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
        var fs = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS");

        var data = new DocumentData(new DocumentHeaderData(fs.Id, Number: "FIX-ADR069-ZD/" + Guid.NewGuid().ToString("N")[..8], IssueDate: new(2026, 5, 4),
                SaleDate: new(2026, 5, 4), AuthorContractorId: Contractor.OwnCompanyId),
            Lines: [new(LineNumber: 1, Name: "Usługa", VatCategoryId: kr, VatRateId: rate, NetAmount: 1000, VatAmount: 230)],
            VatSummaries: [new(kr, rate, 1000, 230)], Payments: [new(DocumentPaymentKind.Due, new(2026, 6, 3))]);
        using var created = await client.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = (await created.Content.ReadFromJsonAsync<DocumentResponse>(Web))!;
        var register = root + $"/documents/{document.Id}/vat-register";
        async Task<VatEntryProposal> Propose(VatBadDebtRequest request)
        {
            using var response = await client.PostAsJsonAsync(register + "/bad-debt/proposal", request, Web);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<VatEntryProposal>(Web))!;
        }
        async Task<VatDocumentRegister> Save(VatEntryProposal proposal)
        {
            using var response = await client.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries), Web);
            Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<VatDocumentRegister>(Web))!;
        }

        // Bez wiersza ewidencji — nic do skorygowania.
        Assert.Empty((await Propose(new("BadDebt", null, null, null, null, null))).Entries);
        await Save((await (await client.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web)).Content.ReadFromJsonAsync<VatEntryProposal>(Web))!);

        // Lista podpowiedzi: 90. dzień (1 września) we wrześniu — faktura jest na liście sprzedaży, nie zakupu, nie w sierpniu.
        async Task<VatBadDebtCandidate[]> Candidates(string side, int from, int to)
        {
            using var response = await client.PostAsJsonAsync(root + "/vat-register/bad-debt/candidates", new VatPendingRequest(side, from, to), Web);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<VatBadDebtCandidate[]>(Web))!;
        }
        var candidate = Assert.Single(await Candidates("Sale", 202609, 202609), x => x.DocumentId == document.Id);
        Assert.Equal((new DateOnly(2026, 6, 3), new DateOnly(2026, 9, 1), 230m), (candidate.DueDate, candidate.Day90, candidate.Vat));
        Assert.DoesNotContain(await Candidates("Sale", 202608, 202608), x => x.DocumentId == document.Id);
        Assert.DoesNotContain(await Candidates("Purchase", 202609, 202609), x => x.DocumentId == document.Id);

        // Termin z dokumentu (3 czerwca) → 90. dzień 1 września → wrzesień; połowa należności.
        var reduction = await Propose(new("BadDebt", null, null, null, 615, null));
        Assert.Empty(reduction.Blocking!);
        var draft = Assert.Single(reduction.Entries);
        Assert.Equal((202609, new DateOnly(2026, 6, 3)), (draft.Period, draft.PaymentDueDate!.Value));
        var afterReduction = await Save(reduction);
        var stored = afterReduction.Entries.Single(x => x.EventKind == VatEntryEventKinds.BadDebt);
        Assert.Equal(new DateOnly(2026, 6, 3), stored.PaymentDueDate!.Value);
        Assert.Equal(new[] { ("K_19", -500m), ("K_20", -115m) }, stored.Amounts.Select(x => (x.Field, x.Amount)));
        Assert.Contains("KorektaPodstawyOpodt", stored.Markers);
        Assert.Equal(VatCoverageStates.Full, Assert.Single(afterReduction.Coverage).State); // ulga nie zmienia kompletności
        Assert.DoesNotContain(await Candidates("Sale", 202609, 202609), x => x.DocumentId == document.Id); // ulga już ujęta

        // Zapłata wskazująca obcy wiersz — błąd; poprawna — miesiąc zapłaty, powiązanie zapisane.
        var payment = await Propose(new("BadDebtPaid", null, null, new(2026, 11, 20), null, null));
        Assert.Empty(payment.Blocking!);
        var wrong = new VatEntrySaveRequest(Guid.NewGuid(), payment.DocumentRowVersion,
            [payment.Entries[0] with { RelatedEntryId = afterReduction.Entries.Single(x => x.EventKind == VatEntryEventKinds.Regular).Id }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(register, wrong, Web)).StatusCode);
        var afterPayment = await Save(payment);
        var paid = afterPayment.Entries.Single(x => x.EventKind == VatEntryEventKinds.BadDebtPaid);
        Assert.Equal((202611, stored.Id, new DateOnly(2026, 11, 20)), (paid.Period, paid.RelatedEntryId!.Value, paid.PaidDate!.Value));
        Assert.Equal(new[] { ("K_19", 500m), ("K_20", 115m) }, paid.Amounts.Select(x => (x.Field, x.Amount)));
        // Cała ulga odzyskana — kolejna zapłata przekroczyłaby zmniejszenie.
        Assert.NotEmpty((await Propose(new("BadDebtPaid", null, null, new(2026, 12, 1), 100, null))).Blocking!);

        var reductionVersion = afterPayment.Entries.Single(x => x.Id == stored.Id).RowVersion;
        using (var blocked = await client.DeleteAsync(root + $"/vat-register/entries/{stored.Id}?rowVersion={Uri.EscapeDataString(reductionVersion)}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Contains("vat_entry_related", await blocked.Content.ReadAsStringAsync());
        }
    }
}
