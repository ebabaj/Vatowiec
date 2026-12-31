using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-072: wiersz tabeli deklaracji (TableCatalog.Declarations).
public sealed record DeclarationRow(DeclarationResponse Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "DocumentNumber" => Item.DocumentNumber,
        "FormCode" => Item.FormCode,
        "Period" => PeriodText,
        // VAT-UEK ma w pliku cel „1” jak VAT-UE, a jest korektą.
        "Purpose" => Item.FormCode == EuSummaryForms.Correction ? VatRegisterText.Purpose(2) : Item.Purpose is null ? null : JpkLedgerText.Purpose(Item.Purpose),
        "PeriodFrom" => Item.PeriodFrom,
        "PeriodTo" => Item.PeriodTo,
        "IsOnDemand" => Item.IsOnDemand,
        "CaseNumber" => Item.CaseNumber,
        "Status" => DeclarationStatuses.Label(Item.Status),
        "ReferenceNumber" => Item.ReferenceNumber,
        "SentAtUtc" => Item.SentAtUtc,
        "UpoReceiptDate" => Item.UpoReceiptDate,
        "Upo" => Upo,
        "TaxDue" => Item.TaxDue,
        "CarryForward" => Item.CarryForward,
        "Surplus" => Item.Surplus,
        "PreviousSurplus" => Item.PreviousSurplus,
        "FileName" => Item.FileName,
        "FilePath" => Item.FilePath,
        "ComputerName" => Item.ComputerName,
        "FileSha256" => Item.FileSha256,
        "FileCreatedAt" => Item.FileCreatedAt,
        "IsExternal" => Item.IsExternal,
        "UpoReferenceNumber" => Item.UpoReferenceNumber,
        "UpoDocumentHash" => Item.UpoDocumentHash,
        "UpoTaxOfficeCode" => Item.UpoTaxOfficeCode,
        "TaxOfficeCode" => Item.TaxOfficeCode,
        "TaxId" => Item.TaxId,
        "SystemName" => Item.SystemName,
        "CreatedByName" => Item.CreatedByName,
        "Notes" => Item.Notes,
        "Gateway" => Gateway,
        "GatewayCheckedAtUtc" => Item.GatewayCheckedAtUtc,
        _ => null
    };

    // ADR-088/089: wszystkie pliki oprócz JPK_V7 mają okres „od–do”, JPK_V7 — miesiąc.
    // ADR-096: VAT-UE i VAT-UEK wysyła się poza programem, przez inną bramkę niż JPK.
    // ADR-103: tak samo zeznania roczne.
    public bool IsEDeclaration => EDeclarationForms.IsKnown(Item.FormCode);
    public bool IsLedger => Item.FormCode is not ("JPK_V7M" or "JPK_V7K");
    public string? PeriodText => TaxReturnForms.IsKnown(Item.FormCode) && Item.Period is { } annual ? $"{annual / 100}" : Item is { PeriodFrom: { } from, PeriodTo: { } to } && IsLedger
        ? from is { Month: 1, Day: 1 } && to is { Month: 12, Day: 31 } ? $"{to.Year}" : $"{from:dd.MM}–{to:dd.MM.yyyy}"
        : Item.Period is { } p ? VatRegisterText.Period(p) : null;

    // ADR-074: kod i opis z bramki JPK; bez kodu — informacja, że program sprawdzi sam.
    public string? Gateway => Item.GatewayStatusCode is { } code ? $"{code} — {Item.GatewayStatusText}"
        : Item.ReferenceNumber is not null && Item.UpoFileName is null && !IsEDeclaration ? "czeka na sprawdzenie" : null;

    public string? Upo => (Item.UpoFileName, Item.UpoPdfFileName) switch
    {
        (not null, not null) => "XML, PDF",
        (not null, null) => "XML",
        (null, not null) => "PDF",
        _ => null
    };

    // Wartość pola tak, jak porównuje ją serwer (DeclarationService.FieldText): kody statusu, daty ISO 8601.
    public string? Seen(string field) => field switch
    {
        DeclarationFields.Status => Item.Status,
        DeclarationFields.ReferenceNumber => Item.ReferenceNumber,
        DeclarationFields.SentAt => Item.SentAtUtc?.ToString("O", CultureInfo.InvariantCulture),
        DeclarationFields.UpoReceiptDate => Item.UpoReceiptDate?.ToString("O", CultureInfo.InvariantCulture),
        DeclarationFields.UpoReferenceNumber => Item.UpoReferenceNumber,
        DeclarationFields.UpoDocumentHash => Item.UpoDocumentHash,
        DeclarationFields.UpoTaxOfficeCode => Item.UpoTaxOfficeCode,
        DeclarationFields.DocumentNumber => Item.DocumentNumber,
        DeclarationFields.Notes => Item.Notes,
        DeclarationFields.FilePath => Item.FilePath,
        DeclarationFields.CaseNumber => Item.CaseNumber,
        DeclarationFields.ComputerName => Item.ComputerName,
        _ => null
    };

    public bool IsSent => Item.Status != DeclarationStatuses.Created;
    public override string ToString() => Item.DocumentNumber ?? Item.FileName ?? $"Deklaracja {Item.Id}";
}

