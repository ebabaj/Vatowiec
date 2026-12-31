using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// ADR-092 §11.24: usuwanie dokumentu razem z wpisami ewidencji, zakazy (KSeF, wysłany JPK) i ciągłość numerów serii (dane fikcyjne).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentRemovalSqlTests
{
    private const string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";
    private static readonly DateOnly Today = PolishTime.Today(TimeProvider.System);
    private static readonly int Period = Today.Year * 100 + Today.Month;
    private static string No(int number) => $"{number}/{Today.Year}";

    private static async Task<Task<HttpResponseMessage>> Delete(Fixture f, int id, string? token = null, string? renumber = null) =>
        f.Edit.DeleteAsync(Root + $"/documents/{id}?rowVersion={Uri.EscapeDataString(await f.Version(id))}&ask=true" + (token is null ? "" : $"&agreement={Uri.EscapeDataString(token)}&renumber={renumber}"));
    private static async Task<DocumentConfirmation> Asked(Fixture f, int id) => (await Refused(await Delete(f, id), DocumentConfirmation.Code)).Confirmation!;
    private static async Task Agree(Fixture f, int id, string? renumber = null)
    {
        using var response = await await Delete(f, id, (await Asked(f, id)).Token, renumber);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
    }

    // Kompletna sprzedaż: rejestr VAT i ewidencja przychodów wpisują się same.
    private static async Task<int> Sold(DocumentSaleSqlTests.Sale sale)
    {
        var id = (await sale.New()).Id;
        await sale.Type(id, DocumentFields.Counterparty, sale.Buyer);
        await sale.Type(id, DocumentFields.ItemName, "odlew");
        var done = await sale.Type(id, DocumentFields.NetTotal, "100");
        Assert.True(done.Item is { InVatRegister: true, InLedger: true }, string.Join(" ", done.Messages));
        return id;
    }

    private static async Task Declare(Fixture f, string status)
    {
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = Period, Status = status, IsExternal = true, ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();
    }

    // Miesiąc wysłany: wycofanie z ewidencji najpierw pyta.
    private static async Task Withdraw(Fixture f, int id)
    {
        var entry = Assert.Single(await f.Entries(id));
        var url = Root + $"/vat-register/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(Convert.ToBase64String(entry.RowVersion))}";
        var asked = (await Refused(f.Edit.DeleteAsync(url), DocumentConfirmation.Code)).Confirmation!;
        await Ok<VatDocumentRegister>(f.Edit.DeleteAsync(url + $"&agreement={Uri.EscapeDataString(asked.Token)}"));
    }

    [PreservedVatSqlFact]
    public async Task DocumentInRegisters_IsRemovedWithEntries_OnlyAfterConsent()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Earlier(1);
        var id = await Sold(sale);
        var question = Assert.Single((await Asked(f, id)).Questions);
        Assert.Contains($"w rejestrze VAT ({Today:MM.yyyy}) i w ewidencji przychodów ({Today:MM.yyyy}). Usunąć dokument razem z tymi wpisami?", question.Message);
        // Bez zgody albo z cudzą zgodą nic się nie zmienia.
        await Refused(await Delete(f, id, "zła zgoda"), DocumentConfirmation.Code);
        Assert.Single(await f.Entries(id));
        var closed = new ClosedPeriod { Area = ClosedPeriodAreas.Vat, Period = Period, ActorName = "test", ClosedAtUtc = DateTimeOffset.UtcNow };
        f.Db.ClosedPeriods.Add(closed); await f.Db.SaveChangesAsync();
        await Refused(await Delete(f, id), "period_closed");
        f.Db.ClosedPeriods.Remove(closed); await f.Db.SaveChangesAsync();
        await Agree(f, id);
        Assert.False(await f.Db.Documents.AnyAsync(x => x.Id == id)); Assert.Empty(await f.Entries(id));
        Assert.False(await f.Db.RevenueEntries.AnyAsync(x => x.DocumentId == id));
        var history = await f.Db.DocumentChanges.AsNoTracking().Where(x => x.AfterJson == null && x.ActorId == f.Owner.Id).Select(x => x.RecordType).ToListAsync();
        Assert.Contains("Document", history); Assert.Contains("VatRegisterEntry", history); Assert.Contains("RevenueEntry", history);
    }

    [PreservedVatSqlFact]
    public async Task SaleInKsefOrSentJpk_CannotBeRemoved_PurchaseAsksAboutCorrection()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Earlier(1);
        var id = await Sold(sale);
        var bought = (await f.Create(f.Data(f.Purchase, Today))).Id;
        await Ok<DocumentFieldsResponse>(f.Send(bought, new(Guid.NewGuid(), [new(DocumentFields.VatRegister, VatRegister.PurchaseId.ToString(), null)])));
        // Plik odrzucony się nie liczy.
        await Declare(f, DeclarationStatus.Rejected);
        Assert.Equal("document_removal", (await Asked(f, id)).Questions[0].Code);
        await Declare(f, DeclarationStatus.Accepted);
        Assert.Contains("korektę do zera", (await Refused(await Delete(f, id), "document_in_sent_jpk")).Message);
        // Zakup (§11.29): ostrzeżenie o korekcie wysłanego pliku, a po zgodzie wpis znika razem z dokumentem.
        var asked = (await Asked(f, bought)).Questions;
        Assert.Equal([DocumentQuestion.Sent, "document_removal"], asked.Select(x => x.Code));
        Assert.Contains($"JPK_V7M za {Today:MM.yyyy}", asked[0].Message); Assert.Contains("korektę tego pliku", asked[0].Message);
        Assert.Single(await f.Entries(bought));
        await Agree(f, bought);
        Assert.Empty(await f.Entries(bought)); Assert.False(await f.Db.Documents.AnyAsync(x => x.Id == bought));
        // Sprzedaż była w pliku wysłanym wcześniej — wycofanie niczego nie zmienia.
        await Withdraw(f, id);
        await Declare(f, DeclarationStatus.Sent);
        await Refused(await Delete(f, id), "document_in_sent_jpk");

        var ksef = (await f.Create(f.Data(f.Sale, Today, "1111111111-20261201-0123456789AB-01"))).Id;
        await Refused(await Delete(f, ksef), "document_in_ksef");
    }

    // §11.30: o usunięciu sprzedaży rozstrzyga pochodzenie — zaimportowaną można usunąć i pobrać ponownie, także z numerem KSeF i z wysłanego JPK.
    [PreservedVatSqlFact]
    public async Task ImportedSale_IsRemovedAfterConsent_EvenFromKsefAndSentJpk()
    {
        await using var f = await Fixture.Open();
        async Task<int> Imported(string correlation, DateTimeOffset at)
        {
            var row = new Document
            {
                DocumentKindId = f.Sale,
                AuthorContractorId = Contractor.OwnCompanyId,
                Number = "IMP/" + Guid.NewGuid().ToString("N")[..8],
                IssueDate = Today,
                KsefNumber = "1111111111-20261201-0123456789AB-01"
            };
            f.Db.Documents.Add(row); await f.Db.SaveChangesAsync();
            f.Db.DocumentChanges.Add(new DocumentChange("Document", row.Id, f.Owner.Id, Guid.NewGuid(), "import", at, correlation, null, "{}"));
            f.Db.VatRegisterEntries.Add(new() { DocumentId = row.Id, Register = VatRegisterKind.Sale, VatRegisterId = VatRegister.SaleId, Period = Period, SaleDate = Today });
            await f.Db.SaveChangesAsync();
            return row.Id;
        }
        var id = await Imported("fakturaxl-test", DateTimeOffset.UtcNow);
        await Declare(f, DeclarationStatus.Accepted);
        var asked = (await Asked(f, id)).Questions;
        Assert.Equal([DocumentQuestion.Sent, DocumentQuestion.Imported, "document_removal"], asked.Select(x => x.Code));
        Assert.Contains("w KSeF faktura zostaje", asked[1].Message);
        await Agree(f, id);
        Assert.False(await f.Db.Documents.AnyAsync(x => x.Id == id)); Assert.Empty(await f.Entries(id));

        // Pierwsze importy nie znakowały historii: rozpoznaje je chwila importu tego samego użytkownika. Bez niej to dokument wpisany ręcznie.
        var old = await Imported("0HNTEST:00000001", DateTimeOffset.UtcNow.AddDays(-30));
        await Refused(await Delete(f, old), "document_in_ksef");
        f.Db.DocumentChanges.Add(new DocumentChange("Document", old, f.Owner.Id, Guid.NewGuid(), "import", DateTimeOffset.UtcNow, "0HNTEST:00000002", null, "{}"));
        f.Db.VatRegisterImports.Add(new VatRegisterImport { Period = Period, FormCode = "JPK_FA (4)", FileName = "a.xml", FileHash = new string('A', 64), ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();
        Assert.Equal(DocumentQuestion.Imported, (await Asked(f, old)).Questions.Single(x => x.Code == DocumentQuestion.Imported).Code);
    }

    // §11.29: wiele dokumentów naraz — sprawdzenie niczego nie usuwa, odmowa jednego nie zatrzymuje pozostałych.
    [PreservedVatSqlFact]
    public async Task ManyDocuments_AreRemovedWithEntries_AndRefusedOnesStay()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Earlier(14);
        await sale.Series(f.Sale, "{NR}/{RRRR}", document: true, continuity: true);
        int a = await Sold(sale), b = await Sold(sale), last = await Sold(sale);
        var bought = (await f.Create(f.Data(f.Purchase, Today))).Id;
        await Ok<DocumentFieldsResponse>(f.Send(bought, new(Guid.NewGuid(), [new(DocumentFields.VatRegister, VatRegister.PurchaseId.ToString(), null)])));
        var ksef = (await f.Create(f.Data(f.Sale, Today, "1111111111-20261201-0123456789AB-01"))).Id;
        // b wskazuje a (np. korekta): a da się usunąć tylko razem z nim i po nim.
        f.Db.DocumentRelations.Add(new DocumentRelation { DocumentId = b, RelatedDocumentId = a, RelationKindId = (await f.Db.DocumentRelationKinds.FirstAsync()).Id }); await f.Db.SaveChangesAsync();
        async Task<DocumentRemovalResult[]> Send(bool preview, int[]? together, params (int Id, string? Token)[] items)
        {
            var list = new List<DocumentRemovalItem>();
            foreach (var x in items) list.Add(new(x.Id, await f.Version(x.Id), x.Token));
            return await Ok<DocumentRemovalResult[]>(f.Edit.PostAsJsonAsync(Root + "/documents/removal", new DocumentRemovalRequest([.. list], preview, together)));
        }
        Assert.Equal("document_referenced", Assert.Single(await Send(true, null, (a, null))).Code);
        var plan = await Send(true, [b], (a, null), (bought, null), (ksef, null));
        Assert.Equal([null, null, "document_in_ksef"], plan.Select(x => x.Code));
        Assert.All(plan[..2], x => Assert.True(x.Questions!.Questions.Single(q => q.Code == "document_removal").InRegisters));
        var tokenB = Assert.Single(await Send(true, null, (b, null))).Questions!.Token;
        Assert.Equal(5, await f.Db.Documents.CountAsync(x => new[] { a, b, last, bought, ksef }.Contains(x.Id)));

        // Bez zgody nic nie znika.
        Assert.NotNull(Assert.Single(await Send(false, null, (bought, null))).Questions);
        var done = await Send(false, null, (a, plan[0].Questions!.Token), (bought, plan[1].Questions!.Token), (b, tokenB), (ksef, "x"));
        Assert.Equal([false, true, true, false], done.Select(x => x.Removed)); Assert.Equal("document_referenced", done[0].Code);
        // Zgoda na a obowiązuje dalej, choć w międzyczasie usunięto następny numer serii.
        Assert.True(Assert.Single(await Send(false, null, (a, plan[0].Questions!.Token))).Removed);
        Assert.Equal([last, ksef], await f.Db.Documents.Where(x => new[] { a, b, last, bought, ksef }.Contains(x.Id)).Select(x => x.Id).OrderBy(x => x).ToArrayAsync());
        Assert.Empty(await f.Entries(bought)); Assert.Empty(await f.Entries(a));
        Assert.Equal(No(17), (await sale.Data(last)).Header.Number);
    }

    [PreservedVatSqlFact]
    public async Task GapCanBeLeft_AndTheFreeNumberIsOfferedNextTime()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Earlier(14);
        var series = await sale.Series(f.Sale, "{NR}/{RRRR}", document: true, continuity: true);
        int a = await Sold(sale), b = await Sold(sale), c = await Sold(sale);
        var asked = await Asked(f, a);
        var gap = asked.Questions.Single(x => x.Code == DocumentQuestion.NumberGap);
        Assert.Equal([(b, No(16), No(15)), (c, No(17), No(16))], gap.Renumber!.Select(x => (x.DocumentId, x.From, x.To)));
        await Agree(f, a);
        Assert.Equal((No(16), No(17)), ((await sale.Data(b)).Header.Number, (await sale.Data(c)).Header.Number));
        Assert.Equal([No(15)], Assert.Single((await f.Read.GetFromJsonAsync<DocumentSeriesGaps[]>(Root + $"/numbering-series/{series}/gaps"))!).Missing);

        var next = await sale.New();
        Assert.Equal((No(18), No(15)), (next.Data.Header.Number, Assert.Single(next.FreeNumbers!).Free));
        await sale.Type(next.Id, DocumentFields.Number, No(15), No(18));
        Assert.Empty((await f.Read.GetFromJsonAsync<DocumentSeriesGaps[]>(Root + $"/numbering-series/{series}/gaps"))!);
        var last = await sale.New();
        Assert.Equal(No(18), last.Data.Header.Number); Assert.Empty(last.FreeNumbers ?? []);
        // Ostatni numer i seria bez kontroli: zwykłe pytanie o usunięcie.
        Assert.Equal("document_removal", Assert.Single((await Asked(f, last.Id)).Questions).Code);
        await f.Db.NumberingSeries.Where(x => x.Id == series).ExecuteUpdateAsync(u => u.SetProperty(x => x.CheckContinuity, false));
        Assert.Equal("document_removal", Assert.Single((await Asked(f, b)).Questions).Code);
    }

    [PreservedVatSqlFact]
    public async Task FollowingInvoicesAreRenumbered_WithTheirEntries_UnlessOneIsInKsef()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Earlier(14);
        await sale.Series(f.Sale, "{NR}/{RRRR}", document: true, continuity: true);
        int a = await Sold(sale), b = await Sold(sale), c = await Sold(sale);
        await f.Db.Documents.Where(x => x.Id == c).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, "1111111111-20261201-0123456789AB-01"));
        var blocked = (await Asked(f, a)).Questions.Single(x => x.Code == DocumentQuestion.NumberGap);
        Assert.Null(blocked.Renumber); Assert.Contains($"{No(17)} ma numer KSeF", blocked.Message);
        await f.Db.Documents.Where(x => x.Id == c).ExecuteUpdateAsync(u => u.SetProperty(x => x.KsefNumber, (string?)null));
        await Agree(f, a, DocumentFields.Number);
        Assert.Equal((No(15), No(16)), ((await sale.Data(b)).Header.Number, (await sale.Data(c)).Header.Number));
        Assert.Equal(No(15), (await f.Db.RevenueEntries.AsNoTracking().SingleAsync(x => x.DocumentId == b)).ProofNumber);

        // Ręczna zmiana numeru w środku pyta tak samo; przenumerowanie obejmuje następne.
        var request = new DocumentFieldsRequest(Guid.NewGuid(), [new(DocumentFields.Number, "KOPIA", No(15))]);
        var question = (await Refused(f.Send(b, request), DocumentConfirmation.Code)).Confirmation!;
        Assert.Equal(DocumentQuestion.NumberGap, Assert.Single(question.Questions).Code);
        var saved = await Ok<DocumentFieldsResponse>(f.Send(b, request with { Agreement = question.Token, Renumber = [DocumentFields.Number] }));
        Assert.Equal(c, Assert.Single(saved.Renumbered!)); Assert.Null(saved.Undo);
        Assert.Equal(No(15), (await sale.Data(c)).Header.Number);
    }

    // Numer ewidencyjny zakupu: numer KSeF nie przeszkadza w przenumerowaniu.
    [PreservedVatSqlFact]
    public async Task InternalNumbersOfPurchases_AreRenumberedToo()
    {
        await using var f = await Fixture.Open();
        var sale = await DocumentSaleSqlTests.Sale.Open(f);
        await sale.Series(f.Purchase, "RZ/{NR:3}", document: false, continuity: true);
        var first = await f.Create(f.Data(f.Purchase, Today)); var second = await f.Create(f.Data(f.Purchase, Today)); var third = await f.Create(f.Data(f.Purchase, Today, "1111111111-20261201-0123456789AB-01"));
        Assert.Equal(("RZ/001", "RZ/002", "RZ/003"), (first.Data.Header.InternalNumber, second.Data.Header.InternalNumber, third.Data.Header.InternalNumber));
        await Agree(f, second.Id, DocumentFields.InternalNumber);
        Assert.Equal("RZ/002", (await sale.Data(third.Id)).Header.InternalNumber);
        Assert.Equal("RZ/003", (await f.Create(f.Data(f.Purchase, Today))).Data.Header.InternalNumber);
        // Wzór nie ma roku: zmiana daty na poprzedni rok zwalnia numer ze środka serii.
        var moved = await Refused(f.Send(first.Id, new(Guid.NewGuid(), [new(DocumentFields.IssueDate, Today.AddYears(-1).ToString("yyyy-MM-dd"), Today.ToString("yyyy-MM-dd"))])), DocumentConfirmation.Code);
        Assert.Contains("RZ/001", Assert.Single(moved.Confirmation!.Questions).Message);
    }
}
