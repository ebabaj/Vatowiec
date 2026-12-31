using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.29 (właściciel 2026-12-31): usunięcie wszystkich zaznaczonych dokumentów razem z ich wpisami w ewidencjach. Najpierw sprawdzenie
// bez zapisu, potem jedno pytanie o całość; dokument, którego usunąć się nie da, zostaje zaznaczony, z powodem.
public sealed partial class DocumentsViewModel
{
    private sealed record Removable(DocumentListItem Row, DocumentConfirmation Asked);
    private sealed record Kept(DocumentListItem Row, string Why);
    private const int ShownKept = 6;

    private Task RemoveMarked() => run(async () =>
    {
        if (!CanRemove) return;
        if (cells?.HasSaving == true) { report("Trwa zapis komórki — usuń dokumenty za chwilę."); return; }
        var rows = marked.OfType<DocumentListItem>().ToArray();
        int[] together = [.. rows.Select(x => x.Id)];
        List<Removable> ready = [];
        List<Kept> kept = [];
        var done = 0;
        foreach (var part in rows.Chunk(DocumentBatchRequest.MaxItems))
        {
            report($"Sprawdzanie przed usunięciem: {done} z {rows.Length}…");
            var results = (await api.RemoveDocuments(companyId, new([.. part.Select(x => new DocumentRemovalItem(x.Id, x.RowVersion))], true, together))).ToDictionary(x => x.DocumentId);
            foreach (var row in part)
                if (results.GetValueOrDefault(row.Id) is { Questions: { } asked }) ready.Add(new(row, asked));
                else kept.Add(new(row, results.GetValueOrDefault(row.Id)?.Message ?? "Brak odpowiedzi o tym dokumencie."));
            done += part.Length;
        }
        if (ready.Count == 0) { report("Nie usunięto żadnego dokumentu. " + string.Join(" ", Reasons(kept).Take(2))); return; }
        if (Confirm is null || !await Confirm(RemovalText(ready, kept))) { report("Nie usunięto dokumentów — nic się nie zmieniło."); return; }

        var removed = 0;
        var left = ready;
        try
        {
            // Dokument wskazany przez inny zaznaczony (np. przez korektę) da się usunąć dopiero po tamtym — wraca w następnym przebiegu.
            for (var before = -1; left.Count > 0 && removed > before;)
            {
                before = removed;
                List<Removable> again = [];
                foreach (var part in left.Chunk(DocumentBatchRequest.MaxItems))
                {
                    report($"Usuwanie: {removed} z {ready.Count}…");
                    var results = (await api.RemoveDocuments(companyId, new([.. part.Select(x => new DocumentRemovalItem(x.Row.Id, x.Row.RowVersion, x.Asked.Token))]))).ToDictionary(x => x.DocumentId);
                    foreach (var item in part)
                        switch (results.GetValueOrDefault(item.Row.Id))
                        {
                            case { Removed: true }: removed++; kept.RemoveAll(x => x.Row.Id == item.Row.Id); break;
                            case { Code: "document_referenced" or "document_in_vat_register", Message: { } message }:
                                again.Add(item);
                                kept.RemoveAll(x => x.Row.Id == item.Row.Id); kept.Add(new(item.Row, message));
                                break;
                            case { Questions: not null }: kept.Add(new(item.Row, "Dokument albo jego wpisy zmieniły się od sprawdzenia. Usuń ponownie.")); break;
                            case var refused: kept.Add(new(item.Row, refused?.Message ?? "Brak odpowiedzi o tym dokumencie.")); break;
                        }
                }
                left = again;
            }
        }
        catch (Exception error) when (CellWriteQueue.IsUnknownOutcome(error) || error is ApiException { StatusCode: >= 500 })
        {
            report($"Przerwano: usunięto na pewno {removed} z {ready.Count}, o reszcie serwer nie odpowiedział. Naciśnij „Odśwież” i usuń te, które zostały na liście.");
            return;
        }
        // Zaznaczone zostają tylko te, których nie usunięto.
        await ReadRows(0);
        report($"Usunięto: {DocumentBatchViewModel.Documents(removed)}. Historia zmian została zachowana." +
            (kept.Count > 0 ? $" Nie usunięto: {kept.Count}. {string.Join(" ", Reasons(kept).Take(2))}" : ""));
    });

    // Ten sam powód przy wielu dokumentach — raz, z ich numerami.
    private static string[] Reasons(List<Kept> kept) => [.. kept.GroupBy(x => x.Why).OrderByDescending(x => x.Count()).Select(x =>
        $"{string.Join(", ", x.Take(ShownKept).Select(r => r.Row.Number is { Length: > 0 } number ? number : $"nr {r.Row.Id}"))}{(x.Count() > ShownKept ? $" i {x.Count() - ShownKept} innych" : "")}: {x.Key}")];

    private static string RemovalText(List<Removable> ready, List<Kept> kept)
    {
        var questions = ready.SelectMany(x => x.Asked.Questions).ToArray();
        List<string> text = [$"Usunąć {DocumentBatchViewModel.Documents(ready.Count)}?"];
        if (questions.Count(x => x.InRegisters) is > 0 and var entries)
            text.Add($"Razem z dokumentami program usunie ich wpisy w rejestrze VAT, księdze albo ewidencji przychodów (dotyczy: {DocumentBatchViewModel.Documents(entries)}).");
        text.AddRange(questions.Where(x => x.Code == DocumentQuestion.Sent).GroupBy(x => x.Message).Take(4).Select(x => $"{x.Key} (dotyczy: {DocumentBatchViewModel.Documents(x.Count())})"));
        if (questions.Any(x => x.Code == DocumentQuestion.NumberGap))
            text.Add("W numeracji zostaną luki. Program zaproponuje wolne numery przy następnych dokumentach. Żeby zamiast tego przenumerować następne, usuwaj te dokumenty pojedynczo.");
        if (questions.Count(x => x.Code == DocumentQuestion.Imported) is > 0 and var issued)
            text.Add($"Wśród nich są faktury sprzedaży z numerem KSeF ({issued}). Znikną tylko z VATowca — w KSeF zostają, a do dokumentów można je pobrać ponownie.");
        if (ready.Any(x => x.Row.KsefNumber is { Length: > 0 })) text.Add("Faktury pobrane z KSeF zostaną w „Fakturach z KSeF” i można je dodać ponownie.");
        if (kept.Count > 0) text.Add($"Nie da się usunąć: {kept.Count}." + Environment.NewLine + string.Join(Environment.NewLine, Reasons(kept).Take(5)));
        return string.Join(Environment.NewLine + Environment.NewLine, text);
    }
}
