using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-055: pobieranie przyrostowe z KSeF 2.0 (dokumentacja MF: pobieranie-faktur/przyrostowe-pobieranie-faktur.md, hwm.md).
// Kształt danych według OpenAPI KSeF 2.0 (InvoiceMetadata w _metadata.json paczki eksportu).
public sealed record KsefMetadataFile([property: JsonPropertyName("invoices")] KsefMetadata[]? Invoices);

public sealed record KsefMetadata(
    string KsefNumber,
    string? InvoiceNumber,
    string? IssueDate,
    DateTimeOffset? InvoicingDate,
    DateTimeOffset? AcquisitionDate,
    DateTimeOffset? PermanentStorageDate,
    KsefMetadataSeller? Seller,
    KsefMetadataBuyer? Buyer,
    decimal? NetAmount,
    decimal? GrossAmount,
    decimal? VatAmount,
    string? Currency,
    string? InvoiceType,
    KsefFormCode? FormCode,
    bool? IsSelfInvoicing,
    bool? HasAttachment,
    string? InvoiceHash);

public sealed record KsefMetadataSeller(string? Nip, string? Name);
public sealed record KsefMetadataBuyer(KsefBuyerIdentifier? Identifier, string? Name);
public sealed record KsefBuyerIdentifier(string? Type, string? Value);
public sealed record KsefFormCode(string? SystemCode, string? SchemaVersion, string? Value);

// Wynik jednej paczki eksportu: faktury (metadane + oryginalny XML) i dane do następnego okna.
public sealed record KsefPackageResult(
    IReadOnlyList<(KsefMetadata Metadata, byte[] Content)> Invoices,
    bool IsTruncated,
    DateTimeOffset? LastPermanentStorageDate,
    DateTimeOffset? PermanentStorageHwmDate);

public static class KsefSync
{
    // Zakres jednego zapytania KSeF: najwyżej 100 dni (dziennik zmian API 2.7.1). Zapas 1 minuty.
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(100) - TimeSpan.FromMinutes(1);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new TimestampConverter() },
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    // OpenAPI date-time — nie wolno przyjąć strefy hosta dla znacznika bez przesunięcia.
    public static bool TryTimestamp(string text, out DateTimeOffset value)
    {
        value = default;
        if (text.Length < 17 || !(text.EndsWith('Z') || text[^6] is '+' or '-' && text[^3] == ':')) return false;
        return DateTimeOffset.TryParseExact(text.Replace(' ', 'T'), ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private sealed class TimestampConverter : JsonConverter<DateTimeOffset>
    {
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && TryTimestamp(reader.GetString()!, out var time) ? time
                : throw new JsonException("Znacznik czasu KSeF wymaga daty, godziny i przesunięcia UTC.");
        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }

    public static string SubjectType(string role) => role == KsefRoles.Seller ? "Subject1" : "Subject2";

    // Pierwsze pobranie: od północy (czas polski) dnia „pobieraj od”.
    public static DateTimeOffset Start(DateTimeOffset? checkpoint, DateOnly? downloadFrom)
    {
        if (checkpoint is { } c) return c;
        return PolishTime.StartOfDay(downloadFrom ?? KsefConfiguration.DefaultDownloadFrom);
    }

    // Okno od punktu kontrolnego: bez końca (do punktu kontrolnego MF), chyba że zaległość przekracza 100 dni.
    public static DateTimeOffset? WindowEnd(DateTimeOffset from, DateTimeOffset now) =>
        now - from > MaxWindow ? from + MaxWindow : null;

    // Następny punkt kontrolny: przy uciętej paczce — data ostatniej faktury; inaczej punkt kontrolny MF
    // (ograniczony końcem okna). Dalej, gdy paczka ucięta albo okno doszło do swojego końca.
    public static (DateTimeOffset Checkpoint, bool Continue) Next(DateTimeOffset from, DateTimeOffset? to, KsefPackageResult package)
    {
        if (package.IsTruncated && package.LastPermanentStorageDate is { } last && last > from) return (last, true);
        var hwm = package.PermanentStorageHwmDate;
        var next = (hwm, to) switch
        {
            ({ } h, { } t) => h < t ? h : t,
            ({ } h, null) => h,
            (null, { } t) => t,
            _ => from
        };
        if (next < from) next = from;
        return (next, to is { } end && next >= end);
    }

    public static KsefInvoice ToInvoice(KsefMetadata m, string role, byte[] content, int? downloadId) => new()
    {
        KsefNumber = m.KsefNumber.Trim(),
        Role = role,
        Content = content,
        InvoiceHash = Cut(m.InvoiceHash, 44),
        HashMatches = HashMatches(m.InvoiceHash, content),
        InvoiceNumber = Cut(m.InvoiceNumber, 256),
        InvoiceType = Cut(m.InvoiceType, 10),
        FormCode = Cut(m.FormCode?.SystemCode ?? m.FormCode?.Value, 20),
        IssueDate = IssueDate(content) ?? (DateOnly.TryParse(m.IssueDate, CultureInfo.InvariantCulture, out var issue) ? issue : null),
        AcquisitionAtUtc = m.AcquisitionDate?.ToUniversalTime(),
        PermanentStorageAtUtc = m.PermanentStorageDate?.ToUniversalTime(),
        SellerNip = Cut(m.Seller?.Nip, 10),
        SellerName = Cut(m.Seller?.Name, 512),
        BuyerIdType = Cut(m.Buyer?.Identifier?.Type, 10),
        BuyerId = Cut(m.Buyer?.Identifier?.Value, 50),
        BuyerName = Cut(m.Buyer?.Name, 512),
        NetAmount = Money(m.NetAmount),
        VatAmount = Money(m.VatAmount),
        GrossAmount = Money(m.GrossAmount),
        Currency = Cut(m.Currency, 3),
        IsSelfInvoicing = m.IsSelfInvoicing,
        HasAttachment = m.HasAttachment,
        DownloadId = downloadId
    };

    // ADR-055 §13: datę wystawienia podaje faktura (P_1); metadane paczki — tylko gdy pliku nie da się odczytać
    // (od 17 do 22 grudnia 2026 KSeF wpisywał w nich datę trwałego zapisu).
    private static DateOnly? IssueDate(byte[] content)
    {
        try { return KsefFa.Parse(content).IssueDate; }
        catch (XmlException) { return null; }
    }

    // Czy pobrany plik ma skrót SHA-256 podany przez KSeF; null — KSeF skrótu nie podał.
    public static bool? HashMatches(string? hash, byte[] content) => string.IsNullOrWhiteSpace(hash) ? null
        : string.Equals(hash.Trim(), Convert.ToBase64String(SHA256.HashData(content)), StringComparison.Ordinal);

    // NIP kontekstu logowania: same cyfry (bez prefiksu PL i separatorów).
    public static string? Nip(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 10 ? digits : null;
    }

    private static decimal? Money(decimal? value) => value is { } v ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : null;
    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}
