using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Contractors;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Documents.DocumentStore;

namespace Vatowiec.Core.Infrastructure.Documents;

// Dokument zmieniony albo usunięty przez inną osobę (Current — stan z serwera, null — usunięty).
public sealed class DocumentConflictException(DocumentResponse? current) : Exception("Inna osoba zmieniła albo usunęła dokument.")
{
    public DocumentResponse? Current { get; } = current;
}

// ADR-092 §4.3–4.4: zapis czeka na odpowiedź użytkownika; nic nie zostało zapisane.
public sealed class DocumentConfirmationException(DocumentConfirmation confirmation) : Exception("Zapis wymaga potwierdzenia.")
{
    public DocumentConfirmation Confirmation { get; } = confirmation;
}

// ADR-092 §5: jedyny zapis dokumentu przez użytkownika — cały formularz (Save) i pojedyncze pola z tabeli (Patch). Dokument, ewidencja VAT
// i księga zmieniają się w jednej transakcji. Blokady zawsze w kolejności: DocumentCreate, VatRegister, Kpir (tak samo importy).
public sealed partial class DocumentWriter(CompanyDbContext db, Guid companyId, TimeProvider clock, TaxRuleBook rules, IExchangeRateReader tables, Func<CancellationToken, Task<JpkVatFileService>>? files = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "Document", FieldOperationKind = "DocumentField", ConsentRecord = VatEntryService.ConsentRecord;
    public const int MaxChanges = 500;
    private const string Sending = "Faktura jest w trakcie wysyłania do KSeF, więc jej treści nie można teraz zmienić. Poczekaj na wynik wysyłki.";
    private const string InAssets = "To zestawienie odpisów amortyzacyjnych — zmienia się je i wycofuje na ekranie „Środki trwałe”.";

    private readonly VatEntryService _vat = new(db, clock, files);
    private readonly DocumentLedger _ledger = new(db, clock, rules);
    private readonly DocumentRates _rates = new(db, tables);
    private readonly DocumentDefaults _defaults = new(db, clock);
    private readonly DocumentSeries _series = new(db, clock);
    private readonly SentDocuments _sent = new(db);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Invalid(string key, string message) => new(400, "validation_failed", message, new() { [key] = [message] });
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    private sealed record Before(VatEntryService.DocumentState Vat, DocumentLedger.LedgerState Ledger);

    private async Task<Before> State(int documentId, CancellationToken ct) => new(await _vat.State(documentId, ct), await _ledger.State(documentId, ct));

    private async Task Lock(CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
    }

    // Zapis hurtowy: encje poprzedniego dokumentu (także z wycofanej transakcji) nie mogą trafić do zapisu następnego.
    public void Forget() => db.ChangeTracker.Clear();

    private Task<IdempotentOperation?> Previous(string kind, Guid operationId, VatEntryActor actor, CancellationToken ct) =>
        db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == kind && x.OperationId == operationId, ct);

    private static T Replay<T>(IdempotentOperation previous, string hash) => previous.RequestHash == hash ? JsonSerializer.Deserialize<T>(previous.ResponseJson, Json)!
        : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");

    // Cały dokument z formularza: nowy (klucz operacji) albo zmieniony (wersja). Ewidencja VAT i księga nadążają za zmianą (§4.3); same nie powstają —
    // nowy dokument trafia do nich od razu tylko z wyborem użytkownika (Entry, §11.18).
    public async Task<(DocumentResponse Document, bool Created)> Save(int? documentId, DocumentWriteRequest? value, VatEntryActor actor, CancellationToken ct)
    {
        var errors = DocumentValidation.Validate(value?.Data);
        var create = documentId is null;
        var version = Version(value?.RowVersion);
        if (create ? value?.RowVersion is not null || value?.OperationId is null || value.OperationId == Guid.Empty : version.Length != 8 || value!.OperationId.HasValue)
            errors["RowVersion"] = ["Tworzenie wymaga klucza operacji, edycja bieżącej wersji. Odśwież dokument."];
        if (!create && value?.Entry is not null) errors["Entry"] = ["Od razu do ewidencji trafia tylko nowy dokument. Zapisany wpisz na liście dokumentów albo na zakładce „Rejestr VAT”."];
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
        var data = value!.Data;
        if (!create && value.LineSources is { } sources && data.Lines is { } rows && sources.Length == rows.Length)
            data = data with { Lines = [.. rows.Select((x, i) => x with { SourceId = sources[i] ?? 0 })] };
        var hash = IdentifierChecks.Hash(value.Defaults ? JsonSerializer.Serialize(new { documentId, data, value.Entry, value.Defaults }, Json) : value.Entry is { } chosen ? JsonSerializer.Serialize(new { documentId, data, chosen }, Json) : JsonSerializer.Serialize(new { documentId, data }, Json));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        if (create && await Previous(OperationKind, value.OperationId!.Value, actor, ct) is { } previous) return (Replay<DocumentResponse>(previous, hash), false);
        Document document;
        DocumentData? old = null;
        Before? state = null;
        if (create)
        {
            if (value.Entry is not null) await Lock(ct);
            document = new Document(); db.Documents.Add(document);
        }
        else
        {
            document = await db.Documents.AsTracking().SingleOrDefaultAsync(x => x.Id == documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
            if (!document.RowVersion.SequenceEqual(version)) throw new DocumentConflictException(await Load(db, companyId, document.Id, ct));
            if (await db.AssetStatements.AnyAsync(x => x.DocumentId == documentId, ct)) throw Error(409, "document_in_assets", InAssets);
            await Lock(ct);
            old = (await Load(db, companyId, document.Id, ct))!.Data;
            if (Content(await _rates.WithoutOwn(old, ct)) != Content(await _rates.WithoutOwn(data, ct)) && await KsefSubmissions.IsLocked(db, document.Id, ct)) throw Error(409, "document_sending", Sending);
            state = await State(document.Id, ct);
        }
        var notes = new List<string>();
        // §11.22: numer nadany pod blokadą „DocumentCreate”, więc dwa stanowiska nie dostaną tego samego.
        if (create && value.Defaults) data = await _defaults.Header(data, null, ct);
        if (create && string.IsNullOrWhiteSpace(data.Header.Number) && await _defaults.SeriesNumber(data.Header, null, ct) is { } next) data = data with { Header = data.Header with { Number = next } };
        data = await _rates.Assign(old, data, notes, false, ct);
        SetHeader(document, data.Header);
        if (document.InternalNumber is null && await NextInternalNumber(data.Header, documentId, ct) is { } number) document.InternalNumber = number;
        // Każda zmiana tabel zależnych zmienia wersję nagłówka (ADR-049 pkt 4).
        if (!create) db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.SaveChangesAsync(ct);
        data = await RelatedPartyMarker.Apply(db, data, ct);
        if (create) await AddChildren(db, document.Id, data, ct);
        else await Replace(db, document.Id, data, (record, id, was, now) => Change(record, id, actor, was, now), ct);
        var response = (await Load(db, companyId, document.Id, ct))!;
        var before = old is null ? null : JsonSerializer.Serialize(old, Json);
        var after = JsonSerializer.Serialize(response.Data, Json);
        if (before == after)
        {
            // Bez zmian: nie zmieniamy wersji ani historii.
            await transaction.RollbackAsync(ct); db.ChangeTracker.Clear();
            return ((await Load(db, companyId, document.Id, ct))!, false);
        }
        db.DocumentChanges.Add(Change("Document", document.Id, actor, before, after));
        await db.SaveChangesAsync(ct);
        List<string> messages = [];
        if (state is not null)
        {
            // §11.22: niedokończona sprzedaż uzupełniona w formularzu — jak w wierszu listy.
            var choice = new VatEntryService.DocumentChoice();
            if (value.Defaults && state.Vat.Entries.Count == 0 && !await _defaults.Ready(old!, ct) && await _defaults.Ready(response.Data, ct))
            {
                var tax = await new RevenueEntryService(db, clock, rules).Context(ct);
                if (await _defaults.Register(response.Data, new KpirContext(tax.Categories, tax.VatStatusFor, tax.IncomeTaxFormFor), notes, ct) is { } usual)
                    choice = choice with { SetRegister = true, RegisterId = usual };
            }
            messages = (await Effects(document.Id, state, old!, response.Data, choice, new(value.Defaults && await Completed(old!, response.Data, ct)), [], value.Agreement, value.Renumber, actor, ct)).Messages;
        }
        else if (value.Entry is not null || (await _series.Opened(document.Id, null, response.Data.Header, ct)).Count > 0)
        {
            if (value.Entry is null) await Lock(ct);
            messages = (await Effects(document.Id, await State(document.Id, ct), response.Data, response.Data, new(value.Entry?.VatRegisterId is not null, value.Entry?.VatRegisterId),
                new(Enter: value.Entry is not null), [], value.Agreement, value.Renumber, actor, ct, created: true)).Messages;
        }
        if (create && await _series.Free(document.Id, response.Data.Header, ct) is { Length: > 0 } free) response = response with { FreeNumbers = free };
        if (notes.Count + messages.Count > 0) response = response with { Messages = [.. notes, .. messages] };
        // ADR-055 §11: ta sama faktura w skrzynce KSeF — powiązanie po numerze KSeF, a bez numeru podpowiedź.
        await KsefDocumentLinks.LinkByNumber(db, ct, document.Id);
        await LinkAdvance(document.Id, actor, ct);
        if ((await KsefDocumentLinks.Find(db, ct, document.Id)).Any(x => x is { AddsNumber: true, Problem: null }))
            response = response with { Messages = [.. response.Messages ?? [], "Ta faktura jest w skrzynce KSeF — aby dopisać jej numer, otwórz Faktury z KSeF i wybierz „Powiąż z dokumentami”."] };
        // Na końcu: ponowienie ma zwrócić całą odpowiedź, razem z komunikatami.
        if (create)
        {
            db.IdempotentOperations.Add(new IdempotentOperation(value.OperationId!.Value, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(response, Json), OperationKind));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return (response, create);
    }

    // Pola z tabeli (§4.1): wartość widziana przez użytkownika musi nadal obowiązywać, inne pola dokumentu zostają nietknięte.
    // preview — te same sprawdzenia, skutki i pytania, a na końcu wycofanie transakcji zamiast zapisu.
    public async Task<DocumentFieldsResponse> Patch(int documentId, DocumentFieldsRequest? request, VatEntryActor actor, CancellationToken ct, bool preview = false)
    {
        Check(request);
        var hash = request!.Defaults ? Hash(new { documentId, request.Changes, request.RestoreChangeId, request.RowVersion, request.OnlyEmpty, request.Defaults })
            : Hash(new { documentId, request.Changes, request.RestoreChangeId, request.RowVersion, request.OnlyEmpty });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        if (await Previous(FieldOperationKind, request.OperationId, actor, ct) is { } previous) return Replay<DocumentFieldsResponse>(previous, hash);
        await Lock(ct);
        var loaded = await Load(db, companyId, documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        if (await db.AssetStatements.AnyAsync(x => x.DocumentId == documentId, ct)) throw Error(409, "document_in_assets", InAssets);
        if (request.Changes.Any(x => x.Line is not null) && request.RowVersion != loaded.RowVersion)
            throw Error(409, "document_field_conflict", "Dokument zmienił się od wczytania jego pozycji, więc program nie zapisał tej wartości. Sprawdź pozycje i wpisz ją ponownie.");
        var state = await State(documentId, ct);
        var old = loaded.Data;
        var questions = new List<DocumentQuestion>();
        var data = request.RestoreChangeId is { } changeId ? await Restored(documentId, changeId, old, actor, ct) : old;
        var notes = new List<string>();
        var start = data;
        var rates = await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Rate, ct);
        var sending = await KsefSubmissions.IsLocked(db, documentId, ct);
        data = await Edited(data, request.Changes, request.OnlyEmpty, rates, questions, notes, state.Vat.Entries.Count == 0 && state.Ledger.Empty, sending, ct);
        var tax = request.Defaults ? await new RevenueEntryService(db, clock, rules).Context(ct) : null;
        var context = tax is null ? null : new KpirContext(tax.Categories, tax.VatStatusFor, tax.IncomeTaxFormFor);
        if (tax is not null && !sending) data = await _defaults.Fill(old, data, documentId, request.Changes, context!, tax.DefaultRateFor, rates, ct);
        if (tax is not null && old.Header.DocumentKindId != data.Header.DocumentKindId && request.Changes.Any(x => x.Field == DocumentFields.Kind)) data = await MoveInternalNumber(documentId, old.Header, data, ct);
        // §11.22: podsumowanie VAT i wartość brutto dokumentu idą za pozycjami.
        var lines = request.Changes.Any(x => x.Line is not null && !DocumentRowFields.IsSummary(x.Field) || x.Field is DocumentFields.VatCategory or DocumentFields.FromCatalog);
        if (lines || tax is not null && !request.Changes.Any(x => DocumentRowFields.IsSummary(x.Field))) data = DocumentListAmounts.Follow(start, data, rates, lines ? notes : null);
        data = await _rates.Assign(start, data, notes, request.Changes.Any(x => x.Field == DocumentFields.FillRates), ct);
        var (register, period) = VatEntryService.Shown(state.Vat);
        var choice = await Choice(request.Changes, request.OnlyEmpty, register, period, ct);
        // §11.22: rejestr dopiero z chwilą, w której dokument staje się kompletny; wycofanego przez użytkownika program nie wpisuje ponownie.
        if (context is not null && !choice.SetRegister && !choice.SetPeriod && state.Vat.Entries.Count == 0 && !await _defaults.Ready(old, ct) && await _defaults.Ready(data, ct) &&
            await _defaults.Register(data, context, notes, ct) is { } usual) choice = choice with { SetRegister = true, RegisterId = usual };
        var changed = JsonSerializer.Serialize(data, Json) != JsonSerializer.Serialize(old, Json);
        Guid? change = null;
        if (changed)
        {
            var errors = DocumentValidation.Validate(data);
            if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
            (data, change) = await Store(documentId, old, data, actor, ct);
        }
        if (!changed && !choice.SetRegister && !choice.SetPeriod) return new(await Item(documentId, ct), [.. notes], null);
        var categories = !(old.Lines ?? []).Select(x => x.AccountingCategoryId).SequenceEqual((data.Lines ?? []).Select(x => x.AccountingCategoryId));
        var cleared = (old.Lines ?? []).Count(x => x.AccountingCategoryId is null) < (data.Lines ?? []).Count(x => x.AccountingCategoryId is null);
        var ledger = new DocumentLedger.LedgerChoice(categories || await Completed(old, data, ct) || choice.RegisterId is not null && state.Vat.Entries.Count == 0, cleared,
            choice is { SetRegister: true, RegisterId: null });
        var (messages, renumbered) = await Effects(documentId, state, old, data, choice, ledger, questions, request.Agreement, request.Renumber, actor, ct);
        var (newRegister, newPeriod) = VatEntryService.Shown(await _vat.State(documentId, ct));
        // Miesiąc cofa się razem z rejestrem wycofanym z ewidencji albo osobno, gdy zmienił go użytkownik; resztę przywraca wyliczenie.
        var undo = new List<DocumentFieldChange>();
        if (choice.SetRegister && register != newRegister) undo.Add(new(DocumentFields.VatRegister, register, newRegister));
        if (period != newPeriod && period is not null && (choice.SetPeriod || newRegister is null)) undo.Add(new(DocumentFields.VatPeriod, period, newPeriod));
        // Cofnięcie samego dokumentu powtórzyłoby numer, który dostał następny.
        var response = new DocumentFieldsResponse(await Item(documentId, ct), [.. notes, .. messages], renumbered.Length > 0 || change is null && undo.Count == 0 ? null : new(change, [.. undo]))
        {
            Renumbered = renumbered.Length > 0 ? renumbered : null,
            // Wolny numer podpowiadamy dopiero przy treści: „Nowy” zaczyna od FS, a użytkownik może jeszcze zmienić rodzaj.
            FreeNumbers = request.Defaults && !request.Changes.Any(x => x.Field == DocumentFields.Kind) && await _series.Free(documentId, data.Header, ct) is { Length: > 0 } free ? free : null
        };
        if (preview)
        {
            await transaction.RollbackAsync(ct);
            return response;
        }
        db.IdempotentOperations.Add(new IdempotentOperation(request.OperationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(response, Json), FieldOperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return response;
    }

    // Kategorię księgową wybrano, zanim dokument miał datę, kwoty albo kurs waluty, więc wpis nie mógł powstać (§11.19): powstaje, gdy je uzupełniono.
    private async Task<bool> Completed(DocumentData old, DocumentData data, CancellationToken ct)
    {
        async Task<bool> Open(DocumentData x) => x.VatSummaries is not { Length: > 0 } || (x.Header.IssueDate ?? x.Header.SaleDate ?? x.Header.ReceivedDate) is null || await _rates.LacksIncome(x, ct);
        return await Open(old) && !await Open(data);
    }

    private static void Check(DocumentFieldsRequest? request)
    {
        if (request is null || request.OperationId == Guid.Empty) throw Invalid("OperationId", "Brak klucza operacji.");
        if (request.Changes is null || request.Changes.Length > MaxChanges || request.Changes.Length == 0 && request.RestoreChangeId is null)
            throw Invalid("Changes", $"Podaj od 1 do {MaxChanges} zmian.");
        if (request.OnlyEmpty && request.Changes.Any(x => x is null || x.Line is not null || string.IsNullOrWhiteSpace(x.Value) || x.Field is not (DocumentFields.VatCategory or DocumentFields.AccountingCategory or DocumentFields.VatRegister or DocumentFields.Description)))
            throw Invalid("Changes", "Tylko puste pola uzupełnia się kategorią VAT, kategorią księgową, rejestrem VAT albo opisem.");
        foreach (var change in request.Changes)
            if (change?.Field is null || DocumentFields.Commands.Contains(change.Field) && (change.Line is not null || !string.IsNullOrWhiteSpace(change.Value))
                || !DocumentFields.Commands.Contains(change.Field) && (DocumentRowFields.Is(change.Field) ? change.Line is null
                : !DocumentFields.All.Contains(change.Field) || change.Line is not null && !DocumentFields.Lines.Contains(change.Field)))
                throw Invalid("Changes", "Tego pola nie zmienia się w tabeli.");
        if (request.Changes.GroupBy(x => (x.Field, x.Line)).Any(x => x.Count() > 1)) throw Invalid("Changes", "To samo pole podano dwa razy.");
    }

    private async Task<DocumentData> Edited(DocumentData data, DocumentFieldChange[] changes, bool onlyEmpty, Dictionary<int, decimal?> rates, List<DocumentQuestion> questions, List<string> notes, bool free, bool sending, CancellationToken ct)
    {
        var fields = changes.Where(x => !DocumentFields.Register.Contains(x.Field)).ToList();
        if (fields.Count == 0) return data;
        var direction = await Direction(data.Header.DocumentKindId, ct);
        var code = direction switch { DocumentDirection.Sale => "Buyer", DocumentDirection.Purchase => "Seller", _ => null };
        var role = code is null ? null : await db.DocumentPartyRoles.AsNoTracking().Where(x => x.Code == code).Select(x => (int?)x.Id).FirstOrDefaultAsync(ct);
        var ksef = data.Header.KsefNumber is { Length: > 0 } || sending;
        var fill = await Filler(data, fields, direction, ksef, rates, notes, ct);
        foreach (var change in fields)
        {
            if (ksef && (DocumentFields.Content.Contains(change.Field) || DocumentRowFields.Is(change.Field) && change.Field != DocumentFields.Product))
                throw sending ? Error(409, "document_sending", Sending) : Error(409, "document_in_ksef", "Faktura ma numer KSeF — jej treść jest w KSeF i nie zmienia się jej w VATowcu. Błąd wystawcy poprawia korekta.");
            try
            {
                var value = Blank(change.Value);
                if (change.Field == DocumentFields.FromCatalog) { data = Enumerable.Range(1, (data.Lines ?? []).Length).Aggregate(data, fill); continue; }
                if (change.Field == DocumentFields.FillRates) continue;
                if (onlyEmpty) { data = DocumentFieldEdits.Fill(data, change.Field, value, rates); continue; }
                var rate = DocumentFields.Rates.Contains(change.Field);
                var current = rate ? await _rates.Current(data, change.Field, ct) : DocumentFieldEdits.Current(data, change.Field, change.Line, role);
                if (Blank(current) == value) continue;
                if (Blank(current) != Blank(change.Seen)) throw Changed(await Display(change.Field, current, data.Header.IssueDate, ct));
                if (change.Line is null && value is not null && DocumentFields.Lines.Contains(change.Field) && current?.Contains(',') == true)
                    questions.Add(new("mixed_values", $"Pozycje dokumentu mają różne kategorie {(change.Field == DocumentFields.VatCategory ? "VAT" : "księgowe")} ({current.Split(',').Length}). Zastąpić wszystkie jedną?"));
                data = rate ? await _rates.Set(data, change.Field, value, ct)
                    : DocumentFields.Amounts.Contains(change.Field) ? DocumentListAmounts.Set(data, change.Field, value, rates)
                    : DocumentFieldEdits.Apply(data, change.Field, value, change.Line, role, rates);
                if (value is not null && Entered(data, change) is { } line && DocumentListAmounts.PriceNote(line) is { } note) notes.Add(note);
                if (change.Field == DocumentFields.Product && value is not null) data = fill(data, change.Line!.Value);
            }
            catch (DocumentFieldException error)
            {
                throw error.Code == "validation_failed" ? Invalid(change.Field, error.Message) : Error(409, error.Code, error.Message);
            }
        }
        if (!fields.Any(x => x.Field == DocumentFields.Kind) || await Direction(data.Header.DocumentKindId, ct) is var turned && turned == direction) return data;
        // Dokument z ewidencji albo księgi zostaje po swojej stronie.
        if (!free) throw Error(409, "document_field_form", "Ten rodzaj zmienia kierunek dokumentu (sprzedaż, zakup), a dokument jest już w ewidencji VAT albo w księdze — najpierw go z nich wycofaj.");
        var roles = await db.DocumentPartyRoles.AsNoTracking().Where(x => x.Code == "Seller" || x.Code == "Buyer").ToDictionaryAsync(x => x.Code, x => x.Id, ct);
        try { return DocumentFieldEdits.Turn(data, turned, roles.GetValueOrDefault("Seller"), roles.GetValueOrDefault("Buyer")); }
        catch (DocumentFieldException error) { throw Error(409, error.Code, error.Message); }
    }

    // Pozycja, której wartość netto albo brutto właśnie wpisano.
    private static DocumentLineData? Entered(DocumentData data, DocumentFieldChange change) => change.Field switch
    {
        DocumentFields.NetTotal or DocumentFields.TotalAmount => data.Lines is [var one] ? one : null,
        DocumentRowFields.LinePrefix + "NetAmount" or DocumentRowFields.LinePrefix + "GrossAmount" => data.Lines![change.Line!.Value - 1],
        _ => null
    };

    // §4.7 B: puste pola pozycji z kartoteki towarów i usług. Kategorii VAT nie dostaje pozycja dokumentu, który ma ją w samym podsumowaniu
    // (jest wypełniony), ani taka, której kwot program nie umie przenieść w podsumowaniu — wtedy zostaje wyjaśnienie.
    private async Task<Func<DocumentData, int, DocumentData>> Filler(DocumentData original, List<DocumentFieldChange> changes, string direction, bool ksef, Dictionary<int, decimal?> rates, List<string> notes, CancellationToken ct)
    {
        List<int> wanted = [];
        foreach (var change in changes.Where(x => x.Field == DocumentFields.Product && Blank(x.Value) is not null))
            wanted.Add(int.TryParse(change.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw Invalid(change.Field, "Wybierz towar z listy."));
        if (changes.Any(x => x.Field == DocumentFields.FromCatalog)) wanted.AddRange((original.Lines ?? []).Select(x => x.ProductId).OfType<int>());
        var products = await ProductCatalog.Load(db, [.. wanted.Distinct()], ct);
        if (wanted.Any(x => !products.ContainsKey(x))) throw Invalid(DocumentFields.Product, "Nie ma takiego towaru w kartotece.");
        var rateOpen = original.VatSummaries is not { Length: > 0 };
        var onlySummary = !rateOpen && (original.Lines ?? []).All(x => x.VatCategoryId is null);
        return (data, place) =>
        {
            if (data.Lines![place - 1].ProductId is not { } id || !products.TryGetValue(id, out var product)) return data;
            var before = data.Lines[place - 1];
            var filled = ProductFill.Line(before, product, direction, ksef, rateOpen);
            // Stawka z kartoteki dolicza podatek do wartości, którą pozycja już ma.
            if (!ksef && before.VatRateId is null && before.VatAmount is null && filled.VatRateId is { } rate) filled = DocumentListAmounts.Line(filled, "VatRate", rate.ToString(CultureInfo.InvariantCulture), rates);
            data = data with { Lines = [.. data.Lines.Select((x, i) => i == place - 1 ? filled : x)] };
            if (onlySummary || product.VatCategoryId is not { } category || data.Lines[place - 1].VatCategoryId is not null) return data;
            // Pozycja bez kwot (dopiero dopisana) nie ma czego przenosić w podsumowaniu VAT.
            if (data.Lines[place - 1] is { NetAmount: null, VatAmount: null, GrossAmount: null })
                return data with { Lines = [.. data.Lines.Select((x, i) => i == place - 1 ? x with { VatCategoryId = category } : x)] };
            try { return DocumentFieldEdits.Apply(data, DocumentFields.VatCategory, category.ToString(CultureInfo.InvariantCulture), place, null, rates); }
            catch (DocumentFieldException error) when (error.Code == "vat_summary_split")
            {
                notes.Add($"{ProductFill.NotePrefix}{place}: kategorii VAT z kartoteki nie wpisano. {error.Message}");
                return data;
            }
        };
    }

    private async Task<string> Direction(int kindId, CancellationToken ct) =>
        await db.DocumentKinds.AsNoTracking().Where(x => x.Id == kindId).Select(x => x.Direction).SingleOrDefaultAsync(ct) ?? throw Invalid(DocumentFields.Kind, "Nie ma takiego rodzaju dokumentu.");

    private static VatEntryException Changed(string? current) => Error(409, "document_field_conflict",
        $"Inna osoba zmieniła to pole (teraz: {current ?? "puste"}). Odśwież listę i wpisz wartość ponownie, jeśli nadal jest potrzebna.");

    // Obecna wartość do komunikatu konfliktu — nazwa zamiast identyfikatora.
    private async Task<string?> Display(string field, string? value, DateOnly? issued, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Contains(',') && (DocumentFields.Lines.Contains(field) || DocumentFields.Register.Contains(field))) return $"różne ({value.Split(',').Length})";
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return value;
        return field switch
        {
            DocumentFields.VatPeriod => ClosedPeriodAreas.Month(id),
            DocumentFields.Counterparty => (await PartyViews(db, [id], issued, ct)).FirstOrDefault()?.Name ?? value,
            DocumentFields.Kind => await db.DocumentKinds.Where(x => x.Id == id).Select(x => x.Symbol).FirstOrDefaultAsync(ct) ?? value,
            DocumentFields.VatRate => await db.VatRates.Where(x => x.Id == id).Select(x => x.Name ?? EF.Functions.Collate(x.Code, "DATABASE_DEFAULT")).FirstOrDefaultAsync(ct) ?? value,
            DocumentFields.NetTotal or DocumentFields.VatTotal or DocumentFields.TotalAmount or DocumentFields.RateVat or DocumentFields.RateIncome => value,
            DocumentFields.VatCategory => await db.VatCategories.Where(x => x.Id == id).Select(x => x.Name ?? EF.Functions.Collate(x.Code, "DATABASE_DEFAULT")).FirstOrDefaultAsync(ct) ?? value,
            DocumentFields.AccountingCategory => await db.AccountingCategories.Where(x => x.Id == id).Select(x => x.Name ?? EF.Functions.Collate(x.Code, "DATABASE_DEFAULT")).FirstOrDefaultAsync(ct) ?? value,
            DocumentFields.VatRegister => await db.VatRegisters.Where(x => x.Id == id).Select(x => x.Name ?? EF.Functions.Collate(x.Code, "DATABASE_DEFAULT")).FirstOrDefaultAsync(ct) ?? value,
            _ => value
        };
    }

    // Wybór w komórkach „Rejestr VAT” i „Miesiąc VAT”: ta sama wartość co obecna niczego nie zmienia, inna niż widziana — konflikt.
    private async Task<VatEntryService.DocumentChoice> Choice(DocumentFieldChange[] changes, bool onlyEmpty, string? register, string? period, CancellationToken ct)
    {
        var choice = new VatEntryService.DocumentChoice();
        foreach (var change in changes.Where(x => DocumentFields.Register.Contains(x.Field)))
        {
            var (value, current) = (Blank(change.Value), change.Field == DocumentFields.VatRegister ? register : period);
            if (value == current || onlyEmpty && current is not null) continue;
            if (current != Blank(change.Seen)) throw Changed(await Display(change.Field, current, null, ct));
            int? number;
            try { number = DocumentFieldEdits.Id(value); }
            catch (DocumentFieldException error) { throw Invalid(change.Field, error.Message); }
            choice = change.Field == DocumentFields.VatRegister ? choice with { SetRegister = true, RegisterId = number }
                : number is null ? throw Invalid(change.Field, "Aby wycofać dokument z ewidencji, wybierz w rejestrze VAT „poza ewidencją”.")
                : choice with { SetPeriod = true, Period = number };
        }
        return choice;
    }

    // „Cofnij” (§4.6): treść sprzed wskazanej zmiany — tylko własnej i tylko wtedy, gdy nikt później dokumentu nie zmienił.
    private async Task<DocumentData> Restored(int documentId, Guid changeId, DocumentData current, VatEntryActor actor, CancellationToken ct)
    {
        var change = await db.DocumentChanges.AsNoTracking().SingleOrDefaultAsync(x => x.Id == changeId && x.RecordType == "Document" && x.RecordId == documentId &&
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer, ct);
        if (change is not { BeforeJson: { } before, AfterJson: { } after }) throw Error(409, "document_undo_unavailable", "Tej zmiany nie da się cofnąć.");
        if (JsonSerializer.Serialize(current, Json) != after)
            throw Error(409, "document_undo_conflict", "Dokument zmienił się po tej zmianie, więc program jej nie cofa. Popraw wartość ręcznie.");
        var restored = JsonSerializer.Deserialize<DocumentData>(before, Json)!;
        if ((current.Header.KsefNumber is { Length: > 0 } || await KsefSubmissions.IsLocked(db, documentId, ct)) && Content(await _rates.WithoutOwn(current, ct)) != Content(await _rates.WithoutOwn(restored, ct)))
            throw Error(409, "document_in_ksef", "Faktura jest w KSeF albo jest właśnie wysyłana — cofnąć można tylko zmianę kategorii, powiązania z towarem, kursu, opisu i uwag.");
        // Cofnięcie zmiany pola: te same pozycje w tej samej kolejności, więc ich pola własne zostają. Cofnięcie dodania albo usunięcia pozycji
        // dopasowuje je OwnLineValues po numerze i nazwie.
        return current.Lines is { } now && restored.Lines is { } then && now.Length == then.Length
            ? restored with { Lines = [.. then.Select((x, i) => x with { SourceId = now[i].SourceId })] } : restored;
    }

    // Treść faktury bez klasyfikacji w VATowcu; stopka jako suma, bo zmiana kategorii przenosi kwoty między grupami.
    private static string Content(DocumentData data) => JsonSerializer.Serialize(new
    {
        Data = data with
        {
            Header = data.Header with { Description = null, Notes = null, Attention = null, InternalNumber = null },
            Lines = data.Lines is null ? null : [.. data.Lines.Select(x => x with { VatCategoryId = null, AccountingCategoryId = null, ProductId = null })],
            VatSummaries = null
        },
        Net = (data.VatSummaries ?? []).Sum(x => x.NetAmount ?? 0),
        Vat = (data.VatSummaries ?? []).Sum(x => x.VatAmount ?? 0)
    }, Json);

    private async Task<(DocumentData Data, Guid? Change)> Store(int documentId, DocumentData old, DocumentData data, VatEntryActor actor, CancellationToken ct)
    {
        data = await RelatedPartyMarker.Apply(db, data, ct);
        var document = await db.Documents.AsTracking().SingleAsync(x => x.Id == documentId, ct);
        SetHeader(document, data.Header);
        db.Entry(document).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.SaveChangesAsync(ct);
        // Zmiana samego nagłówka nie zastępuje tabel zależnych — pozycje zachowują identyfikatory.
        if (JsonSerializer.Serialize(old with { Header = data.Header }, Json) != JsonSerializer.Serialize(data, Json))
        {
            await Replace(db, documentId, data, (record, id, was, now) => Change(record, id, actor, was, now), ct);
        }
        var saved = (await Load(db, companyId, documentId, ct))!.Data;
        var change = Change("Document", documentId, actor, JsonSerializer.Serialize(old, Json), JsonSerializer.Serialize(saved, Json));
        db.DocumentChanges.Add(change);
        await db.SaveChangesAsync(ct);
        await LinkAdvance(documentId, actor, ct);
        return (saved, change.Id);
    }

    // ADR-049 §7.4: faktury końcowe, które wskazują ten dokument jako zaliczkę, a dotąd nie miały go w bazie.
    private Task LinkAdvance(int documentId, VatEntryActor actor, CancellationToken ct) =>
        AdvanceLinks.Waiting(db, documentId, (record, id, before, after) => Change(record, id, actor, before, after), ct);

    // Skutki w ewidencji VAT i w księdze, a potem pytania. Bez zgody na dokładnie te skutki transakcja jest cofana.
    private async Task<(List<string> Messages, int[] Renumbered)> Effects(int documentId, Before before, DocumentData old, DocumentData data, VatEntryService.DocumentChoice vat,
        DocumentLedger.LedgerChoice ledger, List<DocumentQuestion> questions, string? agreement, string[]? renumber, VatEntryActor actor, CancellationToken ct, bool created = false)
    {
        await FollowKsef(documentId, data.Header.KsefNumber, questions, ct);
        var outcome = await _vat.Follow(documentId, before.Vat, vat, actor, ct);
        questions.AddRange(outcome.Questions);
        await _ledger.Follow(documentId, before.Ledger, ledger, outcome.Messages, questions, actor, ct);
        var months = outcome.SentCheck;
        // Numer, numer KSeF i kontrahenta plik JPK bierze z dokumentu — ich zmiana dotyczy miesiąca także bez zmiany wierszy.
        static string Identity(DocumentData x) => JsonSerializer.Serialize(new { x.Header.Number, x.Header.KsefNumber, x.Parties }, Json);
        if (Identity(old) != Identity(data)) months.UnionWith(VatEntryService.Exported(before.Vat));
        var sent = await _vat.CorrectionMonths(months, [.. new[] { old.Header, data.Header }.Select(x => Blank(x.Number) ?? Blank(x.InternalNumber))], ct);
        questions.AddRange(sent.Select(VatEntryService.SentQuestion));
        var numbers = await NumberQuestions(documentId, created ? null : old.Header, data.Header, ct);
        questions.AddRange(numbers);
        if (questions.Count == 0) return (outcome.Messages, []);
        // Nowy dokument po każdym pytaniu powstaje od nowa z innym identyfikatorem — zgoda dotyczy jego treści i skutków.
        var token = Hash(new { documentId = created ? 0 : documentId, data, questions, sent, Vat = await _vat.Snapshot(documentId, ct), Ledger = await _ledger.Snapshot(documentId, ct) });
        if (agreement != token) throw new DocumentConfirmationException(new(token, [.. questions]));
        db.DocumentChanges.Add(Change(ConsentRecord, documentId, actor, null, JsonSerializer.Serialize(new { Questions = questions, SentMonths = sent, Renumber = renumber }, Json)));
        await db.SaveChangesAsync(ct);
        return (outcome.Messages, await Renumber(numbers, renumber, outcome.Messages, actor, ct));
    }

    // ADR-055 §11: dokument powiązany ze skrzynką ma numer KSeF swojej faktury. Inny numer rozwiązuje powiązanie — po pytaniu, nigdy po cichu.
    private async Task FollowKsef(int documentId, string? number, List<DocumentQuestion> questions, CancellationToken ct)
    {
        var linked = await db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => new { x.Id, x.KsefNumber }).FirstOrDefaultAsync(ct);
        if (linked is null || linked.KsefNumber == Blank(number)) return;
        questions.Add(new("ksef_link", $"Dokument jest powiązany z fakturą z KSeF o numerze {linked.KsefNumber}. Z innym numerem KSeF albo bez niego powiązanie zniknie, " +
            "a faktura wróci do niedodanych. Zmienić?"));
        await db.KsefInvoices.Where(x => x.Id == linked.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
    }

    // ADR-055 §11: zatwierdzona propozycja — dokument dostaje numer KSeF i powiązanie ze swoją fakturą w skrzynce; jego treść zostaje.
    // Warunki sprawdzane są ponownie pod blokadą, a skutki (np. miesiąc z wysłanym JPK) pytają jak przy każdej zmianie numeru.
    public async Task AssignKsef(int documentId, int invoiceId, string? agreement, VatEntryActor actor, CancellationToken ct, bool preview = false)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        await Lock(ct);
        var match = (await KsefDocumentLinks.Find(db, ct, documentId)).SingleOrDefault(x => x.InvoiceId == invoiceId && x.Problem is null) ??
            throw Error(409, "ksef_link_stale", "Dokument albo faktura zmieniły się od podglądu — odśwież listę i sprawdź je ponownie.");
        if (match.AddsNumber)
        {
            var old = (await Load(db, companyId, documentId, ct))!.Data;
            var state = await State(documentId, ct);
            var (data, _) = await Store(documentId, old, old with
            {
                Header = old.Header with
                {
                    KsefNumber = match.KsefNumber,
                    KsefAssignedAt = match.AcquiredAt ?? old.Header.KsefAssignedAt,
                    AuthorContractorId = old.Header.AuthorContractorId ?? match.AuthorId
                }
            }, actor, ct);
            await Effects(documentId, state, old, data, new(), new(), [], agreement, null, actor, ct);
        }
        await KsefDocumentLinks.Set(db, invoiceId, documentId, ct);
        if (preview) await transaction.RollbackAsync(ct);
        else await transaction.CommitAsync(ct);
    }

    private DocumentChange Change(string record, int id, VatEntryActor actor, string? before, string? after) =>
        new(record, id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, after);

    private async Task<DocumentListItem> Item(int documentId, CancellationToken ct) => (await DocumentTableQuery.Item(db, documentId, ct))!;

    private static byte[] Version(string? base64)
    {
        try { return Convert.FromBase64String(base64 ?? ""); }
        catch (FormatException) { return []; }
    }

    private static void SetHeader(Document document, DocumentHeaderData h)
    {
        document.DocumentKindId = h.DocumentKindId; document.KsefNumber = Blank(h.KsefNumber); document.CurrencyCode = Blank(h.CurrencyCode);
        document.AuthorContractorId = h.AuthorContractorId; document.IssueDate = h.IssueDate; document.IssuePlace = Blank(h.IssuePlace);
        document.Number = Blank(h.Number); document.SaleDate = h.SaleDate; document.PeriodFrom = h.PeriodFrom; document.PeriodTo = h.PeriodTo;
        document.TotalAmount = h.TotalAmount; document.KsefAssignedAt = h.KsefAssignedAt; document.ReceivedDate = h.ReceivedDate;
        document.Notes = Blank(h.Notes); document.Description = Blank(h.Description); document.InternalNumber = Blank(h.InternalNumber);
        document.Attention = Blank(h.Attention);
    }

    // §11.23: nowy wiersz zmienił rodzaj — numer ewidencyjny nadaje seria nowego rodzaju, a ostatni numer dawnej wraca do niej, żeby nie zostawiać luki.
    private async Task<DocumentData> MoveInternalNumber(int documentId, DocumentHeaderData old, DocumentData data, CancellationToken ct)
    {
        if (data.Header.InternalNumber is { } given)
        {
            if (await SeriesOf(old, ct) is not { } from) return data;
            await CompanyWriteLock.Acquire(db, "DocumentNumbering:" + from.Series.Id, ct);
            var counter = await db.NumberingCounters.SingleOrDefaultAsync(x => x.NumberingSeriesId == from.Series.Id && x.PeriodKey == from.Period, ct);
            if (counter is not { LastNumber: > 0 } || DocumentNumbering.Format(from.Series.Pattern, counter.LastNumber, from.Date, from.Symbol) != given) return data;
            counter.LastNumber--;
        }
        return data with { Header = data.Header with { InternalNumber = await NextInternalNumber(data.Header, documentId, ct) } };
    }

    private sealed record InternalSeries(NumberingSeries Series, DateOnly Date, int Period, string Symbol);
    private async Task<InternalSeries?> SeriesOf(DocumentHeaderData document, CancellationToken ct)
    {
        var kind = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == document.DocumentKindId)
            .Select(x => new { x.Symbol, x.NumberingSeriesId }).SingleOrDefaultAsync(ct);
        if (kind?.NumberingSeriesId is not { } seriesId) return null;
        var series = await db.NumberingSeries.AsNoTracking().SingleAsync(x => x.Id == seriesId, ct);
        if (!series.IsActive) return null;
        var date = DocumentNumbering.DateOf(series.DateSource, document.IssueDate, document.ReceivedDate, document.SaleDate) ?? PolishTime.Today(clock);
        return new(series, date, DocumentNumbering.PeriodKey(series.ResetPeriod, date), kind.Symbol);
    }

    private async Task<string?> NextInternalNumber(DocumentHeaderData document, int? documentId, CancellationToken ct)
    {
        if (await SeriesOf(document, ct) is not { } own) return null;
        var (series, date, period, symbol) = own;
        var seriesId = series.Id;
        // Licznik serii zwiększany w transakcji zapisu dokumentu; blokada chroni przed
        // nadaniem tego samego numeru na dwóch stanowiskach (DOC-005).
        await CompanyWriteLock.Acquire(db, "DocumentNumbering:" + seriesId, ct);
        var counter = await db.NumberingCounters.SingleOrDefaultAsync(x => x.NumberingSeriesId == seriesId && x.PeriodKey == period, ct);
        if (counter is null) { counter = new NumberingCounter { NumberingSeriesId = seriesId, PeriodKey = period }; db.NumberingCounters.Add(counter); }
        // §11.24: seria z kontrolą ciągłości nadaje numer po najwyższym użytym, więc usunięcie ostatniego dokumentu nie zostawia luki.
        if (await _series.Last(series, period, documentId, ct) is { } last) counter.LastNumber = last;
        // Numer wpisany wcześniej ręcznie albo przywrócony cofnięciem zmiany nie powtarza się.
        string number;
        do number = DocumentNumbering.Format(series.Pattern, ++counter.LastNumber, date, symbol);
        while (DocumentNumbering.PatternProblem(series.Pattern) is null && await db.Documents.AsNoTracking().AnyAsync(x => x.InternalNumber == number && x.Id != documentId, ct));
        return number;
    }
}
