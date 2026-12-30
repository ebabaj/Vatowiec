using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.25: czy wpis słownika dokumentów (także towar i grupę) można usunąć. Miejsca użycia wynikają z kluczy obcych modelu bazy
// firmy — nowa tabela wskazująca słownik wstrzymuje usuwanie sama, a opis miejsca dopisz w Places.
public static class DictionaryUsage
{
    // Wpisy tych słowników mają znaczenie dla programu (kody FA i JPK, role stron, kursy). Usunąć można tylko te, które założył użytkownik.
    private static readonly HashSet<string> OwnedByProgram = new(StringComparer.Ordinal)
    {
        "DocumentKinds", "DocumentPartyRoles", "DocumentRelationKinds", "DocumentDescriptionKinds", "ExchangeRateKinds",
        "VatRates", "VatCategories", "VatFaMappings", "VatRegisters", "GtuCodes", "ProcedureCodes"
    };
    // Rodzaje dokumentów z danych startowych, których program nigdzie nie szuka.
    private static readonly string[] FreeKinds = ["WB", "LP", "POL", "PK", "ZS", "ZZ"];

    private static readonly Dictionary<Type, string> Places = new()
    {
        [typeof(Document)] = "dokumenty",
        [typeof(DocumentLine)] = "pozycje dokumentów",
        [typeof(DocumentVatSummary)] = "podsumowania VAT dokumentów",
        [typeof(DocumentParty)] = "strony dokumentów",
        [typeof(DocumentRelation)] = "powiązania dokumentów",
        [typeof(DocumentDescription)] = "opisy dokumentów",
        [typeof(DocumentExchangeRate)] = "kursy dokumentów",
        [typeof(DocumentKind)] = "rodzaje dokumentów",
        [typeof(NumberingCounter)] = "nadane numery ewidencyjne",
        [typeof(Product)] = "towary i usługi",
        [typeof(ProductGroup)] = "grupy towarów",
        [typeof(VatFaMapping)] = "mapa pól FA i JPK",
        [typeof(VatRegisterEntry)] = "ewidencja VAT",
        [typeof(VatRegisterEntryBase)] = "ewidencja VAT (podstawy)",
        [typeof(VatRegisterEntryLine)] = "ewidencja VAT (pozycje)",
        [typeof(CompanyProfile)] = "ustawienia firmy",
        [typeof(LegacyMapping)] = "odpowiedniki w imporcie ze starego programu"
    };

    /// <summary>Wpis dany przez program: nikt go nie założył, więc nie ma go w historii jako utworzonego.</summary>
    public static async Task<bool> IsProgramEntry(CompanyDbContext db, string dictionary, int id, string? symbol, CancellationToken ct)
    {
        if (!OwnedByProgram.Contains(dictionary) || dictionary == "DocumentKinds" && FreeKinds.Contains(symbol)) return false;
        // Rodzaj dokumentu założony przy imporcie ze starego programu ma w historii nazwę w liczbie pojedynczej.
        string[] types = dictionary == "DocumentKinds" ? [dictionary, "DocumentKind"] : [dictionary];
        return !await db.DocumentChanges.AsNoTracking().AnyAsync(x => types.Contains(x.RecordType) && x.RecordId == id && x.BeforeJson == null, ct);
    }

    /// <summary>Gdzie wpis jest używany, np. „rodzaje dokumentów: FS, FKS”, „dokumenty (12)”; pusto — nigdzie.</summary>
    public static async Task<string[]> Of(CompanyDbContext db, Type entry, int id, CancellationToken ct)
    {
        var found = new List<string>();
        // Pola własne (ADR-089 §12) są częścią wpisu i znikają razem z nim — nie są miejscem użycia.
        foreach (var keys in db.Model.GetEntityTypes().SelectMany(x => x.GetForeignKeys()).Where(x => x.PrincipalEntityType.ClrType == entry && x.DeclaringEntityType.ClrType != typeof(OwnFieldValue)).GroupBy(x => x.DeclaringEntityType.ClrType))
        {
            var columns = keys.Select(x => x.Properties.Single().Name).Distinct().ToArray();
            var place = Places.GetValueOrDefault(keys.Key, "inne dane firmy");
            if (keys.Key == typeof(DocumentKind))
            {
                var symbols = new SortedSet<string>(StringComparer.CurrentCulture);
                foreach (var column in columns)
                    symbols.UnionWith(await db.DocumentKinds.AsNoTracking().Where(x => EF.Property<int?>(x, column) == id && x.Id != id).Select(x => x.Symbol).ToArrayAsync(ct));
                if (symbols.Count > 0) found.Add($"{place}: {string.Join(", ", symbols)}");
                continue;
            }
            var count = 0;
            foreach (var column in columns)
                count += await (Task<int>)typeof(DictionaryUsage).GetMethod(nameof(Count), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(keys.Key).Invoke(null, [db, column, id, ct])!;
            if (count > 0) found.Add(keys.Key == typeof(CompanyProfile) || keys.Key == typeof(NumberingCounter) ? place : $"{place} ({count})");
        }
        return [.. found];
    }

    private static Task<int> Count<T>(CompanyDbContext db, string column, int id, CancellationToken ct) where T : class =>
        db.Set<T>().AsNoTracking().CountAsync(x => EF.Property<int?>(x, column) == id, ct);
}
