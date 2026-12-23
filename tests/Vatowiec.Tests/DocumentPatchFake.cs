using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092: atrapa zapisu pól dokumentu — konflikt i zmiana treści według tych samych reguł co serwer (DocumentFieldEdits),
// bez ewidencji VAT, księgi i bazy.
internal static class DocumentPatchFake
{
    private const int BuyerRole = 2;
    // Treść sprzed zmiany: serwer cofa ją po numerze zmiany z historii (RestoreChangeId), a w Changes cofnięcia są tylko pola ewidencji.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, DocumentData> Before = new();

    public static (DocumentResponse Document, DocumentFieldsResponse Response) Apply(DocumentResponse current, DocumentListItem row, DocumentFieldsRequest request)
    {
        var before = row;
        var data = request.RestoreChangeId is { } restored ? Before[restored] : current.Data;
        foreach (var change in request.Changes)
        {
            if (change.Line is not null && request.RowVersion != current.RowVersion) throw new ApiException(409, "Dokument zmienił się.") { Code = "document_field_conflict" };
            // Tylko puste (§4.7): wypełnione zostaje bez zmian i bez konfliktu.
            if (request.OnlyEmpty)
            {
                if (change.Field != DocumentFields.VatRegister) data = DocumentFieldEdits.Fill(data, change.Field, change.Value);
                else row = row with { VatRegisterIds = row.VatRegisterIds ?? change.Value };
                continue;
            }
            if (DocumentFields.Register.Contains(change.Field))
            {
                row = change.Field == DocumentFields.VatRegister ? row with { VatRegisterIds = change.Value } : row with { VatPeriods = change.Value };
                continue;
            }
            var now = DocumentFieldEdits.Current(data, change.Field, change.Line, BuyerRole);
            if (now != change.Seen) throw new ApiException(409, $"Na serwerze jest teraz „{now}”.") { Code = "document_field_conflict" };
            try { data = DocumentFieldEdits.Apply(data, change.Field, change.Value, change.Line, BuyerRole); }
            catch (DocumentFieldException ex) { throw new ApiException(400, ex.Message) { Code = ex.Code }; }
        }
        if (request.OnlyEmpty && System.Text.Json.JsonSerializer.Serialize(data) == System.Text.Json.JsonSerializer.Serialize(current.Data) && row.VatRegisterIds == before.VatRegisterIds)
            return (current, new(row, [], null));
        var version = Convert.FromBase64String(current.RowVersion);
        version[^1]++;
        var saved = current with { Data = data, RowVersion = Convert.ToBase64String(version) };
        var changeId = Guid.NewGuid();
        Before[changeId] = current.Data;
        return (saved, new(Row(saved, row), [], new(changeId, [.. request.Changes.Where(x => DocumentFields.Register.Contains(x.Field) && (!request.OnlyEmpty || row.VatRegisterIds != before.VatRegisterIds)).Select(x => new DocumentFieldChange(x.Field, x.Seen, x.Value))])));
    }

    public static DocumentListItem Row(DocumentResponse document, DocumentListItem row)
    {
        var (h, data) = (document.Data.Header, document.Data);
        var counterparty = (data.Parties ?? []).FirstOrDefault(x => x.PartyRoleId == BuyerRole)?.ContractorId ?? row.CounterpartyId;
        return row with
        {
            Number = h.Number,
            IssueDate = h.IssueDate,
            SaleDate = h.SaleDate,
            ReceivedDate = h.ReceivedDate,
            Description = h.Description,
            Notes = h.Notes,
            Attention = h.Attention,
            CurrencyCode = h.CurrencyCode,
            CounterpartyId = counterparty,
            CounterpartyName = document.PartyViews?.FirstOrDefault(x => x.ContractorId == counterparty)?.Name ?? row.CounterpartyName,
            VatCategoryIds = DocumentFieldEdits.Current(data, DocumentFields.VatCategory, null, BuyerRole),
            AccountingCategoryIds = DocumentFieldEdits.Current(data, DocumentFields.AccountingCategory, null, BuyerRole),
            RowVersion = document.RowVersion
        };
    }
}
