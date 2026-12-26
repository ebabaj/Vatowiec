using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-099 §4: otwarta sesja interaktywna KSeF z kluczem, którym szyfruje się faktury.
public sealed record KsefSendingSession(string Reference, byte[] Key, byte[] Iv);

// Stan faktury w KSeF. Code 100 i 150 — w toku, 200 — przyjęta (KsefNumber), pozostałe — odrzucona albo błąd KSeF.
public sealed record KsefInvoiceState(string Reference, int Code, string Text, string? KsefNumber, DateTimeOffset? AcquiredAt, string? Hash, string? OriginalKsefNumber);

// Faktura firmy znaleziona w KSeF po numerze wystawcy.
public sealed record KsefFoundInvoice(string KsefNumber, string? Hash, DateTimeOffset? AcquiredAt);

// Źródła: dokumentacja MF CIRFMF/ksef-docs (sesja-interaktywna.md, faktury/sesja-sprawdzenie-stanu-i-pobranie-upo.md) i OpenAPI środowisk.
public interface IKsefSendingClient
{
    Task<KsefSendingSession> OpenSession(KsefSession session, CancellationToken ct);
    // Numer referencyjny faktury w sesji. Wyjątek z Retryable albo błąd sieci — nie wiadomo, czy KSeF ją dostał.
    Task<string> SendInvoice(KsefSession session, KsefSendingSession sending, byte[] invoice, CancellationToken ct);
    Task CloseSession(KsefSession session, string sessionReference, CancellationToken ct);
    Task<KsefInvoiceState> InvoiceState(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct);
    // Faktura w sesji o skrócie wysłanego pliku; null — w sesji jej nie ma.
    Task<KsefInvoiceState?> FindInSession(KsefSession session, string sessionReference, string hash, CancellationToken ct);
    // Faktury sprzedaży firmy o tym numerze, przyjęte od wskazanej chwili.
    Task<IReadOnlyList<KsefFoundInvoice>> FindSales(KsefSession session, string invoiceNumber, DateTimeOffset from, CancellationToken ct);
    Task<byte[]> Upo(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct);
}

public sealed partial class KsefClient : IKsefSendingClient
{
    public async Task<KsefSendingSession> OpenSession(KsefSession session, CancellationToken ct)
    {
        var http = Http(session.Environment);
        using var certificate = await Certificate(http, "SymmetricKeyEncryption", ct);
        var (key, iv) = (RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(16));
        using var rsa = certificate.GetRSAPublicKey() ?? throw new KsefException("ksef_public_key", "Nieprawidłowy klucz publiczny KSeF.");
        var opened = await Send<JsonObject>(http, HttpMethod.Post, "sessions/online", new JsonObject
        {
            ["formCode"] = new JsonObject { ["systemCode"] = "FA (3)", ["schemaVersion"] = "1-0E", ["value"] = "FA" },
            ["encryption"] = new JsonObject
            {
                ["encryptedSymmetricKey"] = Convert.ToBase64String(rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA256)),
                ["initializationVector"] = Convert.ToBase64String(iv)
            }
        }, session.AccessToken, ct);
        return new(Required<string>(opened["referenceNumber"], "sessions/online"), key, iv);
    }

    public async Task<string> SendInvoice(KsefSession session, KsefSendingSession sending, byte[] invoice, CancellationToken ct)
    {
        using var aes = Aes.Create();
        aes.Key = sending.Key;
        var encrypted = aes.EncryptCbc(invoice, sending.Iv, PaddingMode.PKCS7);
        var sent = await Send<JsonObject>(Http(session.Environment), HttpMethod.Post, $"sessions/online/{Uri.EscapeDataString(sending.Reference)}/invoices", new JsonObject
        {
            ["invoiceHash"] = KsefSending.Hash(invoice),
            ["invoiceSize"] = invoice.Length,
            ["encryptedInvoiceHash"] = KsefSending.Hash(encrypted),
            ["encryptedInvoiceSize"] = encrypted.Length,
            ["encryptedInvoiceContent"] = Convert.ToBase64String(encrypted),
            ["offlineMode"] = false
        }, session.AccessToken, ct);
        return Required<string>(sent["referenceNumber"], "sessions/online/invoices");
    }

    public Task CloseSession(KsefSession session, string sessionReference, CancellationToken ct) =>
        SendRaw(Http(session.Environment), HttpMethod.Post, $"sessions/online/{Uri.EscapeDataString(sessionReference)}/close", null, session.AccessToken, ct);

    public async Task<KsefInvoiceState> InvoiceState(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct) =>
        State(await Send<JsonObject>(Http(session.Environment), HttpMethod.Get, $"sessions/{Uri.EscapeDataString(sessionReference)}/invoices/{Uri.EscapeDataString(invoiceReference)}",
            null, session.AccessToken, ct));

    public async Task<KsefInvoiceState?> FindInSession(KsefSession session, string sessionReference, string hash, CancellationToken ct)
    {
        // Sesja VATowca ma najwyżej KsefSending.MaxBatch faktur — mieszczą się na jednej stronie.
        var page = await Send<JsonObject>(Http(session.Environment), HttpMethod.Get, $"sessions/{Uri.EscapeDataString(sessionReference)}/invoices?pageSize=1000", null, session.AccessToken, ct);
        return (page["invoices"] as JsonArray ?? []).OfType<JsonObject>().Select(State).FirstOrDefault(x => x.Hash == hash);
    }

    public async Task<IReadOnlyList<KsefFoundInvoice>> FindSales(KsefSession session, string invoiceNumber, DateTimeOffset from, CancellationToken ct)
    {
        var page = await Send<JsonObject>(Http(session.Environment), HttpMethod.Post, "invoices/query/metadata?pageOffset=0&pageSize=50", new JsonObject
        {
            ["subjectType"] = KsefSync.SubjectType(KsefRoles.Seller),
            ["dateRange"] = new JsonObject { ["dateType"] = "Invoicing", ["from"] = Iso(from) },
            ["invoiceNumber"] = invoiceNumber
        }, session.AccessToken, ct);
        return [.. (page["invoices"] as JsonArray ?? throw new KsefException("ksef_response", "KSeF zwrócił nieprawidłową odpowiedź.", true)).OfType<JsonObject>()
            .Select(x => new KsefFoundInvoice(Required<string>(x["ksefNumber"], "invoices/query/metadata"), (string?)x["invoiceHash"], Date(x["acquisitionDate"])))];
    }

    public Task<byte[]> Upo(KsefSession session, string sessionReference, string invoiceReference, CancellationToken ct) =>
        SendRaw(Http(session.Environment), HttpMethod.Get, $"sessions/{Uri.EscapeDataString(sessionReference)}/invoices/{Uri.EscapeDataString(invoiceReference)}/upo", null, session.AccessToken, ct);

    private static KsefInvoiceState State(JsonObject x) => new(Required<string>(x["referenceNumber"], "sessions/invoices"), Required<int>(x["status"]?["code"], "sessions/invoices"),
        Description(x["status"]), (string?)x["ksefNumber"], Date(x["acquisitionDate"]), (string?)x["invoiceHash"], (string?)x["status"]?["extensions"]?["originalKsefNumber"]);
}
