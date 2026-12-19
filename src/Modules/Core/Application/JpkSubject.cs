using System.Globalization;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// Podatnik w plikach JPK (Podmiot1): wspólne sprawdzenia i elementy wszystkich wzorów bez adresu — JPK_V7(3), JPK_PKPIR(3), JPK_EWP(4), JPK_ST(1).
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

    // Dane osoby fizycznej (TIdentyfikatorOsobyFizycznej2) są w przestrzeni nazw typów MF, pozostałe elementy — wzoru.
    public static XElement Element(XNamespace t, XNamespace types, JpkV7Subject s)
    {
        var contact = new[]
        {
            string.IsNullOrWhiteSpace(s.Email) ? null : new XElement(t + "Email", s.Email.Trim()),
            string.IsNullOrWhiteSpace(s.Phone) ? null : new XElement(t + "Telefon", s.Phone.Trim())
        };
        return s.IsNaturalPerson
            ? new XElement(t + "OsobaFizyczna",
                new XElement(types + "NIP", s.TaxId), new XElement(types + "ImiePierwsze", FirstWord(s.FirstName)), new XElement(types + "Nazwisko", s.LastName!.Trim()),
                new XElement(types + "DataUrodzenia", Date(s.BirthDate!.Value)), contact)
            : new XElement(t + "OsobaNiefizyczna", new XElement(t + "NIP", s.TaxId), new XElement(t + "PelnaNazwa", s.FullName!.Trim()), contact);
    }

    private static string FirstWord(string? text) => (text ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
}