// Wynik usunięcia plików niewysłanej deklaracji z dysku: usunięte ścieżki i nazwa pliku, którego nie udało się usunąć.
public sealed record LocalFilesRemoval(IReadOnlyList<string> Removed, string? Failed);

// ADR-072/073: RAPORTY → Deklaracje. Pliki deklaracji zapisuje program w Dokumenty\[Firma]\Raporty\JPK (ReportFolders),
// kopię trzyma baza plików roku na serwerze. Podgląd HTML — JpkViewer (osobny program właściciela).
public sealed class DeclarationsViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null) : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "Declarations";
    // Baza plików roku powstaje w usłudze Operations zwykle w kilka sekund: tyle prób z przerwą.
    public static TimeSpan PendingDelay { get; set; } = TimeSpan.FromSeconds(3);
    public const int PendingAttempts = 20;

    private DeclarationRow[] all = [];
    private DeclarationRow[] rows = [];
    private DeclarationRow? selected;
    private DeclarationSubmissionViewModel? submission;
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanEdit => canEdit;
    public DeclarationRow[] Rows => rows;
    public DeclarationRow? Selected { get => selected; set { selected = value; if (submission is not null && submission.Declaration.Id != value?.Item.Id) submission = null; ChangedAll(); } }
    public bool HasSelection => selected is not null;
    public bool CanAttachUpo => canEdit && selected is not null;
    public bool CanDelete => canEdit && selected is { IsSent: false };
    public bool CanOpenFile => selected?.Item.FileName is not null || selected?.Item.FileAvailable == true;
    public bool CanOpenUpo => selected?.Item.UpoPdfFileName is not null || selected?.Item.UpoFileName is not null;
    // ADR-076: wysyłka do bramki MF — deklaracja z plikiem w bazie plików; prawo i blokady sprawdza serwer (panel je pokazuje).
    public bool CanPay => selected is { IsLedger: false, IsEDeclaration: false, Item: { Period: not null, TaxDue: > 0 } };
    public bool CanOpenSubmission => selected is { IsEDeclaration: false, Item.FileAvailable: true };
    public DeclarationSubmissionViewModel? Submission => submission;
    public bool HasSubmission => submission is not null;
    public string Folder => ReportFolders.For(companyName, selected?.Item.FormCode);
    // ADR-079 §10: pod tabelą tylko stan pustej listy; liczba wierszy — na pasku stanu okna.
    public string Status => all.Length == 0 ? "Brak deklaracji." : "";
    public string CountText => TableCounts.Text("Deklaracje", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => TableCounts.Hint("Deklaracje", "firmy", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);
    public string[] EditableColumns => !canEdit ? [] :
        ["DocumentNumber", "Status", "ReferenceNumber", "SentAtUtc", "UpoReceiptDate", "UpoReferenceNumber", "UpoDocumentHash",
         "UpoTaxOfficeCode", "FilePath", "ComputerName", "Notes", "CaseNumber"];
    public string SelectedSummary => selected?.Item is not { } x ? "" : string.Join(" · ", new[]
    {
        x.DocumentNumber, x.FormCode + (x.FormVariant is { } v ? $" ({v})" : ""), selected.PeriodText, x.IsOnDemand ? "na żądanie" + (x.CaseNumber is { } sign ? $" ({sign})" : "") : null,
        DeclarationStatuses.Label(x.Status), x.FilePath ?? x.FileName, x.FileSha256 is { } sha ? "SHA-256 " + sha : null
    }.Where(s => !string.IsNullOrEmpty(s)));

    public Task Load() => run(Read);
    public Task Refresh() => run(Read);

    private async Task Read() => Accept(await api.Declarations(companyId));

    private void Accept(IEnumerable<DeclarationResponse> items)
    {
        var id = selected?.Item.Id;
        all = [.. items.Select(x => new DeclarationRow(x))];
        rows = LocalTable.Apply(all, TableCatalog.Declarations, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        selected = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
    }

    private void Replace(DeclarationResponse item)
    {
        all = [.. all.Where(x => x.Item.Id != item.Id), new DeclarationRow(item)];
        rows = LocalTable.Apply(all, TableCatalog.Declarations, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        selected = all.First(x => x.Item.Id == item.Id);
        ChangedAll();
    }

    public Task Arrange()
    {
        rows = LocalTable.Apply(all, TableCatalog.Declarations, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.Declarations, column, others, search, (row, id) => row.Cell(id));

    // ADR-072 §2.4: deklaracja z pliku XML — kopia w Raporty\JPK (gdy plik leży gdzie indziej), zapis w bazie, podgląd HTML.
    public Task AddFromFile(string fileName, byte[] content, string? sourcePath, bool isExternal) => !canEdit ? Task.CompletedTask : run(async () =>
    {
        var path = await Place(fileName, content, sourcePath);
        var request = new DeclarationAddRequest(Guid.NewGuid(), Path.GetFileName(path), Convert.ToBase64String(content), path,
            Environment.MachineName, isExternal, null, null, null);
        var added = await GeneratedJpk.Pending(() => api.AddDeclaration(companyId, request), report);
        // JpkViewer zna tylko JPK_V7 — pozostałych plików nie próbujemy nim otwierać.
        var readable = !new DeclarationRow(added).IsLedger;
        var html = readable ? await JpkViewerRunner.Render(companyName, path) : null;
        await Read();
        selected = all.FirstOrDefault(x => x.Item.Id == added.Id);
        ChangedAll();
        report($"Dodano deklarację {added.DocumentNumber} ({path})." + (!readable ? "" : html is null
            ? JpkViewerRunner.Executable() is null ? " Podglądu HTML nie utworzono: brak programu JpkViewer." : " Podglądu HTML nie udało się utworzyć."
            : " Zapisano też podgląd HTML."));
    });

    // Dołączenie UPO (XML albo PDF): kopia obok pliku deklaracji jako <nazwa>_UPO.xml/.pdf i zapis w bazie plików.
    public Task AttachUpo(string fileName, byte[] content) => selected is not { } row || !canEdit ? Task.CompletedTask : run(async () =>
    {
        var pdf = string.Equals(Path.GetExtension(fileName), ".pdf", StringComparison.OrdinalIgnoreCase);
        var target = UpoPath(row.Item, pdf);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        target = await GeneratedJpk.SaveBeside(target, content);
        var updated = await GeneratedJpk.Pending(() => api.AttachDeclarationUpo(companyId, row.Item.Id,
            new DeclarationUpoRequest(pdf ? DeclarationFileKinds.UpoPdf : DeclarationFileKinds.UpoXml, Path.GetFileName(target), Convert.ToBase64String(content), row.Item.RowVersion)), report);
        Replace(updated);
        report($"Dołączono UPO ({(pdf ? "PDF" : "XML")}) do deklaracji {updated.DocumentNumber}: {target}.");
    });

    // Otwarcie pliku deklaracji albo UPO: z dysku, a gdy go tu nie ma — z bazy plików do katalogu Raporty\JPK.
    public Task Open(string kind) => selected is not { } row ? Task.CompletedTask : run(() => OpenFile(row, kind));

    private async Task OpenFile(DeclarationRow row, string kind)
    {
        var local = await Ensure(row, kind);
        Shell(kind == DeclarationFileKinds.Xml && !row.IsLedger && await JpkViewerRunner.Render(companyName, local) is { } html ? html : local);
    }

    // Plik deklaracji albo UPO na dysku: istniejący o treści zapisanej w bazie albo pobrany z bazy plików (bez otwierania).
    // Sama nazwa nie wystarcza — dwie firmy mogą mieć ten sam katalog, a plik mógł zostać zmieniony poza programem.
    private async Task<string> Ensure(DeclarationRow row, string kind)
    {
        if (kind == DeclarationFileKinds.Xml && LocalXml(row.Item) is { } own) return own;
        var (path, sha) = kind switch
        {
            DeclarationFileKinds.Xml => (Path.Combine(FolderOf(row.Item), DeclarationFileNames.Safe(row.Item.FileName, DeclarationFileNames.Xml, $"{row.Item.Id}")), row.Item.FileSha256),
            DeclarationFileKinds.UpoPdf => (UpoPath(row.Item, true), row.Item.UpoPdfSha256),
            _ => (UpoPath(row.Item, false), row.Item.UpoSha256)
        };
        if (GeneratedJpk.Existing(path, sha) is { } existing) return existing;
        var file = await api.DeclarationFile(companyId, row.Item.Id, kind);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var local = await GeneratedJpk.SaveBeside(path, Convert.FromBase64String(file.ContentBase64));
        report($"Pobrano plik z bazy: {local}.");
        return local;
    }

    // UPO do czytania: dołączony PDF, a bez niego wizualizacja w układzie poświadczenia MF, zapisana jako PDF (ADR-111; tworzy ją API z UPO XML,
    // zapisywana w katalogu podglądów i odświeżana przy każdym otwarciu). Plik, którego nie da się odczytać jako UPO — otwiera się XML.
    // UPO XML (dowód z podpisem MF) zawsze trafia obok deklaracji, także gdy oglądamy PDF.
    public Task OpenUpo()
    {
        if (selected is not { } row) return Task.CompletedTask;
        if (row.Item.UpoFileName is null) return Open(DeclarationFileKinds.UpoPdf);
        if (row.Item.UpoPdfFileName is not null)
            return run(async () =>
            {
                await Ensure(row, DeclarationFileKinds.UpoXml);
                await OpenFile(row, DeclarationFileKinds.UpoPdf);
            });
        var item = row.Item;
        return run(async () =>
        {
            var xml = await Ensure(row, DeclarationFileKinds.UpoXml);
            DeclarationFileResponse file;
            try { file = await api.DeclarationFile(companyId, item.Id, DeclarationFileKinds.UpoHtml); }
            catch (ApiException error) when (error.Code == "upo_unreadable")
            {
                report(error.Message + " Otwieram plik XML.");
                await OpenFile(row, DeclarationFileKinds.UpoXml);
                return;
            }
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(xml)));
            var shown = await PrintFiles.Save(JpkPreviews.BasePathOf(companyName, xml, sha), System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(file.ContentBase64)));
            if (shown.Warning.Length > 0) report("Podgląd UPO: " + shown.Path + "." + shown.Warning);
            Shell(shown.Path);
        });
    }

    public void OpenFolder() => Shell(ReportFolders.EnsureFor(companyName, selected?.Item.FormCode));

    public Task OpenSubmission()
    {
        if (selected is not { } row || !CanOpenSubmission) return Task.CompletedTask;
        submission = new DeclarationSubmissionViewModel(api, companyId, companyName, row.Item, run, report);
        ChangedAll();
        return submission.Load();
    }

    public void CloseSubmission() { submission = null; ChangedAll(); }

    public Task Delete() => selected is not { } row || !CanDelete ? Task.CompletedTask : run(async () =>
    {
        await api.DeleteDeclaration(companyId, row.Item.Id, row.Item.RowVersion);
        var files = RemoveLocalFiles(row.Item, companyName);
        selected = null;
        await Read();
        report($"Usunięto niewysłaną deklarację {row.Item.DocumentNumber}." + FilesText(files));
    });

    public static string FilesText(LocalFilesRemoval files) =>
        (files.Removed.Count == 0 ? "" : $" Usunięto z dysku: {string.Join(", ", files.Removed.Select(Path.GetFileName))}.")
        + (files.Failed is { } failed ? $" Nie udało się usunąć pliku {failed} (może jest otwarty w innym programie)." : "");

    // Usunięcie niewysłanej deklaracji kasuje jej plik XML — wyłącznie w katalogu raportów firmy (Dokumenty\[Firma]\Raporty\JPK)
    // i wyłącznie o skrócie SHA-256 tej deklaracji — oraz jej podgląd z katalogu podglądów (nazwa ze skrótem deklaracji).
    // Plik spoza katalogu, o innej treści i każdy HTML obok XML zostaje. Kopia w bazie plików na serwerze jest niezmienna (ADR-073).
    public static LocalFilesRemoval RemoveLocalFiles(DeclarationResponse item, string companyName)
    {
        var folder = Path.GetFullPath(ReportFolders.For(companyName, item.FormCode)).TrimEnd('\\');
        var xml = Path.GetFullPath(item.FilePath ?? Path.Combine(folder, item.FileName ?? ""));
        if (item.FileSha256 is not { } sha) return new([], null);
        var own = string.Equals(Path.GetDirectoryName(xml)?.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Path.GetExtension(xml), ".xml", StringComparison.OrdinalIgnoreCase);
        var removed = new List<string>();
        var current = xml;
        try
        {
            if (own && File.Exists(xml) && string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(xml))), sha, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(xml);
                removed.Add(xml);
            }
            foreach (var preview in JpkPreviews.Existing(companyName, sha))
            {
                current = preview;
                File.Delete(preview);
                removed.Add(preview);
            }
            return new(removed, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new(removed, Path.GetFileName(current));
        }
    }

    // Edycja w komórce (ADR-057): zapis jednego pola; konflikt tylko, gdy ktoś zmienił to samo pole.
    private readonly CellEdits edits = new(run, report);
    // Pytanie serwera przed zmianą numeru referencyjnego deklaracji z dołączonym UPO.
    public Func<string, Task<bool>>? Confirm { get; init; }
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(DeclarationRow row, string column, string? text) => !canEdit || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        var before = TableFilters.Canonical(row.Cell(column)) ?? "";
        if ((text ?? "").Trim() == before) return;
        if (await DocumentQuestions.Ask(x => api.WriteDeclarationField(companyId, row.Item.Id, new DeclarationFieldRequest(column, text, row.Seen(column), x)), Confirm) is not { } updated)
        {
            report("Nic nie zmieniono — numer referencyjny i dołączone UPO zostają.");
            return;
        }
        Replace(updated);
        report("Zapisano zmianę deklaracji.");
    });

    // Plik spoza katalogu raportów trafia do Raporty\JPK (bez nadpisywania innego pliku o tej samej nazwie).
    private async Task<string> Place(string fileName, byte[] content, string? sourcePath)
    {
        var form = EDeclarationForm(content);
        var folder = ReportFolders.EnsureFor(companyName, form);
        if (sourcePath is not null && DeclarationFileNames.IsXmlPath(sourcePath) && InFolder(sourcePath, form)) return Path.GetFullPath(sourcePath);
        return await GeneratedJpk.SaveBeside(Path.Combine(folder, DeclarationFileNames.Safe(fileName, DeclarationFileNames.Xml, "deklaracja")), content);
    }

    // Nazwy i ścieżki z tabeli deklaracji mógł wpisać inny użytkownik, więc program ich nie używa wprost: nazwa jest oczyszczona,
    // rozszerzenie wynika z rodzaju pliku, a katalogiem jest Raporty\JPK albo miejsce sprawdzonego pliku deklaracji.
    private string UpoPath(DeclarationResponse item, bool pdf)
    {
        var extension = pdf ? DeclarationFileNames.Pdf : DeclarationFileNames.Xml;
        var baseName = Path.GetFileNameWithoutExtension(DeclarationFileNames.Safe(item.FilePath ?? item.FileName, DeclarationFileNames.Xml, $"deklaracja_{item.Id}"));
        var directory = LocalXml(item) is { } xml ? Path.GetDirectoryName(xml)! : FolderOf(item);
        return Path.Combine(directory, (pdf ? item.UpoPdfFileName : item.UpoFileName) is { } name
            ? DeclarationFileNames.Safe(name, extension, baseName + "_UPO") : baseName + "_UPO" + extension);
    }

    // Informacja VAT-UE i zeznanie roczne mają korzeń „Deklaracja”, pliki JPK — „JPK”. Treść sprawdza serwer; tu chodzi tylko o katalog.
    private static string? EDeclarationForm(byte[] content)
    {
        try
        {
            using var reader = System.Xml.XmlReader.Create(new MemoryStream(content), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
            if (reader.MoveToContent() != System.Xml.XmlNodeType.Element || reader.LocalName != "Deklaracja") return null;
            while (reader.Read())
                if (reader is { NodeType: System.Xml.XmlNodeType.Element, LocalName: "KodFormularza" })
                    return reader.GetAttribute("kodSystemowy")?.StartsWith("PIT", StringComparison.Ordinal) == true ? TaxReturnForms.Scale : EuSummaryForms.Summary;
            return EuSummaryForms.Summary;
        }
        catch (System.Xml.XmlException) { return null; }
    }

    private string FolderOf(DeclarationResponse item) => ReportFolders.For(companyName, item.FormCode);

    private bool InFolder(string path, string? form) => string.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd('\\'),
        Path.GetFullPath(ReportFolders.For(companyName, form)).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // Plik ze ścieżki deklaracji: z katalogu Raporty\JPK, a z innego miejsca tylko na dysku tego komputera, zawsze o treści
    // deklaracji (SHA-256). Ścieżki sieciowej spoza katalogu raportów program nawet nie sprawdza.
    private string? LocalXml(DeclarationResponse item)
    {
        if (item.FilePath is not { } path || !DeclarationFileNames.IsXmlPath(path)) return null;
        try
        {
            if (InFolder(path, item.FormCode)) return GeneratedJpk.Existing(path, item.FileSha256);
            return DeclarationFileNames.IsLocal(path) && item.FileSha256 is { } sha && GeneratedJpk.Existing(path, sha) == path ? path : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    // Testy podmieniają otwieranie plików (bez uruchamiania przeglądarki).
    public static readonly AsyncLocal<Action<string>?> LauncherForTests = new();

    // Otwierane są wyłącznie katalogi oraz pliki XML, HTML i PDF.
    private static void Shell(string path)
    {
        if (!Directory.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is not (".xml" or ".html" or ".pdf")) return;
        Launch(path);
    }

    internal static void Launch(string path)
    {
        if (LauncherForTests.Value is { } launch) { launch(path); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
