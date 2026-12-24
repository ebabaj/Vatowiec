using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-076: wiersz historii wysyłek deklaracji.
public sealed record DeclarationSubmissionRow(DeclarationSubmissionResponse Item)
{
    public string Text => string.Join(" · ", new[]
    {
        Item.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DeclarationGatewayEnvironments.Label(Item.Environment),
        DeclarationSubmissionMethods.Label(Item.Method),
        DeclarationSubmissionStatuses.Label(Item.Status),
        Item.ReferenceNumber is { } r ? "nr " + r : null,
        Item.GatewayStatusCode is { } code ? $"bramka: {code} — {Item.GatewayStatusText}" : null,
        Item.SignerName is { } signer ? "podpisał(a): " + signer + (Item.SignatureVerified == false ? " (podpisu nie sprawdzono)" : "") : null,
        Item.CreatedByName
    }.Where(x => !string.IsNullOrEmpty(x)));
    public string? Error => Item.Error;
    public bool HasError => !string.IsNullOrEmpty(Item.Error);
}

// ADR-076: RAPORTY → Deklaracje → „Wyślij do MF…”. Wysyłkę wykonuje usługa VATowiec Operations; program zleca ją,
// zapisuje plik metadanych do podpisu (Raporty\JPK), przyjmuje podpisany plik i pokazuje stan. Bez odświeżania w tle (ADR-057).
public sealed class DeclarationSubmissionViewModel(IVatowiecApiClient api, Guid companyId, string companyName, DeclarationResponse declaration,
    Func<Func<Task>, Task> run, Action<string> report) : INotifyPropertyChanged
{
    // Strona gov.pl do podpisania pliku JPK profilem zaufanym (podpis w przeglądarce, plik wraca do pobrania).
    public const string TrustedProfileUrl = "https://www.gov.pl/web/gov/podpisz-jpkvat-z-deklaracja-profilem-zaufanym";
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    private DeclarationSubmissionOptionsResponse? options;
    private bool useAuthData;
    private string amount = "";
    private bool confirmProduction;
    private string abandonNote = "";
    private bool abandonConfirmed;
    public event PropertyChangedEventHandler? PropertyChanged;

    public DeclarationResponse Declaration => declaration;
    public string Title => "Wysyłka do bramki MF — " + (declaration.DocumentNumber ?? declaration.FileName ?? $"deklaracja {declaration.Id}");
    public bool IsLoaded => options is not null;
    public bool IsProduction => options?.Environment == DeclarationGatewayEnvironments.Production;
    public bool IsTest => options?.Environment == DeclarationGatewayEnvironments.Test;
    public string EnvironmentText => options is null ? "" : IsProduction
        ? "Bramka PRODUKCJA — wysłana deklaracja zostanie złożona w urzędzie skarbowym."
        : "Bramka TEST — próba wysyłki: deklaracja nie zostanie złożona, a jej status w tabeli się nie zmieni. Środowisko zmienia administrator instalacji (Ustawienia instalacji → Integracje zewnętrzne).";
    public string? Blocking => options?.Blocking;
    public bool HasBlocking => !string.IsNullOrEmpty(Blocking);

    // Dane autoryzujące: tylko osoba fizyczna z kompletem danych właściciela (kontrahent 0).
    public bool AuthDataAvailable => options is { IsNaturalPerson: true, AuthDataProblems.Length: 0 };
    public string AuthDataProblems => options is null ? "" : string.Join(" ", options.AuthDataProblems);
    public bool HasAuthDataProblems => options is { AuthDataProblems.Length: > 0 };
    public string AuthDataPerson => options is null || !options.IsNaturalPerson ? "" :
        $"NIP {options.TaxId}, {options.FirstName} {options.LastName}, ur. {options.BirthDate:yyyy-MM-dd}";
    public bool UseSignature { get => !useAuthData; set { if (value) UseAuthData = false; } }
    public bool UseAuthData
    {
        get => useAuthData;
        set { useAuthData = value && AuthDataAvailable; ChangedAll(); }
    }
    public string AmountLabel => options is null ? "" : $"Kwota przychodu z zeznania za {options.AuthorizationYear} r. (zł)";
    public string Amount { get => amount; set { amount = value ?? ""; ChangedAll(); } }
    public bool ConfirmProduction { get => confirmProduction; set { confirmProduction = value; ChangedAll(); } }
    public bool CanCreate => options is { CanSubmit: true } && (!useAuthData || ParseAmount(amount) is not null) && (!IsProduction || confirmProduction);

    public DeclarationSubmissionRow[] Submissions => options is null ? [] : [.. options.Submissions.Select(x => new DeclarationSubmissionRow(x))];
    public bool HasSubmissions => Submissions.Length > 0;
    // Bieżąca (czynna) wysyłka — działania panelu dotyczą jej.
    public DeclarationSubmissionResponse? Current => options?.Submissions.FirstOrDefault(x => DeclarationSubmissionStatuses.IsActive(x.Status));
    public bool CanSign => Current?.Status == DeclarationSubmissionStatuses.ToSign && options is { CanSubmit: true };
    public bool CanCancel => Current?.Status is DeclarationSubmissionStatuses.ToSign or DeclarationSubmissionStatuses.Ready && options is { CanSubmit: true };
    public string CurrentText => Current is not { } c ? "" : c.Status switch
    {
        DeclarationSubmissionStatuses.ToSign => "Plik metadanych czeka na podpis. Zapisz go, podpisz profilem zaufanym na stronie gov.pl albo podpisem kwalifikowanym "
            + "w programie dostawcy podpisu (format XAdES, podpis otaczający albo otoczony — nie zewnętrzny), a potem wskaż podpisany plik.",
        DeclarationSubmissionStatuses.Ready => "Wysyłka czeka na usługę VATowca — plik trafi do bramki MF w ciągu kilkunastu sekund. Odśwież, żeby zobaczyć wynik.",
        DeclarationSubmissionStatuses.Sending => IsUnresolved
            ? "Wynik tej wysyłki nie jest ustalony — usługa VATowca sprawdza go co godzinę i nie otworzy nowej sesji, żeby nie złożyć deklaracji dwa razy. "
                + "Jeżeli ustalisz poza programem, że deklaracja nie dotarła do MF, zakończ wysyłkę jako niewysłaną i zleć nową."
            : "Usługa VATowca przesyła plik do bramki MF. Odśwież za chwilę.",
        _ => ""
    };

    public Task Load() => run(Read);

    private async Task Read()
    {
        options = await api.DeclarationSubmissionOptions(companyId, declaration.Id);
        if (!AuthDataAvailable) useAuthData = false;
        if (amount.Length == 0 && options.RememberedAmount is { } remembered) amount = remembered.ToString("N2", Polish);
        ChangedAll();
    }

    public Task Create() => !CanCreate ? Task.CompletedTask : run(async () =>
    {
        var created = await api.CreateDeclarationSubmission(companyId, declaration.Id, new DeclarationSubmissionRequest(Guid.NewGuid(),
            useAuthData ? DeclarationSubmissionMethods.AuthData : DeclarationSubmissionMethods.Signature, useAuthData ? ParseAmount(amount) : null,
            IsProduction && confirmProduction));
        confirmProduction = false;
        await Read();
        if (created.Status == DeclarationSubmissionStatuses.ToSign)
        {
            var path = await SaveForSigning(created);
            report($"Zapisano plik metadanych do podpisu: {path}. Podpisz go i wskaż podpisany plik.");
        }
        else report("Zlecono wysyłkę deklaracji do bramki MF (" + DeclarationGatewayEnvironments.Label(created.Environment) + ").");
    });

    // Plik metadanych do podpisu — bajt w bajt z serwera, w katalogu raportów firmy (Raporty\JPK).
    public Task SaveAgain() => Current is not { Status: DeclarationSubmissionStatuses.ToSign } current ? Task.CompletedTask : run(async () =>
        report($"Zapisano plik metadanych do podpisu: {await SaveForSigning(current)}."));

    private async Task<string> SaveForSigning(DeclarationSubmissionResponse submission)
    {
        var file = await api.DeclarationSubmissionInitUpload(companyId, submission.Id);
        var folder = ReportFolders.EnsureJpk(companyName);
        var path = Path.Combine(folder, DeclarationFileNames.Safe(file.FileName, DeclarationFileNames.Xml, "JPK_metadane_do_podpisu"));
        await File.WriteAllBytesAsync(path, Convert.FromBase64String(file.ContentBase64));
        LastSavedPath = path;
        Changed(nameof(LastSavedPath));
        return path;
    }

    public string? LastSavedPath { get; private set; }

    public void OpenSigningPage() => Shell(TrustedProfileUrl);
    public void OpenFolder() => Shell(ReportFolders.EnsureJpk(companyName));

    public Task Sign(string fileName, byte[] content) => Current is not { Status: DeclarationSubmissionStatuses.ToSign } current ? Task.CompletedTask : run(async () =>
    {
        var signed = await api.SignDeclarationSubmission(companyId, current.Id, new DeclarationSignedRequest(fileName, Convert.ToBase64String(content), current.RowVersion));
        await Read();
        report("Przyjęto podpisany plik metadanych" + (signed.SignerName is { } who ? $" (podpisał(a): {who})" : "") + ". Wysyłkę wykona usługa VATowca — odśwież za chwilę.");
    });

    public Task Cancel() => !CanCancel || Current is not { } current ? Task.CompletedTask : run(async () =>
    {
        await api.CancelDeclarationSubmission(companyId, current.Id, new DeclarationSubmissionCancelRequest(current.RowVersion));
        await Read();
        report("Anulowano wysyłkę.");
    });

    // Stabilizacja 2: przerwana wysyłka z numerem sesji, której stanu bramka nie potwierdza (opis błędu przy wysyłce w toku).
    // Przed wygaśnięciem sesji MF usługa może jeszcze dokończyć wysyłkę; serwer sprawdza to ponownie (i czy usługa jej właśnie nie sprawdza).
    public bool IsUnresolved => Current is { Status: DeclarationSubmissionStatuses.Sending, ReferenceNumber: not null, Error.Length: > 0 } c &&
        (c.SessionExpiresAtUtc is not { } expires || expires <= DateTimeOffset.UtcNow);
    public bool CanAbandonSubmission => IsUnresolved && options is { CanSubmit: true };
    public string AbandonNote { get => abandonNote; set { abandonNote = value ?? ""; ChangedAll(); } }
    public bool AbandonConfirmed { get => abandonConfirmed; set { abandonConfirmed = value; ChangedAll(); } }
    public bool CanAbandon => CanAbandonSubmission && abandonConfirmed && abandonNote.Trim().Length > 0;

    public Task Abandon() => !CanAbandon || Current is not { } current ? Task.CompletedTask : run(async () =>
    {
        await api.AbandonDeclarationSubmission(companyId, current.Id, new DeclarationSubmissionAbandonRequest(current.RowVersion, abandonNote.Trim()));
        (abandonNote, abandonConfirmed) = ("", false);
        await Read();
        report("Zakończono wysyłkę jako niewysłaną. Możesz zlecić nową wysyłkę deklaracji.");
    });

    public Task Refresh() => run(Read);

    // Kwota w złotych: spacje i kropki tysięcy, przecinek albo kropka dziesiętna; ujemna — nieprawidłowa.
    public static decimal? ParseAmount(string? text)
    {
        var value = UserNumbers.WithoutDigitSpaces(text ?? "").Trim();
        if (value.Length == 0) return null;
        if (value.Contains(',', StringComparison.Ordinal)) value = value.Replace(".", "", StringComparison.Ordinal).Replace(',', '.');
        return decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) && result >= 0 ? result : null;
    }

    // Testy podmieniają otwieranie stron i folderów (bez uruchamiania przeglądarki).
    public static readonly AsyncLocal<Action<string>?> LauncherForTests = new();

    private static void Shell(string target)
    {
        if (LauncherForTests.Value is { } launch) { launch(target); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Win32Exception) { }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
