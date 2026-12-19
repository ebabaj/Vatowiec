using System.Globalization;

namespace Vatowiec.Core.Application;

// Podatnik w plikach JPK (Podmiot1): sprawdzenia JPK_V7 i wzorów sprzed 2026 r.
public static class JpkSubject
{
    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    // E-mail jest obowiązkowy w JPK_V7, w plikach podatku dochodowego — nie.
    public static List<string> Errors(JpkV7Subject s, bool emailRequired)
    {
        var errors = new List<string>();
        if (s.TaxId is not { Length: 10 } nip || !nip.All(char.IsAsciiDigit)) errors.Add("NIP firmy (kontrahent 0) musi mieć 10 cyfr.");
        if (s.IsNaturalPerson)
        {
            if (string.IsNullOrWhiteSpace(s.FirstName)) errors.Add("Brak imienia w kontakcie „Właściciel” firmy.");
            if (string.IsNullOrWhiteSpace(s.LastName)) errors.Add("Brak nazwiska w kontakcie „Właściciel” firmy.");
            if (s.BirthDate is null) errors.Add("Brak daty urodzenia w kontakcie „Właściciel” firmy.");
        }
        else if (string.IsNullOrWhiteSpace(s.FullName)) errors.Add("Brak nazwy firmy (kontrahent 0).");
        else if (s.FullName.Trim().Length > 240) errors.Add("Nazwa firmy ma więcej niż 240 znaków (limit Podmiot1/PelnaNazwa).");
        if (string.IsNullOrWhiteSpace(s.Email))
        {
            if (emailRequired) errors.Add("Brak adresu e-mail do JPK (kontakt „Dla JPK” firmy).");
        }
        else if (s.Email.Trim() is var email && (email.Length is < 3 or > 255 || email.IndexOf('@', StringComparison.Ordinal) <= 0 || email.EndsWith('@')))
            errors.Add(emailRequired ? "Brak adresu e-mail do JPK (kontakt „Dla JPK” firmy)." : "Adres e-mail w kontakcie „Dla JPK” firmy jest nieprawidłowy.");
        if (s.Phone is { Length: > 16 }) errors.Add("Telefon do JPK ma więcej niż 16 znaków.");
        return errors;
    }
}
