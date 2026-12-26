using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Identity;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 krok 2: pola dokumentu zmieniane z tabeli razem z ewidencją VAT i księgą, pytania przed zapisem, „Cofnij”, braki i liczby
// przy miesiącach. Rok 2099 — poza danymi developerskimi; wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentFieldsApiSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string Root = $"/api/v1/companies/{A}";

    private sealed class Contexts(PreservedSystemTransaction a) : ICompanyDatabaseContextFactory
    {
        public CompanyDbContext Create(string connectionString, Guid companyId) =>
            new(new DbContextOptionsBuilder<CompanyDbContext>(a.CompanyOptions).Options, new CompanyContext(companyId));
    }

    internal sealed record Refusal(string Code, string? Message, DocumentConfirmation? Confirmation);

    // Wspólne z Review20261224SqlTests.
    internal sealed class Fixture : IAsyncDisposable
    {
        private readonly List<IAsyncDisposable> _resources = [];
        public HttpClient Edit { get; private set; } = null!;
        public HttpClient Read { get; private set; } = null!;
        public CompanyDbContext Db { get; private set; } = null!;
        // Baza systemowa tej samej transakcji (kursy NBP — DocumentRatesSqlTests).
        public Func<SystemDbContext> Central { get; private set; } = null!;
        public ApplicationUser Owner { get; private set; } = null!;
        public Guid Issuer { get; private set; }
        public int Kr, Rate, Sale, Purchase, SalesBook, CostBook;

        public static async Task<Fixture> Open()
        {
            var f = new Fixture();
            var central = await PreservedSystemTransaction.Open(); f._resources.Add(central); f.Central = central.Context;
            var first = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev"); f._resources.Add(first);
            var factory = new Contexts(first);
            var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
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
            f._resources.Add(app);
            await using var scope = app.Services.CreateAsyncScope();
            var system = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var password = "Fixture!a1-" + Guid.NewGuid().ToString("N");
            f.Owner = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-fields-owner-" + Guid.NewGuid().ToString("N") };
            var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "fixture-fields-reader-" + Guid.NewGuid().ToString("N") };
            Assert.True((await users.CreateAsync(f.Owner, password)).Succeeded); Assert.True((await users.CreateAsync(reader, password)).Succeeded);
            system.CompanyAccesses.Add(new(f.Owner.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments | CompanyPermission.EditDocuments
                | CompanyPermission.ManageCompanyTaxSettings));
            system.CompanyAccesses.Add(new(reader.Id, A, CompanyPermission.ViewProfile | CompanyPermission.ViewDocuments));
            await system.SaveChangesAsync();
            f.Edit = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            f.Read = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
            await GusConfigurationSqlTests.Login(f.Edit, f.Owner.UserName!, password); await GusConfigurationSqlTests.Login(f.Read, reader.UserName!, password);
            f.Db = factory.Create("", A);
            f.Kr = await f.Category("KR");
            f.Rate = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "23")).Id;
            f.Sale = (await f.Db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id;
            f.Purchase = (await f.Db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FZ")).Id;
            f.SalesBook = (await f.Db.AccountingCategories.AsNoTracking().SingleAsync(x => x.Code == "KPIR-SPRZEDAZ")).Id;
            f.CostBook = (await f.Db.AccountingCategories.AsNoTracking().Where(x => x.KpirField == IncomeTaxRules.OtherExpenses && !x.ResearchCost).OrderBy(x => x.Id).FirstAsync()).Id;
            return f;
        }

        public async Task<int> Category(string code) => (await Db.VatCategories.AsNoTracking().SingleAsync(x => x.Code == code)).Id;

        public Task Form(int year, string form) => Ok<JsonElement>(Edit.PutAsJsonAsync(Root + $"/tax-settings/years/{year}/1",
            new TaxYearSettingRequest(form, AdvancePaymentModes.Monthly, VatStatuses.Active, null), Web));

        public DocumentData Data(int kind, DateOnly date, string? ksef = null, params DocumentLineData[] lines)
        {
            if (lines.Length == 0) lines = [Line(1, 100, 23)];
            return new(new DocumentHeaderData(kind, KsefNumber: ksef, Number: "FIX-ADR092/" + Guid.NewGuid().ToString("N")[..8], IssueDate: date,
                ReceivedDate: kind == Purchase ? date : null), Lines: lines,
                VatSummaries: [.. lines.GroupBy(x => (x.VatCategoryId ?? Kr, x.VatRateId)).Select(g => new DocumentVatSummaryData(g.Key.Item1, g.Key.VatRateId, g.Sum(x => x.NetAmount), g.Sum(x => x.VatAmount)))]);
        }

        public DocumentLineData Line(int number, decimal net, decimal vat) => new(LineNumber: number, Name: "Pozycja fikcyjna " + number, VatCategoryId: Kr, VatRateId: Rate, NetAmount: net, VatAmount: vat);

        public Task<DocumentResponse> Create(DocumentData data) => Ok<DocumentResponse>(Edit.PostAsJsonAsync(Root + "/documents", new DocumentWriteRequest(data, OperationId: Guid.NewGuid()), Web));

        public Task<HttpResponseMessage> Send(int id, DocumentFieldsRequest value, HttpClient? client = null) => (client ?? Edit).PatchAsJsonAsync(Root + $"/documents/{id}/fields", value, Web);

        public Task<DocumentFieldsResponse> Patch(int id, string field, object? value, object? seen, int? line = null, string? agreement = null) =>
            Patched(id, One(field, value, seen, line, agreement));

        // Zmiana wskazanego wiersza niesie wersję dokumentu widzianą przez użytkownika.
        private async Task<DocumentFieldsResponse> Patched(int id, DocumentFieldsRequest request) =>
            await Ok<DocumentFieldsResponse>(Send(id, request.Changes[0].Line is null ? request : request with { RowVersion = await Version(id) }));

        public async Task<string> Version(int id) => (await Ok<DocumentResponse>(Read.GetAsync(Root + $"/documents/{id}"))).RowVersion;

        public Task<Refusal> Refused(int id, string code, string field, object? value, object? seen, int? line = null, HttpStatusCode status = HttpStatusCode.Conflict) =>
            DocumentFieldsApiSqlTests.Refused(Send(id, One(field, value, seen, line)), code, status);

        // Zmiana, o którą program pyta: najpierw pytania o podanych kodach, potem zapis ze zgodą.
        public async Task<DocumentFieldsResponse> Agreed(int id, string field, object? value, object? seen, params string[] codes)
        {
            var request = One(field, value, seen);
            var asked = (await DocumentFieldsApiSqlTests.Refused(Send(id, request), DocumentConfirmation.Code)).Confirmation!;
            Assert.Equal(codes.Order(), asked.Questions.Select(x => x.Code).Order());
            return await Ok<DocumentFieldsResponse>(Send(id, request with { Agreement = asked.Token }));
        }

        public Task<DocumentFieldsResponse> Undo(int id, DocumentUndo undo) => Ok<DocumentFieldsResponse>(Send(id, new(Guid.NewGuid(), undo.Changes, RestoreChangeId: undo.RestoreChangeId)));

        public async Task<List<VatRegisterEntry>> Entries(int id) => await Db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == id).OrderBy(x => x.Id).ToListAsync();
        public async Task<string> Amounts(int id)
        {
            var entries = Db.VatRegisterEntries.Where(x => x.DocumentId == id).Select(x => x.Id);
            var amounts = await Db.VatRegisterAmounts.AsNoTracking().Where(x => entries.Contains(x.EntryId)).OrderBy(x => x.Field).ToListAsync();
            return string.Join(" ", amounts.Select(x => $"{x.Field}={x.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}"));
        }

        private static DocumentFieldsRequest One(string field, object? value, object? seen, int? line = null, string? agreement = null) =>
            new(Guid.NewGuid(), [new(field, value?.ToString(), seen?.ToString(), line)], agreement);

        public async ValueTask DisposeAsync()
        {
            Db?.Dispose(); Edit?.Dispose(); Read?.Dispose();
            foreach (var x in Enumerable.Reverse(_resources)) await x.DisposeAsync();
        }
    }

    internal static async Task<T> Ok<T>(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {text}");
        return JsonSerializer.Deserialize<T>(text, Web)!;
    }

    internal static async Task<Refusal> Refused(Task<HttpResponseMessage> request, string code, HttpStatusCode status = HttpStatusCode.Conflict)
    {
        using var response = await request;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode} {text}");
        var body = JsonSerializer.Deserialize<Refusal>(text, Web)!;
        Assert.Equal(code, body.Code);
        return body;
    }

    [PreservedVatSqlFact]
    public async Task RegisterChosenInTable_EntersSameRowsAsProposalAndFollowsDocument()
    {
        await using var f = await Fixture.Open();
        var document = await f.Create(f.Data(f.Sale, new(2099, 3, 5)));
        var twin = await f.Create(f.Data(f.Sale, new(2099, 3, 5)));
        var register = Root + $"/documents/{twin.Id}/vat-register";
        var proposal = await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(register + "/proposal", new VatEntryProposalRequest(), Web));
        await Ok<VatDocumentRegister>(f.Edit.PostAsJsonAsync(register, new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries), Web));

        // Wybór rejestru daje te same wiersze co „Do ewidencji”; ponowienie operacji nic nie dodaje, inna treść — konflikt, bez prawa — odmowa.
        var enter = new DocumentFieldsRequest(Guid.NewGuid(), [new(DocumentFields.VatRegister, "1", null)]);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Send(document.Id, enter, f.Read)).StatusCode);
        var entered = await Ok<DocumentFieldsResponse>(f.Send(document.Id, enter));
        Assert.Equal(("1", "209903", document.RowVersion), (entered.Item.VatRegisterIds, entered.Item.VatPeriods, entered.Item.RowVersion));
        Assert.DoesNotContain(DocumentGaps.VatRegister, entered.Item.Gaps!);
        Assert.Contains(entered.Messages, x => x.StartsWith("Wpisano do ewidencji VAT"));
        Assert.Equal("K_19=100.00 K_20=23.00", await f.Amounts(document.Id));
        Assert.Equal(await f.Amounts(twin.Id), await f.Amounts(document.Id));
        var (one, two) = (Assert.Single(await f.Entries(document.Id)), Assert.Single(await f.Entries(twin.Id)));
        Assert.Equal((two.Period, two.VatRegisterId, two.SaleDate, two.IssueDate, two.EventKind, two.ExportToJpk), (one.Period, one.VatRegisterId, one.SaleDate, one.IssueDate, one.EventKind, one.ExportToJpk));
        Assert.Equal(2, await f.Db.VatRegisterEntryBases.CountAsync(x => x.EntryId == one.Id || x.EntryId == two.Id));
        await Ok<DocumentFieldsResponse>(f.Send(document.Id, enter));
        Assert.Single(await f.Entries(document.Id));
        await Refused(f.Send(document.Id, enter with { Changes = [new(DocumentFields.VatRegister, "2", null)] }), "operation_payload_mismatch");

        // Konflikt pola: użytkownik widział inną wartość; ta sama wartość co obecna nic nie zmienia.
        Assert.Contains("Sprzedaż", (await f.Refused(document.Id, "document_field_conflict", DocumentFields.VatRegister, null, 3)).Message);
        Assert.Null((await f.Patch(document.Id, DocumentFields.VatRegister, 1, null)).Undo);
        await f.Refused(document.Id, "validation_failed", DocumentFields.VatRegister, 2, 1, status: HttpStatusCode.BadRequest);

        // „Cofnij” wpisu i powrót.
        var undone = await f.Undo(document.Id, entered.Undo!);
        Assert.Null(undone.Item.VatRegisterIds);
        Assert.Contains(DocumentGaps.VatRegister, undone.Item.Gaps!);
        Assert.Empty(await f.Entries(document.Id));
        await f.Undo(document.Id, undone.Undo!);
        var id = Assert.Single(await f.Entries(document.Id)).Id;

        // Data wystawienia przenosi do innego miesiąca — pytanie; bez zgody nic się nie zmienia.
        var moved = await f.Agreed(document.Id, DocumentFields.IssueDate, "2099-04-10", "2099-03-05", "vat_period");
        Assert.Equal(("209904", id), (moved.Item.VatPeriods, Assert.Single(await f.Entries(document.Id)).Id));
        Assert.DoesNotContain(DocumentGaps.VatDiffers, moved.Item.Gaps!);
        // Kategoria bez pola JPK dla tej stawki: program pyta, czy zostawić wiersze bez zmian; bez zgody dokument zostaje.
        var wdt = await f.Category("WDT");
        Assert.Equal("vat_left", Assert.Single((await f.Refused(document.Id, DocumentConfirmation.Code, DocumentFields.VatCategory, wdt, f.Kr)).Confirmation!.Questions).Code);
        // Kategoria VAT: stopka przeniesiona, kwoty w innym polu JPK, ten sam wiersz; cofnięcie przywraca dokument i ewidencję.
        var zero = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "0")).Id;
        var export = await f.Create(f.Data(f.Sale, new(2099, 4, 11), null, f.Line(1, 100, 0) with { VatRateId = zero }));
        await f.Patch(export.Id, DocumentFields.VatRegister, 1, null);
        Assert.Equal("K_13=100.00", await f.Amounts(export.Id));
        var exportRow = Assert.Single(await f.Entries(export.Id)).Id;
        var category = await f.Patch(export.Id, DocumentFields.VatCategory, wdt, f.Kr);
        Assert.Equal(wdt.ToString(), category.Item.VatCategoryIds);
        Assert.Equal("K_21=100.00", await f.Amounts(export.Id));
        Assert.Equal(exportRow, Assert.Single(await f.Entries(export.Id)).Id);
        var loaded = await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{export.Id}"));
        Assert.Equal(wdt, Assert.Single(loaded.Data.VatSummaries!).VatCategoryId);
        await f.Undo(export.Id, category.Undo!);
        Assert.Equal("K_13=100.00", await f.Amounts(export.Id));
        // Cofnięcie po późniejszej zmianie jest odrzucone.
        await f.Patch(export.Id, DocumentFields.Description, "Opis fikcyjny", null);
        await Refused(f.Send(export.Id, new(Guid.NewGuid(), [], RestoreChangeId: category.Undo!.RestoreChangeId)), "document_undo_conflict");

        // Cały formularz: zmiana kwoty przelicza ewidencję bez pytania, bo miesiąc zostaje; ta sama zgoda działa dla PUT.
        loaded = await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{document.Id}"));
        var data = loaded.Data with { Lines = [loaded.Data.Lines![0] with { NetAmount = 200, VatAmount = 46 }], VatSummaries = [new(f.Kr, f.Rate, 200, 46)] };
        var saved = await Ok<DocumentResponse>(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", new DocumentWriteRequest(data, loaded.RowVersion), Web));
        Assert.Contains(saved.Messages!, x => x.StartsWith("Przeliczono ewidencję VAT"));
        Assert.Equal("K_19=200.00 K_20=46.00", await f.Amounts(document.Id));
        data = saved.Data with { Header = saved.Data.Header with { IssueDate = new(2099, 5, 2) } };
        var asked = (await Refused(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", new DocumentWriteRequest(data, saved.RowVersion), Web), DocumentConfirmation.Code)).Confirmation!;
        Assert.Equal("vat_period", Assert.Single(asked.Questions).Code);
        await Ok<DocumentResponse>(f.Edit.PutAsJsonAsync(Root + $"/documents/{document.Id}", new DocumentWriteRequest(data, saved.RowVersion, Agreement: asked.Token), Web));
        Assert.Equal(209905, Assert.Single(await f.Entries(document.Id)).Period);
    }

    // ADR-092 §11.18: nowy dokument od razu w ewidencji VAT i w księdze — jedna transakcja, pytanie i ponowienie jak przy zmianie pól.
    [PreservedVatSqlFact]
    public async Task NewDocument_WithEntryChoice_IsSavedWithRegisterAndLedger()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        Task<HttpResponseMessage> Post(DocumentWriteRequest value) => f.Edit.PostAsJsonAsync(Root + "/documents", value, Web);
        var data = f.Data(f.Sale, new(2099, 3, 5), null, f.Line(1, 100, 23) with { AccountingCategoryId = f.SalesBook });
        var request = new DocumentWriteRequest(data, OperationId: Guid.NewGuid(), Entry: new(VatRegister.SaleId));
        var saved = await Ok<DocumentResponse>(Post(request));
        Assert.Equal("K_19=100.00 K_20=23.00", await f.Amounts(saved.Id));
        Assert.Equal(100m, (await f.Db.KpirEntries.AsNoTracking().SingleAsync(x => x.DocumentId == saved.Id)).SalesRevenue);
        Assert.Equal(2, saved.Messages!.Length);
        // Ponowienie po utracie odpowiedzi: ten sam dokument i te same komunikaty; ta sama operacja bez wyboru ewidencji to inna treść.
        var again = await Ok<DocumentResponse>(Post(request));
        Assert.Equal((saved.Id, saved.RowVersion), (again.Id, again.RowVersion)); Assert.Equal(saved.Messages, again.Messages);
        Assert.Single(await f.Entries(saved.Id));
        await Refused(Post(request with { Entry = null }), "operation_payload_mismatch");
        // Kategoria księgowa bez rejestru VAT: sprzedaż trafia do samej księgi.
        var ledger = await Ok<DocumentResponse>(Post(new(data with { Header = data.Header with { Number = "FIX-ADR092/ksiega" } }, OperationId: Guid.NewGuid(), Entry: new())));
        Assert.Empty(await f.Entries(ledger.Id)); Assert.True(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == ledger.Id));
        // Bez wyboru nic nie powstaje samo.
        var plain = await f.Create(data with { Header = data.Header with { Number = "FIX-ADR092/bez" } });
        Assert.Empty(await f.Entries(plain.Id)); Assert.False(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == plain.Id));
        // Rejestr zakupu nie pasuje do sprzedaży — nie zapisuje się nic, także dokument.
        var count = await f.Db.Documents.CountAsync();
        await Refused(Post(new(data, OperationId: Guid.NewGuid(), Entry: new(VatRegister.PurchaseId))), "validation_failed", HttpStatusCode.BadRequest);
        Assert.Equal(count, await f.Db.Documents.CountAsync());
        // Zapisany dokument ma do ewidencji własne zapisy.
        await Refused(f.Edit.PutAsJsonAsync(Root + $"/documents/{plain.Id}", new DocumentWriteRequest(plain.Data, plain.RowVersion, Entry: new(VatRegister.SaleId)), Web),
            "validation_failed", HttpStatusCode.BadRequest);

        // Miesiąc z wysłanym JPK: pytanie, a zgoda obowiązuje, choć dokument powstaje od nowa z innym identyfikatorem.
        var issuer = await f.Db.DocumentChanges.AsNoTracking().Where(x => x.ActorId == f.Owner.Id).Select(x => x.ActorIssuerId).FirstAsync();
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 209904, Status = DeclarationStatus.Accepted, ActorId = f.Owner.Id, ActorIssuerId = issuer, ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();
        var late = new DocumentWriteRequest(f.Data(f.Sale, new(2099, 4, 5)), OperationId: Guid.NewGuid(), Entry: new(VatRegister.SaleId));
        var asked = (await Refused(Post(late), DocumentConfirmation.Code)).Confirmation!;
        Assert.Equal("vat_sent", Assert.Single(asked.Questions).Code);
        Assert.Equal(count, await f.Db.Documents.CountAsync());
        var agreed = await Ok<DocumentResponse>(Post(late with { Agreement = asked.Token }));
        Assert.Equal(209904, Assert.Single(await f.Entries(agreed.Id)).Period);
        Assert.Equal(1, await f.Db.DocumentChanges.CountAsync(x => x.RecordType == "DocumentConsent" && x.RecordId == agreed.Id));
    }

    [PreservedVatSqlFact]
    public async Task PurchaseDeduction_SentClosedKsefAndManualRows()
    {
        await using var f = await Fixture.Open();
        var document = await f.Create(f.Data(f.Purchase, new(2099, 3, 5)));
        await f.Patch(document.Id, DocumentFields.VatRegister, VatRegister.PurchaseId, null);
        Assert.Equal("K_42=100.00 K_43=23.00", await f.Amounts(document.Id));
        var row = Assert.Single(await f.Entries(document.Id));
        // Miesiąc wybrany przez użytkownika i uwagi wiersza przeżywają zmianę odliczenia 100% → 50%.
        var april = await f.Patch(document.Id, DocumentFields.VatPeriod, 209904, 209903);
        Assert.Equal("209904", april.Item.VatPeriods);
        await f.Db.VatRegisterEntries.Where(x => x.Id == row.Id).ExecuteUpdateAsync(x => x.SetProperty(e => e.Notes, "Uwaga fikcyjna"));
        var half = await f.Patch(document.Id, DocumentFields.VatRegister, VatRegister.CarId, VatRegister.PurchaseId);
        Assert.Equal("K_42=50.00 K_43=11.50", await f.Amounts(document.Id));
        var changed = Assert.Single(await f.Entries(document.Id));
        Assert.Equal((row.Id, 209904, "Uwaga fikcyjna", VatRegister.CarId), (changed.Id, changed.Period, changed.Notes, changed.VatRegisterId));
        Assert.DoesNotContain(DocumentGaps.VatDiffers, half.Item.Gaps!);
        await f.Refused(document.Id, "validation_failed", DocumentFields.VatPeriod, null, 209904, status: HttpStatusCode.BadRequest);

        // Miesiąc wysłany: pytanie, nie blokada; zła zgoda nie wystarczy, zgoda zostaje w historii. Rejestr spoza JPK też o to pyta.
        var issuer = await f.Db.DocumentChanges.AsNoTracking().Where(x => x.ActorId == f.Owner.Id).Select(x => x.ActorIssuerId).FirstAsync();
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 209904, Status = DeclarationStatus.Accepted, ActorId = f.Owner.Id, ActorIssuerId = issuer, ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();
        await Refused(f.Send(document.Id, new(Guid.NewGuid(), [new(DocumentFields.VatRegister, "4", "3")], "zła zgoda")), DocumentConfirmation.Code);
        Assert.Equal("K_42=50.00 K_43=11.50", await f.Amounts(document.Id));
        await f.Agreed(document.Id, DocumentFields.VatRegister, VatRegister.NoDeductionId, VatRegister.CarId, "vat_sent");
        Assert.False(Assert.Single(await f.Entries(document.Id)).ExportToJpk);
        Assert.Equal(1, await f.Db.DocumentChanges.CountAsync(x => x.RecordType == "DocumentConsent" && x.RecordId == document.Id && x.ActorId == f.Owner.Id));
        // Wiersz poza JPK nie dotyczy już wysłanego miesiąca; opis nigdy o niego nie pyta.
        await f.Patch(document.Id, DocumentFields.VatPeriod, 209906, 209904);
        await f.Patch(document.Id, DocumentFields.Description, "Paliwo", null);

        // Miesiąc zamknięty przez użytkownika: odmowa także ze zgodą; opis bez przeszkód.
        await Ok<JsonElement>(f.Edit.PostAsJsonAsync(Root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Vat, [209906]), Web));
        await f.Refused(document.Id, "period_closed", DocumentFields.VatRegister, null, VatRegister.NoDeductionId);
        await f.Patch(document.Id, DocumentFields.Notes, "Uwagi", null);
        await Ok<JsonElement>(f.Edit.DeleteAsync(Root + "/tax-settings/closed-periods/VAT/209906"));
        Assert.Null((await f.Patch(document.Id, DocumentFields.VatRegister, null, VatRegister.NoDeductionId)).Item.VatRegisterIds);
        Assert.Empty(await f.Entries(document.Id));
        await f.Refused(document.Id, "vat_register_required", DocumentFields.VatPeriod, 209906, null);

        // Kwoty poprawione ręcznie: rejestr i miesiąc tylko na zakładce; zmiana dokumentu zostawia wiersz i oznacza różnicę.
        await f.Patch(document.Id, DocumentFields.VatRegister, VatRegister.PurchaseId, null);
        var entry = Assert.Single(await Ok<VatRegisterEntryItem[]>(f.Edit.GetAsync(Root + $"/documents/{document.Id}/vat-register")));
        await Ok<VatDocumentRegister>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}",
            new VatEntryUpdateRequest(entry.RowVersion, entry.Period, entry.VatRegisterId, entry.SaleDate, [new("K_42", 90), new("K_43", 20)], entry.Markers), Web));
        await f.Refused(document.Id, "vat_entry_locked", DocumentFields.VatRegister, VatRegister.CarId, VatRegister.PurchaseId);
        await f.Refused(document.Id, "vat_entry_locked", DocumentFields.VatRegister, null, VatRegister.PurchaseId);
        var left = await f.Patch(document.Id, DocumentFields.ReceivedDate, "2099-04-02", "2099-03-05");
        Assert.Equal("K_42=90.00 K_43=20.00", await f.Amounts(document.Id));
        Assert.Contains(left.Messages, x => x.Contains("zostaje bez zmian"));
        Assert.Contains(DocumentGaps.VatDiffers, left.Item.Gaps!);
        Assert.NotNull(left.Item.VatLock);

        // Faktura z numerem KSeF: treści się nie zmienia, klasyfikację tak.
        var ksef = await f.Create(f.Data(f.Purchase, new(2099, 3, 7), "9999999999-20990307-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant() + "-AB"));
        await f.Refused(ksef.Id, "document_in_ksef", DocumentFields.Number, "X", ksef.Data.Header.Number);
        var classified = await f.Patch(ksef.Id, DocumentFields.VatRegister, VatRegister.CarId, null);
        Assert.Equal("3", classified.Item.VatRegisterIds);
        await f.Undo(ksef.Id, (await f.Patch(ksef.Id, DocumentFields.Description, "Leasing", null)).Undo!);
        await f.Refused(ksef.Id + 1_000_000, "document_not_found", DocumentFields.Number, "X", null, status: HttpStatusCode.NotFound);
    }

    // ADR-092 §3.2, §4.1: pozycje i podsumowanie VAT z panelu pod listą — tym samym zapisem, z wersją dokumentu.
    [PreservedVatSqlFact]
    public async Task RowFields_ChangeOneCell_AppendRow_FollowRegister_AndUndo()
    {
        await using var f = await Fixture.Open();
        var document = await f.Create(f.Data(f.Sale, new(2099, 8, 5)));
        const string name = DocumentRowFields.LinePrefix + "Name", net = DocumentRowFields.LinePrefix + "NetAmount", summaryNet = DocumentRowFields.SummaryPrefix + "NetAmount";
        async Task<DocumentData> Load() => (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{document.Id}"))).Data;

        // Bez wersji albo ze starą wersją program nie zgaduje, której pozycji dotyczy zmiana.
        var version = await f.Version(document.Id);
        var rename = new DocumentFieldsRequest(Guid.NewGuid(), [new(name, "Nowa nazwa", "Pozycja fikcyjna 1", 1)]);
        await Refused(f.Send(document.Id, rename), "document_field_conflict");
        await Ok<DocumentFieldsResponse>(f.Send(document.Id, rename with { RowVersion = version }));
        await Refused(f.Send(document.Id, new(Guid.NewGuid(), [new(name, "Inna", "Nowa nazwa", 1)], RowVersion: version)), "document_field_conflict");
        await Refused(f.Send(document.Id, new(Guid.NewGuid(), [new(name, "Inna", "Nowa nazwa")], RowVersion: await f.Version(document.Id))), "validation_failed", HttpStatusCode.BadRequest);
        Assert.Equal("Nowa nazwa", Assert.Single((await Load()).Lines!).Name);

        // Kwoty podsumowania VAT zmienia tylko użytkownik; „Cofnij” działa tak samo jak przy polach dokumentu.
        var summary = await f.Patch(document.Id, summaryNet, "150.5", "100", 1);
        Assert.Equal((150.5m, 100m), (Assert.Single((await Load()).VatSummaries!).NetAmount, (await Load()).Lines![0].NetAmount));
        await f.Undo(document.Id, summary.Undo!);
        Assert.Equal(100m, Assert.Single((await Load()).VatSummaries!).NetAmount);
        await f.Patch(document.Id, DocumentFields.VatRegister, 1, null);
        Assert.Equal("K_19=100.00 K_20=23.00", await f.Amounts(document.Id));

        // Miejsce za ostatnią pozycją dopisuje nową. Dokument jest w ewidencji: kwota pozycji bez kategorii VAT wymaga zgody.
        await f.Patch(document.Id, name, "Druga pozycja", null, 2);
        var append = new DocumentFieldsRequest(Guid.NewGuid(), [new(net, "50.5", null, 2)], RowVersion: await f.Version(document.Id));
        var asked = (await Refused(f.Send(document.Id, append), DocumentConfirmation.Code)).Confirmation!;
        Assert.Equal("vat_left", Assert.Single(asked.Questions).Code);
        await Ok<DocumentFieldsResponse>(f.Send(document.Id, append with { Agreement = asked.Token }));
        var data = await Load();
        Assert.Equal((2, "Druga pozycja", (decimal?)50.5m), (data.Lines![1].LineNumber, data.Lines[1].Name, data.Lines[1].NetAmount));
        Assert.Equal(100m, Assert.Single(data.VatSummaries!).NetAmount);
        await f.Refused(document.Id, "document_field_conflict", name, "Czwarta", null, 4);

        // Wiersz listy po działaniu w szczegółach jest taki sam jak na liście; innej firmy ani brakującego dokumentu nie ma.
        var row = await Ok<DocumentListItem>(f.Read.GetAsync(Root + $"/documents/{document.Id}/row"));
        Assert.Equal(("1", 2), (row.VatRegisterIds, row.LineCount));
        Assert.Equal(HttpStatusCode.NotFound, (await f.Read.GetAsync(Root + "/documents/2147483000/row")).StatusCode);

        // Treść faktury z KSeF: pozycje i podsumowanie VAT bez zmian.
        var ksef = await f.Create(f.Data(f.Sale, new(2099, 8, 6), "1234563218-20990806-ABCDEF123456-7A"));
        await Refused(f.Send(ksef.Id, new(Guid.NewGuid(), [new(net, "1", "100", 1)], RowVersion: await f.Version(ksef.Id))), "document_in_ksef");
        await Refused(f.Send(ksef.Id, new(Guid.NewGuid(), [new(summaryNet, "1", "100", 1)], RowVersion: await f.Version(ksef.Id))), "document_in_ksef");
    }

    [PreservedVatSqlFact]
    public async Task AccountingCategoryChosenInTable_EntersLedgerAndFollows()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        async Task<List<KpirEntry>> Book(int id) => await f.Db.KpirEntries.AsNoTracking().Where(x => x.DocumentId == id).ToListAsync();
        // Sprzedaż: kategoria od razu wpisuje do księgi, bez czekania na VAT.
        var sale = await f.Create(f.Data(f.Sale, new(2099, 6, 5), null, f.Line(1, 100, 23), f.Line(2, 50, 11.50m)));
        var first = await f.Patch(sale.Id, DocumentFields.AccountingCategory, f.SalesBook, null, 1);
        Assert.Empty(await Book(sale.Id));
        Assert.Contains(DocumentGaps.AccountingCategory, first.Item.Gaps!);
        var second = await f.Patch(sale.Id, DocumentFields.AccountingCategory, f.SalesBook, null, 2);
        var entry = Assert.Single(await Book(sale.Id));
        Assert.Equal((209906, (decimal?)150m), (entry.Period, entry.SalesRevenue));
        Assert.DoesNotContain(DocumentGaps.AccountingCategory, second.Item.Gaps!);
        Assert.Contains(second.Messages, x => x.StartsWith("Wpisano do księgi"));
        // Data przenosi wpis księgi do innego miesiąca po zgodzie; usunięcie kategorii wycofuje wpis.
        await f.Agreed(sale.Id, DocumentFields.IssueDate, "2099-07-01", "2099-06-05", "ledger_period");
        Assert.Equal(209907, Assert.Single(await Book(sale.Id)).Period);
        var cleared = await f.Patch(sale.Id, DocumentFields.AccountingCategory, null, f.SalesBook);
        Assert.Empty(await Book(sale.Id));
        await f.Undo(sale.Id, cleared.Undo!);
        Assert.Single(await Book(sale.Id));

        // Zakup: koszt zależy od odliczenia, więc wpis powstaje po wyborze rejestru VAT i zmienia się razem z nim.
        var purchase = await f.Create(f.Data(f.Purchase, new(2099, 6, 8)));
        var waiting = await f.Patch(purchase.Id, DocumentFields.AccountingCategory, f.CostBook, null);
        Assert.Contains("Wpis do księgi powstanie po wybraniu rejestru VAT.", waiting.Messages);
        Assert.Empty(await Book(purchase.Id));
        await f.Patch(purchase.Id, DocumentFields.VatRegister, VatRegister.PurchaseId, null);
        Assert.Equal(100m, Assert.Single(await Book(purchase.Id)).OtherExpenses);
        await f.Patch(purchase.Id, DocumentFields.VatRegister, VatRegister.CarId, VatRegister.PurchaseId);
        Assert.Equal(111.50m, Assert.Single(await Book(purchase.Id)).OtherExpenses);
        await f.Agreed(purchase.Id, DocumentFields.VatRegister, null, VatRegister.CarId, "ledger_out");
        Assert.Empty(await Book(purchase.Id));

        // Zamknięty miesiąc PIT nie zatrzymuje samej kategorii — program mówi, dlaczego wpisu nie ma; gotowego wpisu nie zmienia.
        await Ok<JsonElement>(f.Edit.PostAsJsonAsync(Root + "/tax-settings/closed-periods", new ClosedPeriodsRequest(ClosedPeriodAreas.Pit, [209907]), Web));
        await f.Refused(sale.Id, "period_closed", DocumentFields.AccountingCategory, null, f.SalesBook);
        var other = await f.Create(f.Data(f.Sale, new(2099, 7, 9)));
        Assert.Contains((await f.Patch(other.Id, DocumentFields.AccountingCategory, f.SalesBook, null)).Messages, x => x.StartsWith("Dokument nie trafił do księgi"));
        Assert.Empty(await Book(other.Id));

        // Ryczałt: ta sama zmiana wpisuje do ewidencji przychodów według stawki kategorii.
        await f.Form(2027, IncomeTaxForms.LumpSum);
        var rated = await f.Db.AccountingCategories.AsNoTracking().Where(x => x.LumpSumRate != null).OrderBy(x => x.Id).FirstAsync();
        var lump = await f.Create(f.Data(f.Sale, new(2027, 6, 5)));
        var recorded = await f.Patch(lump.Id, DocumentFields.AccountingCategory, rated.Id, null);
        Assert.True(await f.Db.RevenueEntries.CountAsync(x => x.DocumentId == lump.Id) == 1, string.Join(" ", recorded.Messages));
        await f.Patch(lump.Id, DocumentFields.AccountingCategory, null, rated.Id);
        Assert.False(await f.Db.RevenueEntries.AnyAsync(x => x.DocumentId == lump.Id));
    }

    // ADR-069 §7.3: dostawca z „VAT według daty otrzymania” i faktura z metodą kasową — miesiąc odliczenia, data zapłaty z listy także przy numerze KSeF.
    [PreservedVatSqlFact]
    public async Task PurchaseMonth_ByReceiptContractor_AndCashMethod()
    {
        await using var f = await Fixture.Open();
        var seller = new Contractor("fixture-vat-" + Guid.NewGuid().ToString("N")[..20], "Fikcyjny operator", "PL");
        f.Db.Contractors.Add(seller); await f.Db.SaveChangesAsync();
        var role = (await f.Db.DocumentPartyRoles.AsNoTracking().SingleAsync(x => x.Code == "Seller")).Id;
        DocumentData Bill()
        {
            var data = f.Data(f.Purchase, new(2099, 7, 15));
            return data with { Header = data.Header with { SaleDate = new(2099, 8, 9) }, Parties = [new(role, seller.Id)] };
        }
        var first = await f.Create(Bill());
        await f.Patch(first.Id, DocumentFields.VatRegister, 2, null);
        Assert.Equal(209908, (await f.Entries(first.Id)).Single().Period);

        (await f.Db.Contractors.SingleAsync(x => x.Id == seller.Id)).SetVatByReceipt(true);
        await f.Db.SaveChangesAsync(); f.Db.ChangeTracker.Clear();
        var second = await f.Create(Bill());
        await f.Patch(second.Id, DocumentFields.VatRegister, 2, null);
        Assert.Equal(209907, (await f.Entries(second.Id)).Single().Period);
        // Dokument ujęty wcześniej zostaje w swoim miesiącu, także po zmianie, która go zapisuje.
        await f.Patch(first.Id, DocumentFields.Notes, "Uwaga fikcyjna", null);
        Assert.Equal(209908, (await f.Entries(first.Id)).Single().Period);

        var cash = (await f.Db.DocumentDescriptionKinds.AsNoTracking().SingleAsync(x => x.Code == "CASH")).Id;
        var bill = Bill();
        var invoice = await f.Create(bill with { Header = bill.Header with { KsefNumber = "FIX-KSEF-" + Guid.NewGuid().ToString("N")[..12] }, Descriptions = [new(cash, Value: "1")] });
        var refused = await f.Refused(invoice.Id, "vat_entry_blocked", DocumentFields.VatRegister, 2, null);
        Assert.Contains("Data zapłaty", refused.Message);
        Assert.Empty(await f.Entries(invoice.Id));
        var paid = await f.Patch(invoice.Id, DocumentFields.PaidDate, "2099-10-05", null);
        Assert.Equal(new DateOnly(2099, 10, 5), paid.Item.PaidDate);
        await f.Patch(invoice.Id, DocumentFields.VatRegister, 2, null);
        Assert.Equal(209910, (await f.Entries(invoice.Id)).Single().Period);
        // Poprawiona data zapłaty przenosi wpis dopiero po zgodzie.
        await f.Agreed(invoice.Id, DocumentFields.PaidDate, "2099-11-02", "2099-10-05", "vat_period");
        Assert.Equal(209911, (await f.Entries(invoice.Id)).Single().Period);
    }

    [PreservedVatSqlFact]
    public async Task ListGapsMonthsAndNewColumns()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        var complete = await f.Create(f.Data(f.Sale, new(2099, 9, 5)));
        await f.Patch(complete.Id, DocumentFields.VatRegister, 1, null);
        var ready = await f.Patch(complete.Id, DocumentFields.AccountingCategory, f.SalesBook, null);
        Assert.Empty(ready.Item.Gaps!);
        var open = await f.Create(f.Data(f.Sale, new(2099, 9, 6), null, f.Line(1, 10, 2.30m), f.Line(2, 20, 4.60m) with { VatCategoryId = null }));
        var later = await f.Create(f.Data(f.Purchase, new(2099, 10, 1)));
        var due = await f.Patch(open.Id, DocumentFields.PaymentDue, "2099-09-20", null);
        Assert.Equal(new DateOnly(2099, 9, 20), due.Item.PaymentDueDate);

        // Liczby przy miesiącach są takie jak lista z tym samym ograniczeniem.
        var months = await Ok<DocumentMonthCount[]>(f.Read.PostAsJsonAsync(Root + "/documents/months", new DocumentMonthsRequest(TablePeriods.Issue, 209901, 209912), Web));
        async Task<DocumentListItem[]> List(int month, bool incomplete, params TableSort[] sort) => await Ok<DocumentListItem[]>(f.Read.PostAsJsonAsync(Root + "/documents/search",
            new DocumentSearchRequest(Period: new(TablePeriods.Issue, month, month), OnlyIncomplete: incomplete, Sort: sort.Length == 0 ? null : sort), Web));
        foreach (var month in new[] { 209909, 209910 })
        {
            var count = months.Single(x => x.Period == month);
            Assert.Equal((count.Total, count.Incomplete), ((await List(month, false)).Count(x => x.IssueDate is not null), (await List(month, true)).Count(x => x.IssueDate is not null)));
        }
        var september = await List(209909, true);
        Assert.Contains(september, x => x.Id == open.Id && x.Gaps!.Order().SequenceEqual(new[] { DocumentGaps.VatCategory, DocumentGaps.VatRegister, DocumentGaps.AccountingCategory }.Order()));
        Assert.DoesNotContain(september, x => x.Id == complete.Id);
        Assert.Contains(await List(209910, true), x => x.Id == later.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Read.PostAsJsonAsync(Root + "/documents/months", new DocumentMonthsRequest("Zła", 209901, 209912), Web)).StatusCode);

        // Stopka bez grupy z pozycji (faktura z samymi zerami w stopce): ewidencja liczona z pozycji nie „różni się od dokumentu”.
        var zeros = f.Data(f.Sale, new(2099, 11, 5));
        var odd = await f.Create(zeros with { VatSummaries = [new(f.Kr, null, 0, 0)] });
        var entered = await f.Patch(odd.Id, DocumentFields.VatRegister, 1, null);
        Assert.Equal("K_19=100.00 K_20=23.00", await f.Amounts(odd.Id));
        Assert.DoesNotContain(DocumentGaps.VatDiffers, entered.Item.Gaps!);

        // Nowe kolumny: sortowanie i autofiltr w SQL.
        foreach (var column in new[] { "VatCategory", "VatRegister", "VatPeriod", "AccountingCategory", "PaymentMethodName", "PaymentDueDate", "PaidDate" })
        {
            Assert.Contains(await List(209909, false, new TableSort(column, true)), x => x.Id == complete.Id);
            var values = await Ok<TableColumnValuesResponse>(f.Read.PostAsJsonAsync(Root + "/documents/column-values",
                new DocumentColumnValuesRequest(new DocumentSearchRequest(Period: new(TablePeriods.Issue, 209909, 209909)), column), Web));
            Assert.NotEmpty(values.Values);
        }
    }

    // §4.7: zapis hurtowy — podgląd bez zapisu, te same skutki co pojedynczo, odmowa jednego dokumentu nie zatrzymuje pozostałych.
    [PreservedVatSqlFact]
    public async Task Batch_PreviewsAndSavesEachDocumentSeparately()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        Task<DocumentBatchResult[]> Send(bool preview, params DocumentBatchItem[] items) => Ok<DocumentBatchResult[]>(f.Edit.PostAsJsonAsync(Root + "/documents/fields/batch", new DocumentBatchRequest(items, preview), Web));
        DocumentBatchItem Item(int id, params DocumentFieldChange[] changes) => new(id, new(Guid.NewGuid(), changes, OnlyEmpty: true));
        DocumentFieldChange[] sale = [new(DocumentFields.VatRegister, "1", null), new(DocumentFields.AccountingCategory, f.SalesBook.ToString(), null)];

        var open = await f.Create(f.Data(f.Sale, new(2099, 5, 5)));
        var twin = await f.Create(f.Data(f.Sale, new(2099, 5, 5)));
        var entered = await f.Create(f.Data(f.Sale, new(2099, 5, 6), null, f.Line(1, 100, 23) with { AccountingCategoryId = f.SalesBook }));
        await f.Patch(entered.Id, DocumentFields.VatRegister, 1, null);
        var purchase = await f.Create(f.Data(f.Purchase, new(2099, 5, 7)));
        var ksef = await f.Create(f.Data(f.Sale, new(2099, 6, 8), "5555555555-20990608-0123456789AB-01"));
        var issuer = await f.Db.DocumentChanges.AsNoTracking().Where(x => x.ActorId == f.Owner.Id).Select(x => x.ActorIssuerId).FirstAsync();
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 209906, Status = DeclarationStatus.Accepted, ActorId = f.Owner.Id, ActorIssuerId = issuer, ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();

        DocumentBatchItem[] items = [Item(open.Id, sale), Item(entered.Id, sale), Item(purchase.Id, sale), Item(ksef.Id, sale), Item(int.MaxValue, sale)];
        var preview = await Send(true, items);
        Assert.Equal(items.Select(x => x.DocumentId), preview.Select(x => x.DocumentId));
        Assert.Equal(("1", "209905"), (preview[0].Saved!.Item.VatRegisterIds, preview[0].Saved!.Item.VatPeriods));
        Assert.NotNull(preview[0].Saved!.Undo);
        Assert.Null(preview[1].Saved!.Undo); // wypełniony — nic się nie zmienia
        Assert.Equal("validation_failed", preview[2].Code); // rejestr sprzedaży na dokumencie zakupu
        Assert.Contains("vat_sent", preview[3].Questions!.Questions.Select(x => x.Code));
        Assert.Equal("document_not_found", preview[4].Code);
        Assert.Empty(await f.Entries(open.Id)); Assert.Empty(await f.Entries(ksef.Id));
        Assert.Equal(open.RowVersion, await f.Version(open.Id));
        Assert.False(await f.Db.KpirEntries.AnyAsync(x => x.DocumentId == open.Id));

        items[3] = items[3] with { Request = items[3].Request with { Agreement = preview[3].Questions!.Token } };
        var saved = await Send(false, items);
        Assert.Equal([true, true, false, true, false], saved.Select(x => x.Saved is not null));
        Assert.Equal("209906", saved[3].Saved!.Item.VatPeriods);
        Assert.Empty(await f.Entries(purchase.Id));
        // Te same skutki co wybór pojedynczo; ponowienie żądania nie tworzy drugiego wiersza.
        await f.Patch(twin.Id, DocumentFields.VatRegister, 1, null);
        await f.Patch(twin.Id, DocumentFields.AccountingCategory, f.SalesBook, null);
        Assert.Equal(await f.Amounts(twin.Id), await f.Amounts(open.Id));
        Assert.Equal(1, await f.Db.KpirEntries.CountAsync(x => x.DocumentId == open.Id));
        await Send(false, items[0]);
        Assert.Single(await f.Entries(open.Id));

        var undone = await Send(false, new DocumentBatchItem(open.Id, new(Guid.NewGuid(), saved[0].Saved!.Undo!.Changes, RestoreChangeId: saved[0].Saved!.Undo!.RestoreChangeId)));
        Assert.Null(undone[0].Saved!.Item.VatRegisterIds); Assert.Null(undone[0].Saved!.Item.AccountingCategoryIds);
        Assert.Empty(await f.Entries(open.Id));

        // §11.15: opis „tylko puste” — wpisuje się dokumentowi bez opisu, wpisany zostaje.
        var described = await Send(false, Item(open.Id, new DocumentFieldChange(DocumentFields.Description, "Opis hurtowy", null)));
        Assert.Equal("Opis hurtowy", described[0].Saved!.Item.Description);
        var kept = await Send(false, Item(open.Id, new DocumentFieldChange(DocumentFields.Description, "Inny opis", null)));
        Assert.Null(kept[0].Saved!.Undo);
        Assert.Equal("Opis hurtowy", await f.Db.Documents.AsNoTracking().Where(x => x.Id == open.Id).Select(x => x.Description).SingleAsync());

        // Tryb „tylko puste” nie czyści i nie zmienia innych pól; za dużo dokumentów i brak prawa — odmowa całości.
        await Refused(f.Send(open.Id, new(Guid.NewGuid(), [new(DocumentFields.Notes, "x", null)], OnlyEmpty: true)), "validation_failed", HttpStatusCode.BadRequest);
        await Refused(f.Edit.PostAsJsonAsync(Root + "/documents/fields/batch", new DocumentBatchRequest([.. Enumerable.Range(1, 51).Select(x => Item(x, sale))]), Web), "document_batch_invalid", HttpStatusCode.BadRequest);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Read.PostAsJsonAsync(Root + "/documents/fields/batch", new DocumentBatchRequest([items[0]]), Web)).StatusCode);
    }

    // §4.7 B: wybór towaru i „Uzupełnij z kartoteki” — puste pola z towaru i grup, bez zastępowania i bez zmiany treści faktury z KSeF.
    [PreservedVatSqlFact]
    public async Task Catalog_FillsEmptyFieldsFromProductAndGroups()
    {
        await using var f = await Fixture.Open();
        await f.Form(2099, IncomeTaxForms.Scale);
        var np = await f.Category("WDT"); // inna kategoria niż na dokumencie
        var low = (await f.Db.VatRates.AsNoTracking().SingleAsync(x => x.Code == "8")).Id;
        var mark = Guid.NewGuid().ToString("N")[..8];
        var top = new ProductGroup { Code = "FT" + mark, SaleAccountingCategoryId = f.SalesBook, PurchaseAccountingCategoryId = f.CostBook, VatCategoryId = np };
        f.Db.ProductGroups.Add(top); await f.Db.SaveChangesAsync();
        var group = new ProductGroup { Code = "FG" + mark, ParentId = top.Id, VatCategoryId = f.Kr };
        f.Db.ProductGroups.Add(group); await f.Db.SaveChangesAsync();
        var product = new Product { Name = "Towar fikcyjny " + mark, Code = "T" + mark, ProductGroupId = group.Id, VatRateId = low, Unit = "szt." };
        var twin = new Product { Name = "Dubel " + mark }; var twin2 = new Product { Name = "Dubel " + mark };
        f.Db.Products.AddRange(product, twin, twin2); await f.Db.SaveChangesAsync();
        f.Db.ChangeTracker.Clear();
        string id = product.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Grupa bliższa ma pierwszeństwo, brakujące pola daje grupa nadrzędna.
        var defaults = await Ok<ProductDefaults>(f.Read.GetAsync(Root + $"/documents/products/{product.Id}"));
        Assert.Equal((f.Kr, f.SalesBook, f.CostBook, low), (defaults.VatCategoryId, defaults.SaleAccountingCategoryId, defaults.PurchaseAccountingCategoryId, defaults.VatRateId));

        // Wybór towaru w pozycji: kategoria księgowa sprzedaży, wpis do księgi, nazwa i stawka z dokumentu zostają.
        var sale = await f.Create(f.Data(f.Sale, new(2099, 7, 1), null, f.Line(1, 100, 23), f.Line(2, 50, 11.5m)));
        var chosen = await f.Patch(sale.Id, DocumentFields.Product, id, null, 1);
        var data = (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{sale.Id}")));
        Assert.Equal((product.Id, f.SalesBook, "Pozycja fikcyjna 1", f.Rate), (data.Data.Lines![0].ProductId, data.Data.Lines[0].AccountingCategoryId, data.Data.Lines[0].Name, data.Data.Lines[0].VatRateId));
        Assert.Null(data.Data.Lines[1].AccountingCategoryId);
        Assert.Equal(defaults.Label, Assert.Single(data.Products).Label);
        var undone = await f.Undo(sale.Id, chosen.Undo!);
        Assert.Null(undone.Item.AccountingCategoryIds);

        // Nowa pozycja z towaru dostaje też nazwę, jednostkę i kategorię VAT; stawki nie, bo dokument ma już podsumowanie VAT.
        await f.Patch(sale.Id, DocumentFields.Product, id, null, 3);
        var added = (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{sale.Id}"))).Data.Lines![2];
        Assert.Equal((product.Name, "szt.", null, f.Kr), (added.Name, added.Unit, added.VatRateId, added.VatCategoryId));

        // Faktura z KSeF: powiązanie i kategorie wolno, treści nie; cofnięcie działa.
        var ksef = await f.Create(f.Data(f.Purchase, new(2099, 7, 2), "5555555555-20990702-0123456789AB-02"));
        var linked = await f.Patch(ksef.Id, DocumentFields.Product, id, null, 1);
        Assert.Equal(f.CostBook.ToString(), linked.Item.AccountingCategoryIds);
        var stored = (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{ksef.Id}"))).Data.Lines![0];
        Assert.Equal((f.Rate, null, "Pozycja fikcyjna 1"), (stored.VatRateId, stored.Unit, stored.Name));
        Assert.Null((await f.Undo(ksef.Id, linked.Undo!)).Item.AccountingCategoryIds);
        await Refused(f.Send(ksef.Id, new(Guid.NewGuid(), [new("Line.Name", "Inna", "Pozycja fikcyjna 1", 1)], RowVersion: await f.Version(ksef.Id))), "document_in_ksef");
        await Refused(f.Send(sale.Id, new(Guid.NewGuid(), [new(DocumentFields.Product, "2147483647", null, 1)], RowVersion: await f.Version(sale.Id))), "validation_failed", HttpStatusCode.BadRequest);

        // Raport: pozycja powiązana (różna stawka tylko pokazana), propozycja po całej nazwie, dwa towary o tej samej nazwie — bez propozycji.
        var mixed = await f.Create(f.Data(f.Sale, new(2099, 7, 3), null, f.Line(1, 100, 23) with { ProductId = product.Id, AccountingCategoryId = null },
            f.Line(2, 10, 2.3m) with { Name = " " + product.Name.ToUpperInvariant() }, f.Line(3, 10, 2.3m) with { Name = twin.Name }));
        var report = await Ok<DocumentCatalogLine[]>(f.Read.PostAsJsonAsync(Root + "/documents/catalog", new DocumentCatalogRequest([mixed.Id]), Web));
        Assert.Equal([(1, null), (2, ProductMatches.Name)], report.Select(x => (x.Line, x.Match)));
        Assert.All(report, x => { Assert.Equal(product.Id, x.ProductId); Assert.NotNull(x.Rate); Assert.NotEqual(x.Rate, x.ProductRate); });
        Assert.Equal(mixed.RowVersion, report[0].RowVersion);

        // „Uzupełnij z kartoteki”: tylko pozycje powiązane i tylko puste pola; drugi raz nic się nie zmienia.
        var filled = await f.Patch(mixed.Id, DocumentFields.FromCatalog, null, null);
        var lines = (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{mixed.Id}"))).Data.Lines!;
        Assert.Equal([f.SalesBook, null, null], lines.Select(x => x.AccountingCategoryId));
        Assert.All(lines, x => Assert.Equal(f.Rate, x.VatRateId));
        Assert.NotNull(filled.Undo);
        Assert.Null((await f.Patch(mixed.Id, DocumentFields.FromCatalog, null, null)).Undo);

        // Kategoria VAT tylko w podsumowaniu: dokument jest wypełniony, kartoteka jej nie rusza.
        var summary = await f.Create(f.Data(f.Sale, new(2099, 7, 4), null, f.Line(1, 100, 23) with { VatCategoryId = null, ProductId = product.Id }));
        await f.Patch(summary.Id, DocumentFields.FromCatalog, null, null);
        var kept = (await Ok<DocumentResponse>(f.Read.GetAsync(Root + $"/documents/{summary.Id}"))).Data;
        Assert.Null(kept.Lines![0].VatCategoryId); Assert.Equal(f.SalesBook, kept.Lines[0].AccountingCategoryId);
        await Refused(f.Read.PostAsJsonAsync(Root + "/documents/catalog", new DocumentCatalogRequest([]), Web), "document_catalog_invalid", HttpStatusCode.BadRequest);
    }

    // Migracja dwóch pól kategorii (§9 pkt 3) na danych użytkownika: strona według pola księgi i stawki ryczałtu, bez wskazania — obie.
    [PreservedVatSqlFact]
    public async Task ProductCategoriesMigration_MovesCategoryToItsSide()
    {
        await using var f = await Fixture.Open();
        var mark = Guid.NewGuid().ToString("N")[..8];
        var outside = new AccountingCategory { Code = "FX" + mark, Name = "Poza księgą (fikcyjna)" };
        var lump = new AccountingCategory { Code = "FR" + mark, Name = "Ryczałt (fikcyjna)", LumpSumRate = 8.5m };
        f.Db.AccountingCategories.AddRange(outside, lump);
        await f.Db.SaveChangesAsync();
        var migration = new Vatowiec.Core.Infrastructure.Persistence.Migrations.Company.ProductCategoriesAdr092();
        async Task Run(IReadOnlyList<Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation> operations)
        {
            foreach (var command in f.Db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsSqlGenerator>().Generate(operations))
                await f.Db.Database.ExecuteSqlRawAsync(command.CommandText.Replace("{", "{{").Replace("}", "}}"));
        }
        await Run(migration.DownOperations);
        foreach (var (name, category) in new[] { ("S", f.SalesBook), ("K", f.CostBook), ("X", outside.Id), ("R", lump.Id) })
            await f.Db.Database.ExecuteSqlAsync($"INSERT [core].[Products] ([Name], [AccountingCategoryId], [IsActive], [CreatedAtUtc], [UpdatedAtUtc]) VALUES ({mark + name}, {category}, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())");
        await Run(migration.UpOperations);
        var moved = await f.Db.Products.AsNoTracking().Where(x => x.Name.StartsWith(mark)).ToDictionaryAsync(x => x.Name[mark.Length..], x => (x.SaleAccountingCategoryId, x.PurchaseAccountingCategoryId));
        Assert.Equal((f.SalesBook, null), moved["S"]); Assert.Equal((null, f.CostBook), moved["K"]);
        Assert.Equal((outside.Id, outside.Id), moved["X"]); Assert.Equal((lump.Id, null), moved["R"]);
    }
}
