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
}
