using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.DocumentFieldsApiSqlTests;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (docs/przeglad-kodu-2026-12-24.md): przykłady z raportu na bazie danych. Dane fikcyjne, rok 2099,
// wszystko w transakcjach wycofywanych na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class Review20261224SqlTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly string Root = "/api/v1/companies/aaaaaaaa-0000-4000-8000-000000000001";

    private static async Task<(DocumentResponse Document, VatEntryProposal Proposal)> Proposed(Fixture f, DocumentData data)
    {
        var document = await f.Create(data);
        return (document, await Ok<VatEntryProposal>(f.Edit.PostAsJsonAsync(Root + $"/documents/{document.Id}/vat-register/proposal", new VatEntryProposalRequest(), Web)));
    }

    private static Task<HttpResponseMessage> Save(Fixture f, int id, VatEntryProposal proposal, bool state = true) =>
        f.Edit.PostAsJsonAsync(Root + $"/documents/{id}/vat-register", new VatEntrySaveRequest(Guid.NewGuid(), proposal.DocumentRowVersion, proposal.Entries, state ? proposal.RegisterState : null), Web);

    // A5: dwie osoby zapisują tę samą propozycję dokumentu bez pozycji.
    [PreservedVatSqlFact]
    public async Task A5_SameProposalOfDocumentWithoutLines_IsNotSavedTwice()
    {
        await using var f = await Fixture.Open();
        var (document, proposal) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 5)) with { Lines = [] });
        await Ok<VatDocumentRegister>(Save(f, document.Id, proposal));
        await Refused(Save(f, document.Id, proposal), "vat_register_changed");
        await Refused(Save(f, document.Id, proposal, false), "vat_register_changed"); // starszy klient, bez znacznika stanu
        Assert.Single(await f.Entries(document.Id));
    }

    // B1: ewidencja miesiąca z wysłanym JPK — pytanie o zgodę przy wpisie, zmianie i wycofaniu, bez zapisu.
    [PreservedVatSqlFact]
    public async Task B1_ChangeOfSentMonth_AsksForConsent()
    {
        await using var f = await Fixture.Open();
        var (saved, first) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 5)));
        var entry = Assert.Single((await Ok<VatDocumentRegister>(Save(f, saved.Id, first))).Entries);
        var (other, second) = await Proposed(f, f.Data(f.Sale, new(2099, 3, 6)));
        f.Db.Declarations.Add(new Declaration { FormCode = "JPK_V7M", Period = 209903, Status = DeclarationStatus.Accepted, ActorId = f.Owner.Id, ActorIssuerId = Guid.NewGuid(), ActorName = "Fikcyjny" });
        await f.Db.SaveChangesAsync();

        var asked = new List<string>();
        async Task Ask(string what, Task<HttpResponseMessage> call)
        {
            using var response = await call;
            if (response.StatusCode == HttpStatusCode.Conflict && (await response.Content.ReadAsStringAsync()).Contains(DocumentConfirmation.Code)) asked.Add(what);
        }
        await Ask("wpis", Save(f, other.Id, second));
        await Ask("zmiana", f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}",
            new VatEntryUpdateRequest(entry.RowVersion, 209904, entry.VatRegisterId, entry.SaleDate, entry.Amounts, entry.Markers), Web));
        var version = Convert.ToBase64String((await f.Entries(saved.Id)).Single().RowVersion);
        await Ask("wycofanie", f.Edit.DeleteAsync(Root + $"/vat-register/entries/{entry.Id}?rowVersion={Uri.EscapeDataString(version)}"));
        Assert.Equal(["wpis", "zmiana", "wycofanie"], asked);
        Assert.Equal(209903, (await f.Entries(saved.Id)).Single().Period);
        Assert.Empty(await f.Entries(other.Id));

        // Po zgodzie ta sama zmiana się zapisuje; zgoda na jedną zmianę nie działa dla innej.
        async Task<string> Token(Task<HttpResponseMessage> call)
        {
            using var response = await call;
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("confirmation").GetProperty("token").GetString()!;
        }
        var update = new VatEntryUpdateRequest(version, 209904, entry.VatRegisterId, entry.SaleDate, entry.Amounts, entry.Markers);
        var agreed = await Token(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update, Web));
        Assert.NotEqual(agreed, await Token(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update with { Period = 209905, Agreement = agreed }, Web)));
        await Ok<VatDocumentRegister>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{entry.Id}", update with { Agreement = agreed }, Web));
        Assert.Equal(209904, (await f.Entries(saved.Id)).Single().Period);
        var save = new VatEntrySaveRequest(Guid.NewGuid(), second.DocumentRowVersion, second.Entries, second.RegisterState);
        var added = Assert.Single((await Ok<VatDocumentRegister>(f.Edit.PostAsJsonAsync(Root + $"/documents/{other.Id}/vat-register",
            save with { Agreement = await Token(f.Edit.PostAsJsonAsync(Root + $"/documents/{other.Id}/vat-register", save, Web)) }, Web))).Entries);
        // Sama uwaga nie zmienia pliku JPK, więc program nie pyta.
        added = Assert.Single((await Ok<VatDocumentRegister>(f.Edit.PutAsJsonAsync(Root + $"/vat-register/entries/{added.Id}",
            new VatEntryUpdateRequest(added.RowVersion, added.Period, added.VatRegisterId, added.SaleDate, added.Amounts, added.Markers, Notes: "notatka"), Web))).Entries);
        var path = Root + $"/vat-register/entries/{added.Id}?rowVersion={Uri.EscapeDataString(added.RowVersion)}";
        await Ok<VatDocumentRegister>(f.Edit.DeleteAsync(path + "&agreement=" + Uri.EscapeDataString(await Token(f.Edit.DeleteAsync(path)))));
        Assert.Empty(await f.Entries(other.Id));
    }

    // B2: dochód pliku JPK_PKPIR liczy się z miesięcy księgi, bez wpisów z miesięcy ryczałtu.
    [PreservedVatSqlFact]
    public async Task B2_IncomeOfKpirFile_SkipsLumpSumMonths()
    {
        await using var f = await Fixture.Open();
        await f.Db.Database.ExecuteSqlRawAsync("DELETE FROM doc.KpirEntries; DELETE FROM core.TaxYearSettings;");
        f.Db.TaxYearSettings.AddRange(new TaxYearSetting { Year = 2026, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.LumpSum }, new TaxYearSetting { Year = 2026, FromMonth = 4, IncomeTaxForm = IncomeTaxForms.Scale });
        foreach (var (month, amount) in new[] { (1, 10000m), (4, 500m) })
        {
            var document = await f.Create(f.Data(f.Sale, new(2026, month, 5)));
            f.Db.KpirEntries.Add(new KpirEntry { DocumentId = document.Id, Period = 202600 + month, EventDate = new(2026, month, 5), ProofNumber = $"FIX/{month}", Description = "Sprzedaż", SalesRevenue = amount });
        }
        await f.Db.SaveChangesAsync();
        var preview = await Ok<JpkLedgerPreview>(f.Edit.PostAsJsonAsync(Root + "/jpk-ledgers/preview",
            new JpkLedgerRequest(JpkLedgerKinds.Kpir, true, new(2026, 4, 1), new(2026, 4, 30), new(Opening: 0, Closing: 0)), Web));
        Assert.Equal((500m, 500m), (preview.Total, preview.Income!.Revenue));
    }

    // B6: dokument z importu ujęty w księdze albo ewidencji przychodów nie jest po cichu zastępowany przez ponowny import.
    [PreservedVatSqlFact]
    public async Task B6_DocumentInLedger_IsNotReplacedByImport()
    {
        await using var f = await Fixture.Open();
        async Task<int> Imported()
        {
            var row = new Document { DocumentKindId = f.Sale, AuthorContractorId = Contractor.OwnCompanyId, Number = "FIX/" + Guid.NewGuid().ToString("N")[..8], IssueDate = new(2099, 3, 5) };
            f.Db.Documents.Add(row);
            await f.Db.SaveChangesAsync();
            f.Db.DocumentChanges.Add(new DocumentChange("Document", row.Id, f.Owner.Id, Guid.NewGuid(), "import", DateTimeOffset.UtcNow, "fakturaxl-test", null, "{}"));
            await f.Db.SaveChangesAsync();
            return row.Id;
        }
        var (free, kpir, revenue) = (await Imported(), await Imported(), await Imported());
        f.Db.KpirEntries.Add(new KpirEntry { DocumentId = kpir, Period = 209903, EventDate = new(2099, 3, 5), SalesRevenue = 1000 });
        f.Db.RevenueEntries.Add(new RevenueEntry { DocumentId = revenue, Period = 209903, EntryDate = new(2099, 3, 5), RevenueDate = new(2099, 3, 5) });
        await f.Db.SaveChangesAsync();
        Assert.Null(await VatRegisterImporter.ReplacementConflict(f.Db, [free], false, default));
        Assert.NotNull(await VatRegisterImporter.ReplacementConflict(f.Db, [kpir], false, default));
        Assert.NotNull(await VatRegisterImporter.ReplacementConflict(f.Db, [revenue], false, default));
    }
}
