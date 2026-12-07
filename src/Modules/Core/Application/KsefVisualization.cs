using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-064: link weryfikacyjny KOD I na wizualizacji faktury z KSeF (dokumentacja MF:
// https://github.com/CIRFMF/ksef-api/blob/main/kody-qr.md). Link liczy VATowiec; generator PDF MF
// tylko rysuje z niego kod QR. Faktura z numerem KSeF ma wyłącznie KOD I (KOD II dotyczy trybu offline).
public static class KsefVerificationLink
{
    public static string BaseUrl(string environment) => environment switch
    {
        KsefEnvironments.Production => "https://qr.ksef.mf.gov.pl",
        KsefEnvironments.Demo => "https://qr-demo.ksef.mf.gov.pl",
        KsefEnvironments.Test => "https://qr-test.ksef.mf.gov.pl",
        _ => throw new ArgumentOutOfRangeException(nameof(environment), environment, "Nieznane środowisko KSeF.")
    };

    // Skrót SHA-256 pliku faktury w Base64URL (bez dopełnienia „=”).
    public static string Hash(ReadOnlySpan<byte> content) => Base64Url.EncodeToString(SHA256.HashData(content));

    // {adres}/invoice/{NIP sprzedawcy}/{P_1 jako DD-MM-RRRR}/{skrót}
    public static string Build(string environment, string sellerNip, DateOnly issueDate, string hash) =>
        $"{BaseUrl(environment)}/invoice/{sellerNip}/{issueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)}/{hash}";

    // NIP sprzedawcy (Podmiot1) i data wystawienia (P_1) z treści faktury; metadane KSeF tylko wtedy,
    // gdy treści nie da się odczytać. Bez NIP albo daty linku nie budujemy.
    public static string? ForInvoice(string environment, byte[] content, string? metadataSellerNip, DateOnly? metadataIssueDate)
    {
        string? nip = null;
        DateOnly? issued = null;
        try
        {
            var fa = KsefFa.Parse(content);
            nip = fa.Seller.TaxId;
            issued = fa.IssueDate;
        }
        catch (XmlException) { }
        nip ??= metadataSellerNip;
        issued ??= metadataIssueDate;
        return string.IsNullOrWhiteSpace(nip) || issued is null ? null : Build(environment, nip.Trim(), issued.Value, Hash(content));
    }
}
