using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Pozycja katalogu starego programu (KTLG). Wartości jak w starym programie — co z nimi zrobić, ustala LegacyProducts.Plan.
public sealed record LegacyProduct(string Key, byte[] Hash, string Name, string? Code, string? Kind, string? Unit, string? Rate, string? Pkwiu, string? Kwiu, string? Gtin,
    string? Pkob, string? Cn, string? Marks, string? SaleVat, string? PurchaseVat, string? SaleCategory, string? PurchaseCategory, bool IsActive);

public sealed record LegacyKnownProduct(int Id, string? Code, string Name);
public sealed record LegacyProductLink(string Key, int ProductId);

// Słowniki firmy i zatwierdzone odpowiedniki słowników starego programu (zakładka „Słowniki”): klucz (rodzaj, pozycja).
public sealed record LegacyProductTargets(LegacyVatOption[] VatRates, LegacyVatOption[] VatCategories, LegacyCategoryOption[] Categories, LegacyVatOption[] GtuCodes,
    IReadOnlyDictionary<(string Kind, string Key), LegacyTarget> Mappings);

public sealed record LegacyProductPlan(LegacyProduct Source, string State, LegacyProductTarget Proposal, LegacyProductQuestion[] Questions, string? Remark, int? ProductId);

// ADR-080 §10.12: towary i usługi starego programu. Bez EF. Program proponuje pozycję kartoteki z danych starego programu i pyta tylko o to, czego nie rozstrzygają
// dane ani zatwierdzone odpowiedniki: stawka bez odpowiednika, kategoria bez odpowiednika, nieznany kod GTU, rodzaj „marża” i nazwa albo symbol zajęte w kartotece.
// Niczego nie zgaduje: pytanie zostaje, dopóki użytkownik nie zatwierdzi pozycji, a pole bez wartości w starym programie zostaje puste.
public static class LegacyProducts
{
    public const string Table = "KTLG";
    private static readonly string[] NameLines = ["NAZWA", "NAZWA_CD", "NAZWA_CDD"];
    private static readonly string[] Used = [.. NameLines, "KOD", "KTU", "JM", "SV", "PKWIU", "KWIU", "EAN", "PKOB", "KOD_CELNY", "JPK_VAT", "KAT_RVS", "KAT_RVZ", "KAT_KDS", "KAT_KDZ", "J"];

    private static string? Text(string value) => value.Trim() is { Length: > 0 } x ? x : null;

    // Wpis zastępczy starego programu (np. „! NIEZNANA USŁUGA”) nie jest towarem ani usługą — nie ma go na liście.
    public static bool IsPlaceholder(DbfRecord x) => Text(x["NAZWA"]) is not { } name || name.StartsWith('!');

    public static LegacyProduct[] Read(LegacyPackage package) =>
        [.. package[Table].Active.Where(x => Text(x["KOD_TU"]) is not null && !IsPlaceholder(x)).GroupBy(x => x["KOD_TU"].Trim(), StringComparer.Ordinal).Select(g =>
        {
            var x = g.First();
            return new LegacyProduct(g.Key, Hash(x), string.Join(' ', NameLines.Select(f => Text(x[f])).OfType<string>()), Text(x["KOD"]), Text(x["KTU"])?.ToUpperInvariant(), Text(x["JM"]),
                Text(x["SV"])?.ToUpperInvariant(), Text(x["PKWIU"]), Text(x["KWIU"]), Text(x["EAN"]), Text(x["PKOB"]), Text(x["KOD_CELNY"]), Text(x["JPK_VAT"])?.ToUpperInvariant(),
                Text(x["KAT_RVS"]), Text(x["KAT_RVZ"]), Text(x["KAT_KDS"]), Text(x["KAT_KDZ"]), !x.Has("J") || x.IsTrue("J"));
        }).OrderBy(x => x.Key, StringComparer.Ordinal)];

    private static byte[] Hash(DbfRecord x) => SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', Used.Select(f => x[f]))));

