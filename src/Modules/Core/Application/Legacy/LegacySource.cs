using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// ADR-080 §10.8: wszystko, co stary program zapisał o jednym dokumencie — do wglądu. Nazwy pól po polsku, wartości bez poprawiania.
// Główne pola księgi pokazujemy także puste: po nich widać, że dokumentu nie dokończono.
public static class LegacySource
{
    private const string Empty = "—";
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private enum Kind { Text, Date, Period, Amount }
    private sealed record Field(string Name, string Label, Kind Kind = Kind.Text, bool Always = false);

    private static readonly Field[] Ledger = [
        new("DATA", "Data", Kind.Date, true), new("RD", "Rodzaj", Always: true), new("ZK", "Strona", Always: true), new("NDK", "Numer dokumentu", Always: true),
        new("DST_KLI", "Kontrahent", Always: true), new("OPIS_ZG", "Opis", Always: true), new("KWOTA", "Kwota", Kind.Amount, true), new("LP", "Lp. w księdze"),
        new("DO_ZAPLATY", "Do zapłaty", Kind.Amount), new("D_WYST", "Data wystawienia", Kind.Date), new("D_SP", "Data sprzedaży", Kind.Date), new("D_OTRZ", "Data wpływu", Kind.Date),
        new("D_TERMIN", "Termin płatności", Kind.Date), new("D_ZAPLATY", "Data zapłaty", Kind.Date), new("ZAPLATA", "Forma zapłaty"), new("WALUTA", "Waluta"), new("KURS", "Kurs", Kind.Amount),
        new("NR_DOKZ", "Dotyczy dokumentu o numerze wewnętrznym"), new("KSEF", "Numer KSeF"), new("CEL", "Cel"), new("MIEJSCE", "Miejsce"), new("UWAGI", "Uwagi"), new("UZYTK", "Użytkownik"), new("DT_DOD", "Zapisano")];
    private static readonly Field[] Categories = [new("KAT_KP", "Kategoria"), new("KWOTA", "Kwota", Kind.Amount, true), new("RMD", "Miesiąc", Kind.Period)];
    private static readonly Field[] Register = [
        new("ZRV", "Strona"), new("DATA", "Data", Kind.Date), new("LP", "Lp. w rejestrze"), new("RD", "Rodzaj"), new("NDK", "Numer dokumentu"), new("DST_KLI", "Kontrahent"),
        new("PRZEDMIOT", "Przedmiot"), new("NETTO", "Netto", Kind.Amount, true), new("VAT", "VAT", Kind.Amount, true), new("D_SP", "Data sprzedaży", Kind.Date), new("KSEF", "Numer KSeF")];
    private static readonly Field[] Footer = [new("ZRV", "Strona"), new("KAT_RV", "Kategoria"), new("SV", "Stawka", Always: true), new("NETTO", "Netto", Kind.Amount, true),
        new("VAT", "VAT", Kind.Amount, true), new("RMV", "Miesiąc VAT", Kind.Period)];
    private static readonly Field[] Lines = [new("LP", "Lp."), new("KOD_TU", "Towar lub usługa"), new("IL", "Ilość"), new("CENA", "Cena", Kind.Amount), new("SV", "Stawka"), new("NETTO", "Netto", Kind.Amount), new("MIEJSCE", "Miejsce")];

    // null — dokumentu o tym numerze wewnętrznym nie ma w danych.
    public static LegacySourceRecord? Read(LegacyPackage package, string key)
    {
        DbfRecord[] Of(IEnumerable<DbfRecord> rows, string field = "NR_DOK") => [.. rows.Where(x => x[field] == key)];
        DbfRecord[] book = Of(LegacyRows.Dated(package["KD"])), tax = Of(LegacyRows.Dated(package["RV"]));
        if (book.Length == 0 && tax.Length == 0) return null;

        string Text(DbfRecord x, Field field) => field.Name switch
        {
            "ZK" or "ZRV" => x[field.Name] switch { "S" => "sprzedaż", "Z" => "zakup", "P" => "przychód", "R" => "rozchód", var other => other },
            "DST_KLI" when x.Has("DST_KLI") => Join(x["DST_KLI"], package["DK"].Active.FirstOrDefault(c => c["DST_KLI"] == x["DST_KLI"]) is { } c ? LegacyContractors.Name(c) : null),
            "KAT_KP" => Join(x["KAT_KP"], LegacyDictionaries.CategoryRow(package, x["KAT_KP"], x.Period("RMD") ?? Month((book.FirstOrDefault() ?? tax[0]).Date("DATA")!.Value))?["OPIS"]),
            "KAT_RV" => Join(x["KAT_RV"], package["RVK"].Active.FirstOrDefault(r => r["ZRV"] == x["ZRV"] && r["KAT_RV"] == x["KAT_RV"] && r.Has("OPIS"))?["OPIS"]),
            "KOD_TU" => Join(x["KOD_TU"], package["KTLG"].Active.FirstOrDefault(g => g["KOD_TU"] == x["KOD_TU"])?["NAZWA"]),
            _ => Value(x, field)
        };
        LegacySourceField[] Row(DbfRecord x, Field[] fields) =>
            [.. fields.Select(f => (Field: f, Text: Text(x, f))).Where(f => f.Text.Length > 0 || f.Field.Always).Select(f => new LegacySourceField(f.Field.Label, f.Text.Length > 0 ? f.Text : Empty))];
        LegacySourceSection Section(string title, DbfRecord[] rows, Field[] fields) => new(title, [.. rows.Select(x => Row(x, fields))]);

        LegacySourceSection[] extra = [
            Section("Pozycje", Of(package["RVP"].Active), Lines),
            Section("Oznaczenia JPK", Of(package["RVJ"].Active), [new("KOD", "Kod")]),
            Section("Notatki", Of(package["ND"].Active, "NR"), [new("TXT", "Treść")])];
        return new(key, [Section("Księga dokumentów", book, Ledger), Section("Kwoty w księdze", Of(package["KP"].Active), Categories), Section("Rejestr VAT", tax, Register),
            Section("Kwoty VAT według stawek", Of(package["RVV"].Active), Footer), .. extra.Where(x => x.Rows.Length > 0)]);
    }

    private static int Month(DateOnly date) => date.Year * 100 + date.Month;
    private static string Join(string code, string? name) => string.IsNullOrEmpty(name) ? code : code.Length == 0 ? name : $"{code} {name}";

    // Wartość, której nie da się odczytać, zostaje taka, jak jest zapisana.
    private static string Value(DbfRecord x, Field field)
    {
        var text = x[field.Name];
        switch (field.Kind)
        {
            case Kind.Date: return x.Date(field.Name) is { } date ? date.ToString("dd.MM.yyyy", Pl) : text.Any(char.IsAsciiDigit) ? text : "";
            case Kind.Period: return x.Period(field.Name) is { } month ? $"{month % 100:00}.{month / 100}" : text;
            case Kind.Amount:
                try { return x.Amount(field.Name) is { } amount && (amount != 0 || field.Always) ? amount.ToString("#,##0.00####", Pl) : ""; }
                catch (DbfException) { return text; }
            default: return text;
        }
    }
}
