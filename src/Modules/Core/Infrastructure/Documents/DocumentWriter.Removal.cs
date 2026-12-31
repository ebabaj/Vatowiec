using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Documents.DocumentStore;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.24 (właściciel 2026-12-26): usunięcie dokumentu razem z jego wpisami w ewidencjach — po zgodzie, w jednej transakcji. Rozstrzyga
// pochodzenie (§11.30): sprzedaży wystawionej w VATowcu, która jest w KSeF albo w wysłanym JPK, nie usuwa się nigdy (korekta do zera); przy zakupie
// i przy sprzedaży z importu, którą można pobrać ponownie, program ostrzega o korekcie pliku.
public sealed partial class DocumentWriter
{
    /// <summary>ask — pytanie także o dokument, którego nie ma w żadnej ewidencji. many — usuwanie wielu naraz (§11.29): luki w numeracji zostają, a zgoda nie zależy
    /// od tego, które z pozostałych już usunięto; together — dokumenty usuwane razem (tylko przy sprawdzaniu, bez zgody).</summary>
    public async Task Delete(int documentId, string? rowVersion, bool ask, string? agreement, string[]? renumber, VatEntryActor actor, CancellationToken ct,
        bool many = false, IReadOnlySet<int>? together = null)
    {
        var version = Version(rowVersion);
        if (version.Length != 8) throw Invalid("RowVersion", "Brak bieżącej wersji dokumentu. Odśwież listę.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        await Lock(ct);
        var document = await db.Documents.AsTracking().SingleOrDefaultAsync(x => x.Id == documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        var loaded = (await Load(db, companyId, documentId, ct))!;
        if (!document.RowVersion.SequenceEqual(version)) throw new DocumentConflictException(loaded);
        var sent = await EnsureRemovable(document, together, ct);

        var data = loaded.Data;
        var vat = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => x.Period).ToArrayAsync(ct);
        var kpir = await db.KpirEntries.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => x.Period).ToArrayAsync(ct);
        var revenue = await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => x.Period).ToArrayAsync(ct);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Vat, vat, ct) is { } closedVat) throw Error(409, ClosedPeriodGuard.Code, closedVat);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [.. kpir, .. revenue], ct) is { } closedPit) throw Error(409, ClosedPeriodGuard.Code, closedPit);

        var item = await Item(documentId, ct);
        var name = $"{item.KindSymbol} {item.Number ?? item.InternalNumber ?? $"nr {documentId}"}{(item.CounterpartyName is { Length: > 0 } party ? $" ({party})" : "")}";
        static string Months(int[] periods) => string.Join(", ", periods.Distinct().Order().Select(ClosedPeriodAreas.Month));
        List<string> places = [];
        if (vat.Length > 0) places.Add($"w rejestrze VAT ({Months(vat)})");
        if (kpir.Length > 0) places.Add($"w księdze przychodów i rozchodów ({Months(kpir)})");
        if (revenue.Length > 0) places.Add($"w ewidencji przychodów ({Months(revenue)})");
        var ksef = await db.KsefInvoices.AsNoTracking().AnyAsync(x => x.DocumentId == documentId, ct) ? " Faktura zostanie w „Fakturach z KSeF” i można ją dodać ponownie." : "";
        var questions = new List<DocumentQuestion>();
        if (sent is not null) questions.Add(new(DocumentQuestion.Sent, $"Dokument jest w wysłanym pliku {sent}. Po usunięciu trzeba będzie wysłać korektę tego pliku, chyba że dodasz dokument ponownie z tą samą treścią."));
        if (await Direction(document.DocumentKindId, ct) == DocumentDirection.Sale && document.KsefNumber is { Length: > 0 } number)
            questions.Add(new(DocumentQuestion.Imported, $"Faktura sprzedaży ma numer KSeF {number}. Usunięcie dotyczy tylko VATowca — w KSeF faktura zostaje. Dokument pochodzi z importu, więc można go pobrać ponownie."));
        if (places.Count > 0) questions.Add(new("document_removal", $"{name} jest {string.Join(places.Count > 2 ? ", " : " i ", places)}. Usunąć dokument razem z {(places.Count == 1 && vat.Length + kpir.Length + revenue.Length == 1 ? "tym wpisem" : "tymi wpisami")}?{ksef}") { InRegisters = true });
        else if (ask) questions.Add(new("document_removal", $"Usunąć {name}?{ksef}"));
        var numbers = await NumberQuestions(documentId, data.Header, null, ct);
        questions.AddRange(numbers);
        if (questions.Count > 0)
        {
            var token = Hash(new { documentId, rowVersion, questions = many ? questions.Where(x => x.Code != DocumentQuestion.NumberGap) : questions, Vat = await _vat.Snapshot(documentId, ct), Ledger = await _ledger.Snapshot(documentId, ct) });
            if (together is not null || agreement != token) throw new DocumentConfirmationException(new(token, [.. questions]));
            db.DocumentChanges.Add(Change(ConsentRecord, documentId, actor, null, JsonSerializer.Serialize(new { Questions = questions, Renumber = renumber }, Json)));
        }

        await _vat.WithdrawDocument(documentId, actor, ct);
        await new KpirEntryService(db, clock).WithdrawDocument(documentId, actor, ct);
        if (revenue.Length > 0) await new RevenueEntryService(db, clock, rules).Replace(documentId, [], actor, ct);
        await DeleteChildren(db, documentId, ct);
        // ADR-069 §9 pkt 16: decyzja „rozpatrzono w całości” dotyczy tylko tego dokumentu.
        await db.VatRegisterCoverage.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
        // ADR-053: powiązanie z FakturaXL — kolejne pobranie miesiąca założy dokument od nowa.
        await db.FakturaXlDocumentLinks.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
        // ADR-055: faktura zostaje w skrzynce KSeF, traci tylko powiązanie z dokumentem.
        await db.KsefInvoices.Where(x => x.DocumentId == documentId).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
        // ADR-099 §4: historia nieudanych i próbnych wysyłek zostaje, bez wskazania usuniętego dokumentu.
        await db.KsefSubmissions.Where(x => x.DocumentId == documentId).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
        db.Documents.Remove(document);
        db.DocumentChanges.Add(Change("Document", documentId, actor, JsonSerializer.Serialize(data, Json), null));
        await db.SaveChangesAsync(ct);
        await Renumber(numbers, renumber, [], actor, ct);
        await transaction.CommitAsync(ct);
    }

    // Wynik: wysłany plik JPK, w którym jest dokument — usunięcie wymaga wtedy zgody użytkownika.
    private async Task<string?> EnsureRemovable(Document document, IReadOnlySet<int>? together, CancellationToken ct)
    {
        var id = document.Id;
        bool Stays(int other) => together?.Contains(other) != true;
        if ((await db.DocumentRelations.AsNoTracking().Where(x => x.RelatedDocumentId == id).Select(x => x.DocumentId).ToArrayAsync(ct)).Any(Stays))
            throw Error(409, "document_referenced", "Na ten dokument wskazuje inny dokument (np. korekta albo faktura końcowa rozliczająca zaliczkę). Najpierw usuń albo zmień tamto powiązanie.");
        // ADR-087 §5: zestawienie odpisów usuwa się z ekranu środków trwałych, razem z odpisami i wpisem księgi.
        if (await db.AssetStatements.AnyAsync(x => x.DocumentId == id, ct)) throw Error(409, "document_in_assets", InAssets);
        // ADR-087 §5: dokument wskazany na karcie środka — najpierw zmiana wskazania.
        if (await db.Assets.AnyAsync(x => x.DocumentId == id || x.ValueItems.Any(i => i.DocumentId == id), ct) || await db.AssetEvents.AnyAsync(x => x.DocumentId == id, ct))
            throw Error(409, "document_in_assets", "Dokument jest wskazany na karcie środka trwałego albo w jego zdarzeniu. Najpierw zmień to wskazanie na karcie.");
        if (await db.AssetWriteOffs.AnyAsync(x => x.DocumentId == id, ct))
            throw Error(409, "document_in_assets", "Dokument jest kosztem odpisu na karcie środka trwałego. Najpierw usuń ten miesiąc z dotychczasowych odpisów karty.");
        if ((await (from x in db.VatRegisterEntryMarginSources.AsNoTracking() join e in db.VatRegisterEntries.AsNoTracking() on x.EntryId equals e.Id where x.DocumentId == id && e.DocumentId != id select e.DocumentId).ToArrayAsync(ct)).Any(Stays))
            throw Error(409, "document_in_vat_register", "Dokument jest wskazany jako źródło wartości nabycia marży w ewidencji VAT. Najpierw usuń to wskazanie.");
        if (await KsefSubmissions.IsLocked(db, id, ct))
            throw Error(409, "document_sending", "Tej faktury nie da się usunąć — jest w KSeF albo jest właśnie wysyłana. Poczekaj na wynik wysyłki.");
        var sale = await Direction(document.DocumentKindId, ct) == DocumentDirection.Sale;
        var file = (await _sent.Find([id], ct)).GetValueOrDefault(id);
        if (!sale || string.IsNullOrWhiteSpace(document.KsefNumber) && file is null || await DocumentOrigin.IsImported(db, id, ct)) return file;
        if (!string.IsNullOrWhiteSpace(document.KsefNumber))
            throw Error(409, "document_in_ksef", "Tej faktury nie da się usunąć — ma numer KSeF i nie pochodzi z importu. Wystaw do niej fakturę korygującą do zera.");
        throw Error(409, "document_in_sent_jpk", $"Tego dokumentu nie da się usunąć — jest w wysłanym pliku {file} i nie pochodzi z importu. Wystaw do niego korektę do zera.");
    }
}