    public static LegacyProductPlan[] Plan(LegacyProduct[] sources, LegacyKnownProduct[] known, LegacyProductLink[] links, LegacyProductTargets targets)
    {
        var moved = links.GroupBy(x => x.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().ProductId, StringComparer.Ordinal);
        var names = known.ToLookup(x => LegacyDictionaries.Fold(x.Name), StringComparer.Ordinal);
        var codes = known.Where(x => x.Code is not null).ToLookup(x => x.Code!.ToUpperInvariant(), StringComparer.Ordinal);
        return [.. sources.Select(x =>
        {
            var (proposal, questions, remarks) = Propose(x, targets);
            if (moved.TryGetValue(x.Key, out var id)) return new LegacyProductPlan(x, LegacyProductStates.Moved, proposal, [], null, id);
            if (Existing(proposal, names, codes) is { } same) questions.Add(new(LegacyProductFields.Name, same));
            return new LegacyProductPlan(x, questions.Count > 0 ? LegacyProductStates.Decision : LegacyProductStates.Ready, proposal, [.. questions],
                remarks.Count == 0 ? null : string.Join(" ", remarks), null);
        })];
    }

    // Ta sama nazwa albo ten sam symbol w kartotece: druga pozycja powstaje tylko po świadomej decyzji (zmiana nazwy albo zatwierdzenie).
    private static string? Existing(LegacyProductTarget x, ILookup<string, LegacyKnownProduct> names, ILookup<string, LegacyKnownProduct> codes)
    {
        var same = names[LegacyDictionaries.Fold(x.Name)].Concat(x.Code is { } code ? codes[code.ToUpperInvariant()] : []).DistinctBy(p => p.Id).Take(3).ToArray();
        return same.Length == 0 ? null
            : $"W kartotece jest już {string.Join(", ", same.Select(p => p.Code is null ? $"„{p.Name}”" : $"{p.Code} „{p.Name}”"))}. Zmień nazwę albo symbol, albo zatwierdź, że ma powstać druga pozycja.";
    }

