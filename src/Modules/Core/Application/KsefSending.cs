using System.Security.Cryptography;
using System.Xml;

namespace Vatowiec.Core.Application;

// ADR-099 §4: reguły wysyłki faktury do KSeF, bez bazy i bez sieci.
public static class KsefSending
{
    public const int MaxBatch = 50;
    // Limit MF dla faktury bez załączników: 1 MB.
    public const int MaxInvoiceBytes = 1_000_000;
    // Sesja jest wtedy zamknięta, a żądanie dawno zakończone — faktura, której KSeF nie zna, do niego nie dotarła.
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
    // Po takim czasie bez rozstrzygnięcia użytkownik może sam zakończyć wysyłkę (np. certyfikat stracił ważność).
    public static readonly TimeSpan CloseAfter = TimeSpan.FromHours(1);
    // Tak długo usługa próbuje pobrać UPO przyjętej faktury.
    public static readonly TimeSpan UpoFor = TimeSpan.FromDays(7);

    public static string Hash(byte[] content) => Convert.ToBase64String(SHA256.HashData(content));

    public static KsefFaInvoice? Read(byte[] xml)
    {
        try { return KsefFa.Parse(xml); }
        catch (XmlException) { return null; }
    }

    // Wiersz skrzynki dla faktury wysłanej z VATowca — te same dane, które KSeF podaje przy pobraniu.
    public static KsefMetadata Metadata(byte[] xml, string ksefNumber, DateTimeOffset? acquiredAt)
    {
        var x = KsefFa.Parse(xml);
        var net = x.Amounts.Where(a => a.Key.StartsWith("P_13_", StringComparison.Ordinal)).Sum(a => a.Value);
        // VAT w złotych: przy walucie obcej pole z literą W.
        var vat = x.Amounts.Where(a => a.Key.StartsWith("P_14_", StringComparison.Ordinal) && !a.Key.EndsWith('W')).Sum(a => x.Amounts.GetValueOrDefault(a.Key + "W", a.Value));
        return new(ksefNumber, x.Number, x.IssueDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), null, acquiredAt, null, new(x.Seller.TaxId, x.Seller.Name),
            new(new(x.Buyer.IdKind switch { 0 when x.Buyer.TaxId is null => "None", 0 => "Nip", 1 => "VatUe", _ => "Other" }, x.Buyer.TaxId), x.Buyer.Name), net, x.Total, vat, x.Currency, x.Kind,
            new("FA (3)", "1-0E", "FA"), false, false, Hash(xml));
    }
}
