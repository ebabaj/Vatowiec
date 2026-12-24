using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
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

// ADR-087: karta środka, odpisy miesiąca z dokumentem i wpisem księgi, zdarzenia, korekta, ryczałt, wyposażenie i blokady dokumentów przez API.
// Rok 2027 (reguły znane, bez danych bieżących); wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class AssetApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> request, HttpStatusCode? status = null)
    {
        using var response = await request;
        Assert.True(status is null ? response.IsSuccessStatusCode : response.StatusCode == status, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Web))!;
    }

    private static async Task Refused(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        Assert.Contains(code, text);
    }

    private static string V(string rowVersion) => "?rowVersion=" + Uri.EscapeDataString(rowVersion);

    [PreservedVatSqlFact]
    public async Task CardsWriteOffsAndEvents_AllRolledBack()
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
        var owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-st-owner-" + Guid.NewGuid().ToString("N") };
        var clerk = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-st-clerk-" + Guid.NewGuid().ToString("N") };
        foreach (var user in new[] { owner, clerk }) Assert.True((await users.CreateAsync(user, password)).Succeeded);
        const CompanyPermission view = CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments;
        system.CompanyAccesses.Add(new(owner.Id, A, view | CompanyPermission.EditDocuments | CompanyPermission.ManageCompanyTaxSettings));
        system.CompanyAccesses.Add(new(clerk.Id, A, view));
        await system.SaveChangesAsync();
        using var edit = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        using var read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        await GusConfigurationSqlTests.Login(edit, owner.UserName!, password);
        await GusConfigurationSqlTests.Login(read, clerk.UserName!, password);
        var root = $"/api/v1/companies/{A}";
        using var db = factory.Create("", A);

        // Własne dane roku 2027 — zastane (gdyby były) znikają tylko w tej, wycofywanej transakcji.
        await db.KpirEntries.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.ClosedPeriods.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        var assets = root + "/assets";
        Task<HttpResponseMessage> Post(string path, object value) => edit.PostAsJsonAsync(assets + path, value, Web);
        Task<AssetProposal> Propose(int period) => Ok<AssetProposal>(read.GetAsync(assets + $"/proposal?period={period}"));
        async Task<AssetStatementItem> Approve(int period) => await Ok<AssetStatementItem>(Post("/statements", new AssetStatementRequest(period, (await Propose(period)).Token, Guid.NewGuid())));
        Task<AssetDetails> Card(int id) => Ok<AssetDetails>(read.GetAsync(assets + $"/{id}"));

        // Karta z faktury zakupu: nazwa, data, numer i cena; faktura nie jest w rejestrze VAT, więc VAT nieodliczony to tylko przypomnienie.
        var fz = (await db.DocumentKinds.AsNoTracking().OrderBy(x => x.Id).FirstAsync(x => x.Direction == DocumentDirection.Purchase)).Id;
        var costs = (await db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "KPIR-WYDATKI")).Id;
        var invoice = await Ok<DocumentResponse>(edit.PostAsJsonAsync(root + "/documents", new DocumentWriteRequest(new(new(fz, Number: "FIX-ADR087/" + Guid.NewGuid().ToString("N")[..8],
            CurrencyCode: "PLN", IssueDate: new(2027, 1, 12), ReceivedDate: new(2027, 1, 12)), Lines: [new(LineNumber: 1, Name: "Tokarka używana", AccountingCategoryId: costs, NetAmount: 60_000, VatAmount: 13_800)]),
            OperationId: Guid.NewGuid()), Web), HttpStatusCode.Created);
        var draft = await Ok<AssetDraft>(read.GetAsync(assets + $"/new?documentId={invoice.Id}&lineId={invoice.LineIds![0]}"));
        Assert.Equal(("Tokarka używana", 60_000m, new DateOnly(2027, 1, 12), AssetAcquisitions.Invoice), (draft.Data.Name, draft.Data.InitialValue, draft.Data.AcquiredOn!.Value, draft.Data.AcquisitionKind));
        Assert.Contains(draft.Info, x => x.Contains("rejestrze VAT"));

        // Uwagi z ustawy: zapis dopiero po potwierdzeniu. Prawo, ponowienie, inna treść, zajęty numer.
        var number = "FIX-" + Guid.NewGuid().ToString("N")[..8];
        var data = draft.Data with { InventoryNumber = number, Symbol = "431", AcceptedOn = new(2027, 1, 15), EnteredOn = new(2027, 1, 15), Terms = [new(202701, DepreciationMethods.Linear, 20)] };
        var preview = await Ok<AssetPreview>(Post("/preview", new AssetPreviewRequest(null, data)));
        Assert.Equal((60, 1_000m, 7m), (preview.Plan.Rows.Length, preview.Plan.Monthly!.Value, Assert.Single(preview.Rates).Rate));
        var create = new AssetWriteRequest(data, OperationId: Guid.NewGuid());
        await Refused(Post("/", create), HttpStatusCode.Conflict, "asset_warnings");
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(assets + "/", create, Web)).StatusCode);
        data = data with { Terms = [new(202701, DepreciationMethods.Linear, 7, 1.4m)] }; // 60 000 · 9,8% ÷ 12 = 490
        create = create with { Data = data };
        var card = await Ok<AssetDetails>(Post("/", create));
        Assert.Equal((490m, 490m, false, AssetStates.Used), (card.Plan.Monthly!.Value, card.Plan.Rows[0].Cost, card.Locked, card.State));
        Assert.Equal(card.Id, (await Ok<AssetDetails>(Post("/", create))).Id);
        await Refused(Post("/", create with { Data = data with { Notes = "inna" } }), HttpStatusCode.Conflict, "operation_payload_mismatch");
        await Refused(Post("/", create with { OperationId = Guid.NewGuid() }), HttpStatusCode.Conflict, "asset_number_exists");
        await Refused(Post("/", new AssetWriteRequest(new("X", null, "Dom"), OperationId: Guid.NewGuid())), HttpStatusCode.BadRequest, "Data.Status");

        // Bez formy opodatkowania nie wiadomo, czy odpis jest kosztem; zakup w kosztach księgi czeka na rozstrzygnięcie.
        Assert.Contains("formy opodatkowania", Assert.Single((await Propose(202702)).Blocking));
        Task<JsonElement> Form(int month, string form) => Ok<JsonElement>(edit.PutAsJsonAsync(root + $"/tax-settings/years/2027/{month}", new TaxYearSettingRequest(form, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web));
        await Form(1, IncomeTaxForms.Linear);
        var kpir = root + $"/documents/{invoice.Id}/kpir";
        var entry = await Ok<KpirDocumentEntries>(edit.PostAsJsonAsync(kpir, new KpirSaveRequest(Guid.NewGuid(), invoice.RowVersion, [new(202701, new(2027, 1, 12), ProofNumber: invoice.Data.Header.Number, OtherExpenses: 60_000)], "-"), Web));
        Assert.Contains("dwa razy", Assert.Single((await Propose(202702)).Rows, x => x.AssetId == card.Id).Problem);
        await Ok<KpirDocumentEntries>(edit.DeleteAsync(root + $"/kpir/entries/{entry.Entries[0].Id}" + V(entry.Entries[0].RowVersion)));
        await Refused(edit.DeleteAsync(root + $"/documents/{invoice.Id}" + V(invoice.RowVersion)), HttpStatusCode.Conflict, "document_in_assets");

        // Odpisy miesiąca: kolejność miesięcy, jeden dokument i jeden wpis, ponowienie bez drugiego kosztu.
        Assert.Contains("02.2027", Assert.Single((await Propose(202703)).Rows, x => x.AssetId == card.Id).Problem);
        var proposal = await Propose(202702);
        Assert.Empty(proposal.Blocking);
        Assert.True(proposal.InLedger);
        var approve = new AssetStatementRequest(202702, proposal.Token, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await read.PostAsJsonAsync(assets + "/statements", approve, Web)).StatusCode);
        await Refused(Post("/statements", approve with { Token = "stary" }), HttpStatusCode.Conflict, "asset_proposal_changed");
        var february = await Ok<AssetStatementItem>(Post("/statements", approve));
        Assert.Equal(february.Id, (await Ok<AssetStatementItem>(Post("/statements", approve))).Id);
        await Refused(Post("/statements", approve with { OperationId = Guid.NewGuid() }), HttpStatusCode.Conflict, "assets_nothing_to_book");
        Assert.Contains(february.Rows, x => x.AssetId == card.Id && x.Amount == 490 && x.Cost == 490);
        var document = await Ok<DocumentResponse>(read.GetAsync(root + $"/documents/{february.DocumentId}"));
        Assert.Equal((february.Number, new DateOnly(2027, 2, 28), february.Amount), (document.Data.Header.Number, document.Data.Header.IssueDate!.Value, document.Data.Header.TotalAmount!.Value));
        var booked = Assert.Single((await Ok<KpirDocumentEntries>(read.GetAsync(root + $"/documents/{february.DocumentId}/kpir"))).Entries);
        Assert.Equal((202702, february.Cost, february.Number), (booked.Entry.Period, booked.Entry.OtherExpenses!.Value, booked.Entry.ProofNumber));

        // Zestawienia nie zmienia się w dokumentach ani w księdze; karta chroni to, co już odpisano, a opis można zmieniać dalej.
        await Refused(edit.PutAsJsonAsync(root + $"/documents/{document.Id}", new DocumentWriteRequest(document.Data with { Header = document.Data.Header with { Notes = "x" } }, document.RowVersion), Web), HttpStatusCode.Conflict, "document_in_assets");
        await Refused(edit.DeleteAsync(root + $"/documents/{document.Id}" + V(document.RowVersion)), HttpStatusCode.Conflict, "document_in_assets");
        await Refused(edit.DeleteAsync(root + $"/kpir/entries/{booked.Id}" + V(booked.RowVersion)), HttpStatusCode.Conflict, "document_in_assets");
        card = await Card(card.Id);
        Assert.True(card.Locked);
        Task<HttpResponseMessage> Put(AssetData value, string rowVersion, bool accept = false) => edit.PutAsJsonAsync(assets + $"/{card.Id}", new AssetWriteRequest(value, rowVersion, AcceptWarnings: accept), Web);
        await Refused(Put(card.Data with { Items = [new("Cena", 50_000)] }, card.RowVersion), HttpStatusCode.Conflict, "asset_locked");
        await Refused(Put(card.Data, "AAAAAAAAAAA="), HttpStatusCode.Conflict, "asset_conflict");
        await Refused(edit.DeleteAsync(assets + $"/{card.Id}" + V(card.RowVersion)), HttpStatusCode.Conflict, "asset_locked");
        var field = await Ok<AssetListItem>(edit.PatchAsJsonAsync(assets + $"/{card.Id}/fields", new AssetFieldRequest("Place", "Hala 1", null), Web));
        Assert.Equal(("Hala 1", 490m, 59_510m), (field.Place, field.Written, field.Net));
        await Refused(edit.PatchAsJsonAsync(assets + $"/{card.Id}/fields", new AssetFieldRequest("Place", "Hala 2", null), Web), HttpStatusCode.Conflict, "asset_conflict");
        await Refused(edit.PatchAsJsonAsync(assets + $"/{card.Id}/fields", new AssetFieldRequest("Symbol", "741", "431"), Web), HttpStatusCode.BadRequest, "asset_field_invalid");

        // Korekta wartości od początku: różnica jednego miesiąca zapisana w marcu. (60 000 + 12 000) · 9,8% ÷ 12 = 588.
        card = await Card(card.Id);
        Task<HttpResponseMessage> Event(AssetEventDraft value, string rowVersion) => Post($"/{card.Id}/events", new AssetEventRequest(value, rowVersion, Guid.NewGuid()));
        card = await Ok<AssetDetails>(Event(new(AssetEventKinds.ValueCorrection, new(2027, 3, 5), 202702, Amount: 12_000, Notes: "faktura korygująca"), card.RowVersion));
        Assert.Equal((98m, 98m, 588m), (card.Plan.Difference, card.Plan.CostDifference, card.Plan.Monthly!.Value));
        var correct = new AssetCorrectionRequest(card.Id, 202703, "faktura korygująca", card.RowVersion, Guid.NewGuid()); // rodzaj dokumentu i kategoria — jak w poprzednim zestawieniu
        await Refused(Post("/statements/corrections", correct), HttpStatusCode.Conflict, "assets_unbooked_months");
        var march = await Approve(202703);
        Assert.Contains(march.Rows, x => x.AssetId == card.Id && x.Amount == 588);
        var correction = await Ok<AssetStatementItem>(Post("/statements/corrections", correct));
        Assert.Equal((AssetStatementKinds.Correction, 98m, 98m), (correction.Kind, correction.Amount, correction.Cost));
        Assert.Equal((0m, 588m), ((await Card(card.Id)).Plan.Difference, (await Card(card.Id)).Plan.Monthly!.Value));
        await Refused(edit.DeleteAsync(assets + $"/statements/{february.Id}" + V(february.RowVersion)), HttpStatusCode.Conflict, "asset_booked_later");
        await Refused(edit.DeleteAsync(assets + $"/statements/{march.Id}" + V(march.RowVersion)), HttpStatusCode.Conflict, "asset_booked_later");

        // Wycofanie: zamknięty okres wstrzymuje; potem znikają odpisy, wpis i dokument razem.
        await Ok<JsonElement>(edit.PostAsJsonAsync(root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [202703]), Web));
        await Refused(edit.DeleteAsync(assets + $"/statements/{correction.Id}" + V(correction.RowVersion)), HttpStatusCode.Conflict, ClosedPeriodGuard.Code);
        await Ok<JsonElement>(edit.DeleteAsync(root + "/tax-settings/closed-periods/PIT/202703"));
        await Ok<AssetDeleted>(edit.DeleteAsync(assets + $"/statements/{correction.Id}" + V(correction.RowVersion)));
        Assert.Equal(98m, (await Card(card.Id)).Plan.Difference);
        Assert.False(await db.Documents.AsNoTracking().AnyAsync(x => x.Id == correction.DocumentId));
        Assert.False(await db.KpirEntries.AsNoTracking().AnyAsync(x => x.DocumentId == correction.DocumentId));
        correction = await Ok<AssetStatementItem>(Post("/statements/corrections", correct with { OperationId = Guid.NewGuid() }));

        // Miesiąc ryczałtu: odpis bez dokumentu i bez kosztu. Sprzedaż w maju: ostatni odpis i niezamortyzowana część w jednym zestawieniu.
        await Form(4, IncomeTaxForms.LumpSum);
        var april = await Approve(202704);
        Assert.Equal((false, (int?)null, 0m), (april.InLedger, april.DocumentId, april.Cost));
        Assert.Contains(april.Rows, x => x.AssetId == card.Id && x.Amount == 588);
        await Form(5, IncomeTaxForms.Linear);
        card = await Card(card.Id);
        await Refused(Event(new(AssetEventKinds.Sale, new(2027, 3, 20)), card.RowVersion), HttpStatusCode.Conflict, "asset_booked_later");
        card = await Ok<AssetDetails>(Event(new(AssetEventKinds.Sale, new(2027, 5, 20), DocumentNumber: "FS 1"), card.RowVersion));
        Assert.Equal((AssetStates.Ended, 202705), (card.State, card.Plan.LastPeriod!.Value));
        await Refused(Event(new(AssetEventKinds.Improvement, new(2027, 6, 1), Amount: 20_000), card.RowVersion), HttpStatusCode.Conflict, "asset_ended");
        var may = await Approve(202705);
        Assert.Equal([(AssetWriteOffKinds.Regular, 588m), (AssetWriteOffKinds.Residual, 72_000m - 490 - 588 - 98 - 588 - 588)], may.Rows.Where(x => x.AssetId == card.Id).Select(x => (x.Kind, x.Amount)));
        card = await Card(card.Id);
        Assert.Equal(72_000m, card.WriteOffs.Sum(x => x.Amount));
        Assert.Equal(588m, card.WriteOffs.Sum(x => x.Amount - x.Cost)); // miesiąc ryczałtu
        var sale = card.Events.Single(x => x.Event.Kind == AssetEventKinds.Sale);
        await Refused(Post($"/{card.Id}/events/{sale.Id}/reverse", new AssetReversalRequest(null, card.RowVersion, Guid.NewGuid())), HttpStatusCode.Conflict, "asset_residual_booked");
        await Ok<AssetDeleted>(edit.DeleteAsync(assets + $"/statements/{may.Id}" + V(may.RowVersion)));
        card = await Ok<AssetDetails>(Post($"/{card.Id}/events/{sale.Id}/reverse", new AssetReversalRequest("pomyłka", (await Card(card.Id)).RowVersion, Guid.NewGuid())));
        Assert.Equal((AssetStates.Used, true), (card.State, card.Events.Single(x => x.Id == sale.Id).ReversedBy is not null));

        // Wydruki (ADR-083): ewidencja i tabela roku, zestawienie, plan, OT; LT dopiero po wykreśleniu.
        async Task<string> Print(string query)
        {
            using var response = await read.GetAsync(assets + "/print/" + query);
            var html = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, html);
            Assert.StartsWith("text/html", response.Content.Headers.ContentType!.ToString());
            return html;
        }
        foreach (var query in new[] { "register?year=2027", "year?year=2027", $"statement?id={march.Id}", $"plan?id={card.Id}", $"acceptance?id={card.Id}" }) Assert.Contains(number, await Print(query));
        Assert.Contains("OT — przyjęcie środka", await Print($"acceptance?id={card.Id}"));
        Assert.DoesNotContain(number, await Print("register?year=2026"));
        Assert.DoesNotContain(number, await Print("equipment"));
        await Refused(read.GetAsync(assets + $"/print/disposal?id={card.Id}"), HttpStatusCode.Conflict, "asset_not_ended");
        await Refused(read.GetAsync(assets + "/print/register"), HttpStatusCode.BadRequest, "rok wydruku");
        await Refused(read.GetAsync(assets + "/print/inny"), HttpStatusCode.NotFound, "print_not_found");

        // Wyposażenie: ta sama karta, inny status — bez planu, odpisów i udziału w zestawieniu. Zmiana statusu podaje zasady amortyzacji.
        var chair = await Ok<AssetDetails>(Post("/", new AssetWriteRequest(new("W-" + number, "Fotel", AssetStatuses.Equipment, AcquiredOn: new(2027, 2, 1), EnteredOn: new(2027, 2, 1), Items: [new("Cena", 900)]), OperationId: Guid.NewGuid())));
        Assert.Empty(chair.Plan.Rows);
        Assert.DoesNotContain((await Propose(202706)).Rows, x => x.AssetId == chair.Id);
        Assert.Equal(2, (await Ok<AssetListItem[]>(read.GetAsync(assets + "/"))).Count(x => x.Id == chair.Id || x.Id == card.Id));
        chair = await Ok<AssetDetails>(edit.PutAsJsonAsync(assets + $"/{chair.Id}", new AssetWriteRequest(chair.Data with
        {
            Status = AssetStatuses.FixedAsset,
            Symbol = "800",
            Terms = [new(202702, DepreciationMethods.Linear, 20)],
            Openings = [new(202705, 45, 45)]
        }, chair.RowVersion), Web));
        Assert.Equal((45m, 202706, false), (chair.WriteOffs.Sum(x => x.Amount), chair.Plan.Rows.First(x => !x.Booked).Period, chair.Locked));
        chair = await Ok<AssetDetails>(Post($"/{chair.Id}/events", new AssetEventRequest(new(AssetEventKinds.Suspension, new(2027, 6, 10), ToPeriod: 202708), chair.RowVersion, Guid.NewGuid())));
        Assert.DoesNotContain(chair.Plan.Rows, x => x.Period is 202707 or 202708);
        await Ok<AssetDeleted>(edit.DeleteAsync(assets + $"/{chair.Id}" + V(chair.RowVersion)));
        await Refused(read.GetAsync(assets + $"/{chair.Id}"), HttpStatusCode.NotFound, "asset_not_found");

        // Audyt i niezmienność zapisanych odpisów także poza programem; błąd wyzwalacza unieważnia transakcję — na końcu.
        Assert.Equal(6, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "AssetStatement" && x.Operation == "Create"));
        Assert.Equal(2, await db.DocumentChanges.CountAsync(x => x.ActorId == owner.Id && x.RecordType == "AssetStatement" && x.Operation == "Delete"));
        var error = await Assert.ThrowsAsync<SqlException>(() => db.AssetWriteOffs.Where(x => x.AssetId == card.Id).ExecuteUpdateAsync(x => x.SetProperty(p => p.Amount, 1m)));
        Assert.True(SqlErrors.IsImmutableHistory(error), error.Message);
    }
}
