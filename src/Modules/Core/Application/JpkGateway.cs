using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using static Vatowiec.Core.Application.MfXml;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-074: odpowiedź metody Status bramki JPK MF („Specyfikacja interfejsów usług JPK” 5.8.0, rozdz. 2.2.4):
// Code, Description, Details, Timestamp, opcjonalne Upo (XML podpisany XAdES).
public sealed record JpkGatewayStatus(int Code, string? Description, string? Details, DateTimeOffset? Timestamp, string? Upo);

// Dane z UPO: element Potwierdzenie (wersjaSchemy 7.0) wewnątrz ds:Object podpisu — elementy po nazwie lokalnej,
// jak w UPO zwróconych przez bramkę produkcyjną (przykłady właściciela w materiały/upo, poza repozytorium).
// SkrotDokumentu = „[base64 SHA-256 wysłanego pliku JPK]” — sprawdzone na pliku właściciela i jego UPO.
public sealed record JpkUpo(string ReferenceNumber, string? DocumentHash, DateTimeOffset? ReceivedAt, string? TaxOfficeCode,
    string? FormCode, byte? Purpose, string? TaxId, string? StructureName, bool? Accepted);

public static class JpkUpoReader
{
    public static JpkUpo? Read(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        XDocument document;
        try
        {
            using var text = new StringReader(xml);
            using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            document = XDocument.Load(reader);
        }
        catch (XmlException) { return null; }
        var receipt = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "Potwierdzenie");
        if (receipt is null || Text(receipt, "NumerReferencyjny") is not { } reference) return null;
        var hash = Text(receipt, "SkrotDokumentu")?.Trim('[', ']');
        var received = DateTimeOffset.TryParse(Text(receipt, "DataWplyniecia"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;
        var purpose = byte.TryParse(Text(receipt, "CelZlozenia"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : (byte?)null;
        bool? accepted = Text(receipt, "Przyjeto") switch { "true" or "1" => true, "false" or "0" => false, _ => null };
        return new(reference, hash, received, Text(receipt, "KodUrzedu"), Text(receipt, "KodFormularza"), purpose, Text(receipt, "NIP1"),
            Text(receipt, "NazwaStrukturyLogicznej"), accepted);
    }

    // Skrót z UPO zgodny z SHA-256 pliku deklaracji zapisanym w tabeli.
    public static bool Matches(JpkUpo upo, byte[]? fileSha256)
        => fileSha256 is not null && HashOf(upo) is { } hash && hash.AsSpan().SequenceEqual(fileSha256);

    // SHA-256 pliku podany w UPO; null — brak skrótu albo inny zapis (nie da się porównać).
    public static byte[]? HashOf(JpkUpo upo)
    {
        if (upo.DocumentHash is null) return null;
        try { return Convert.FromBase64String(upo.DocumentHash) is { Length: 32 } hash ? hash : null; }
        catch (FormatException) { return null; }
    }
}

// Reguły odpytywania i statusu deklaracji według kodów z listy statusów metody Status (spec. 5.8.0, rozdz. 2.2.4):
// 1xx — sesja (100 rozpoczęta, 101 odebrano pliki, 120 trwa weryfikacja), 200 — zakończone poprawnie (UPO),
// 300 — nieprawidłowy numer referencyjny, 3xx — faza przetwarzania, 4xx — niewłaściwe zakończenie.
public static class JpkGatewayRules
{
    public const int Accepted = 200, WrongReference = 300;
    public static readonly TimeSpan SlowAfter = TimeSpan.FromDays(1), SlowInterval = TimeSpan.FromHours(1);

    // Numer referencyjny bramki — sam ciąg liter i cyfr (trafia do ścieżki adresu, bez innych znaków).
    public static bool IsReference(string? reference) => reference is { Length: > 0 and <= 100 } && reference.All(char.IsAsciiLetterOrDigit);

    // Kod kończący odpytywanie: 200, 300 i 4xx (oraz inne spoza 1xx/3xx — nie zgadujemy ich znaczenia, nie ponawiamy).
    public static bool IsFinal(int code) => !(code is >= 100 and < 200 || code is > WrongReference and < 400);

    // Czy sprawdzić teraz: bez UPO, bez kodu końcowego; po dobie od wysłania — co godzinę.
    public static bool IsDue(int? code, DateTimeOffset? checkedAt, DateTimeOffset since, DateTimeOffset now, TimeSpan interval)
    {
        if (code is { } c && IsFinal(c)) return false;
        if (checkedAt is not { } last) return true;
        return now - last >= (now - since > SlowAfter ? SlowInterval : interval);
    }

    // Status deklaracji po odpowiedzi bramki; null — bez zmiany. Przyjęcie tylko z UPO zgodnym z plikiem.
    public static string? StatusFor(int code, string current, bool upoAccepted) => code switch
    {
        Accepted => upoAccepted ? DeclarationStatus.Accepted : null,
        100 or 101 => current == DeclarationStatus.Created ? DeclarationStatus.Sent : null,
        >= 100 and < 200 or > WrongReference and < 400 => current is DeclarationStatus.Created or DeclarationStatus.Sent ? DeclarationStatus.Processing : null,
        >= 400 and < 500 => DeclarationStatus.Rejected,
        _ => null
    };
}

// ADR-076: odpowiedź InitUploadSigned (spec. 5.8.0, rozdz. 2.2.1) — numer sesji, czas ważności adresów i adresy Put Blob.
public sealed record JpkUploadTarget(string BlobName, string FileName, string Url, string Method, IReadOnlyList<KeyValuePair<string, string>> Headers);

public sealed record JpkUploadSession(string ReferenceNumber, int TimeoutInSec, IReadOnlyList<JpkUploadTarget> Files);

public static class JpkUploadRules
{
    // Adresy magazynów chmurowych bramki (spec. 5.8.0, rozdz. 2.2): taxdocumentstorageNN.blob.core.windows.net,
    // na środowisku testowym z dopiskiem „tst”. Inny adres, metoda albo zapytanie bez podpisu SAS — odmowa wysłania.
    public static bool IsStorageUrl(string? url, bool test)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.Fragment.Length != 0 || uri.Query.Length < 2 || uri.AbsolutePath.Length < 2) return false;
        var host = uri.Host;
        const string suffix = ".blob.core.windows.net";
        if (!host.EndsWith(suffix, StringComparison.Ordinal)) return false;
        const string prefix = "taxdocumentstorage";
        var account = host[..^suffix.Length];
        var expected = prefix.Length + 2 + (test ? 3 : 0); // „taxdocumentstorage” + 2 cyfry + na TEST „tst”
        return account.Length == expected && account.StartsWith(prefix, StringComparison.Ordinal)
            && char.IsAsciiDigit(account[prefix.Length]) && char.IsAsciiDigit(account[prefix.Length + 1]) && (!test || account.EndsWith("tst", StringComparison.Ordinal));
    }

    // Nagłówki Put Blob z odpowiedzi InitUploadSigned: tylko Content-MD5 i x-ms-* (np. x-ms-blob-type: BlockBlob).
    public static bool IsAllowedHeader(string name) =>
        name.Equals("Content-MD5", StringComparison.OrdinalIgnoreCase) || name.StartsWith("x-ms-", StringComparison.OrdinalIgnoreCase);

    // Kod 120 i dalsze (poza 300): sesja zamknięta poprawnie albo dokument przetwarzany/przetworzony — plik dotarł do MF.
    // 100 i 101: sesja otwarta, pliki nieodebrane w całości — wysyłka nie została zakończona.
    public static bool IsDelivered(int code) => code >= 120 && code != JpkGatewayRules.WrongReference;
}