    private static (LegacyProductTarget, List<LegacyProductQuestion>, List<string>) Propose(LegacyProduct x, LegacyProductTargets targets)
    {
        var questions = new List<LegacyProductQuestion>();
        var remarks = new List<string>();
        void Ask(string field, string text) => questions.Add(new(field, text));

        string? type = x.Kind switch { null => null, "U" => "Service", "T" or "P" => "Goods", _ => null };
        if (x.Kind is not (null or "U" or "T" or "P"))
            Ask(LegacyProductFields.Type, x.Kind == "M" ? "W starym programie to pozycja „marżowa”. Wybierz, czy to towar, czy usługa."
                : $"Rodzaj „{x.Kind}” ze starego programu nie ma odpowiednika. Wybierz towar albo usługę.");

        int? rate = null;
        if (x.Rate is { } oldRate)
        {
            var found = targets.VatRates.Where(r => r.Code.Equals(oldRate, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (found.Length == 1) rate = found[0].Id;
            else Ask(LegacyProductFields.VatRate, $"Stawka „{oldRate}” ze starego programu nie ma odpowiednika w Vatowcu. Wybierz stawkę albo zostaw pustą.");
        }

        // Kategoria VAT: odpowiednik kwot VAT z zakładki „Słowniki” dla tej kategorii rejestru i stawki — najpierw sprzedaży, bez niej zakupu.
        int? vatCategory = null;
        var (side, vat) = x.SaleVat is { } sale ? ("S", sale) : x.PurchaseVat is { } purchase ? ("Z", purchase) : ("", (string?)null);
        if (vat is not null)
        {
            if (targets.Mappings.GetValueOrDefault((LegacyMappingKinds.Vat, LegacyDictionaries.VatKey(side, vat, x.Rate ?? ""))) is { VatCategoryId: { } category }) vatCategory = category;
            else Ask(LegacyProductFields.VatCategory, $"Kategoria rejestru VAT {(side == "S" ? "sprzedaży" : "zakupu")} „{vat}” nie ma zatwierdzonego odpowiednika. Wybierz kategorię VAT albo zostaw pustą.");
        }

        int? Category(string? code, string field, string sideText)
        {
            if (code is null) return null;
            // Odpowiednik najnowszej wersji kategorii — kategoria w starym programie może mieć wersje od różnych miesięcy.
            var mapped = targets.Mappings.Where(m => m.Key.Kind == LegacyMappingKinds.Category && m.Key.Key.StartsWith(code + "|", StringComparison.Ordinal))
                .OrderByDescending(m => int.TryParse(m.Key.Key[(code.Length + 1)..], CultureInfo.InvariantCulture, out var from) ? from : 0).Select(m => m.Value).FirstOrDefault();
            if (mapped is not null) return mapped.AccountingCategoryId;
            Ask(field, $"Kategoria księgi „{code}” przy {sideText} nie ma zatwierdzonego odpowiednika. Wybierz kategorię albo zostaw pustą.");
            return null;
        }
        var saleCategory = Category(x.SaleCategory, LegacyProductFields.SaleCategory, "sprzedaży");
        var purchaseCategory = Category(x.PurchaseCategory, LegacyProductFields.PurchaseCategory, "zakupie");

        // JPK_VAT: kod GTU jest polem kartoteki. Procedury (np. MPP) zapisuje się przy dokumencie, nie przy towarze.
        int? gtu = null;
        var marks = (x.Marks ?? "").Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
        var gtus = marks.Select(Gtu).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (gtus.Length > 1) Ask(LegacyProductFields.Gtu, $"W starym programie pozycja ma kilka kodów GTU ({string.Join(", ", gtus)}), a kartoteka mieści jeden. Wybierz kod.");
        else if (gtus.Length == 1)
        {
            if (targets.GtuCodes.FirstOrDefault(g => g.Code.Equals(gtus[0], StringComparison.OrdinalIgnoreCase)) is { } found) gtu = found.Id;
            else Ask(LegacyProductFields.Gtu, $"Kodu {gtus[0]} nie ma w słowniku GTU. Wybierz kod albo zostaw pusty.");
        }
        if (marks.Where(m => Gtu(m) is null).ToArray() is { Length: > 0 } other)
            remarks.Add($"Oznaczenie JPK {string.Join(", ", other)} nie jest polem kartoteki — przy sprzedaży zaznacza się je na dokumencie.");
        if (x.Pkwiu is null && x.Kwiu is not null) remarks.Add($"Kod KWIU {x.Kwiu} to dawna klasyfikacja — kartoteka ma tylko PKWiU, więc go nie przenosimy.");

        static string? Clip(string? text, int length) => text is null ? null : text.Length <= length ? text : text[..length];
        return (new LegacyProductTarget(Clip(x.Name, 512)!, Clip(x.Code, 64), type, Clip(x.Unit, 256), rate, vatCategory, saleCategory, purchaseCategory, gtu,
            Clip(x.Pkwiu, 50), Clip(x.Gtin, 20), Clip(x.Pkob, 50), Clip(x.Cn, 50), x.IsActive), questions, remarks);
    }

    // „12”, „GTU12”, „GTU_12” → GTU_12; inne oznaczenia (procedury) — null.
    private static string? Gtu(string mark)
    {
        var digits = mark.StartsWith("GTU", StringComparison.Ordinal) ? mark[3..].TrimStart('_') : mark;
        return digits.Length is 1 or 2 && digits.All(char.IsAsciiDigit) && int.Parse(digits, CultureInfo.InvariantCulture) is >= 1 and <= 13 and var number
            ? "GTU_" + number.ToString("00", CultureInfo.InvariantCulture) : null;
    }

    // Treść zatwierdzona przez użytkownika: tylko pozycje słowników firmy i długości pól kartoteki.
    public static string? Check(LegacyProductTarget x, LegacyProductTargets targets)
    {
        if (string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 512) return "nazwa jest wymagana (do 512 znaków).";
        if (x.Code?.Length > 64 || x.Unit?.Length > 256 || x.Gtin?.Length > 20 || x.Pkwiu?.Length > 50 || x.Cn?.Length > 50 || x.Pkob?.Length > 50) return "pole jest za długie.";
        if (x.Type is not (null or "Goods" or "Service")) return "wybierz towar albo usługę.";
        if (x.VatRateId is { } rate && targets.VatRates.All(r => r.Id != rate)) return "nie ma takiej stawki VAT.";
        if (x.VatCategoryId is { } category && targets.VatCategories.All(r => r.Id != category)) return "nie ma takiej kategorii VAT.";
        if (x.SaleCategoryId is { } sale && targets.Categories.All(r => r.Id != sale)) return "nie ma takiej kategorii księgowej.";
        if (x.PurchaseCategoryId is { } purchase && targets.Categories.All(r => r.Id != purchase)) return "nie ma takiej kategorii księgowej.";
        if (x.GtuCodeId is { } gtu && targets.GtuCodes.All(r => r.Id != gtu)) return "nie ma takiego kodu GTU.";
        return null;
    }
}
