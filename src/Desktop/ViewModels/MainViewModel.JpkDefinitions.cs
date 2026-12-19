using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-089 §4: nawigacja i operacje ekranu Ustawienia instalacji → Pliki JPK (logika w JpkDefinitionsViewModel). Ekran działa także bez otwartej firmy.
public sealed partial class MainViewModel
{
    private JpkDefinitionsViewModel? jpkDefinitions;
    public JpkDefinitionsViewModel? JpkDefinitions => jpkDefinitions;
    public bool IsJpkDefinitionsScreen => session != null && screen == ActiveScreen.JpkDefinitions;
    public string JpkDefinitionTableId => jpkDefinitions?.TableId ?? JpkDefinitionsViewModel.Tables[0];
    public TableViewResponse JpkDefinitionTableView => View(JpkDefinitionTableId);
    public TableColumn[] JpkDefinitionTableColumns => Visible(JpkDefinitionTableView);
    public TableSort[] JpkDefinitionSort => SortOf(JpkDefinitionTableId);
    public TableFilter[] JpkDefinitionFilters => FiltersOf(JpkDefinitionTableId);
    private static bool IsJpkDefinitionTable(string tableId) => JpkDefinitionsViewModel.Tables.Contains(tableId);

    public async Task OpenJpkDefinitions()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return;
        Show(ActiveScreen.JpkDefinitions);
        var opened = jpkDefinitions = new JpkDefinitionsViewModel(api, Run, Report, Companies, SortOf, FiltersOf);
        var table = opened.TableId;
        opened.PropertyChanged += (_, _) =>
        {
            if (jpkDefinitions != opened || opened.TableId == table) return;
            table = opened.TableId;
            foreach (var name in new[] { nameof(JpkDefinitionTableId), nameof(JpkDefinitionTableView), nameof(JpkDefinitionTableColumns), nameof(JpkDefinitionSort), nameof(JpkDefinitionFilters) }) Changed(name);
        };
        WatchScreen(opened, () => jpkDefinitions == opened, nameof(JpkDefinitionOperations));
        ChangedAll();
        await Run(async () => { foreach (var id in JpkDefinitionsViewModel.Tables) await ReadTableView(id); });
        if (jpkDefinitions == opened) await opened.Load();
    }

    public void CloseJpkDefinitions()
    {
        if (busy) return;
        jpkDefinitions = null; Show(ActiveScreen.InstallationSettings); ChangedAll();
    }

    private WorkspaceOperation JpkCopy(JpkDefinitionsViewModel t) => DocumentOperation("Popraw", "JpkDefinitionsEdit", () => Fire(t.Copy), () => t.HasChosen, gap: true,
        hint: "Tworzy szkic z tej definicji. Do zatwierdzenia szkicu nic się nie zmienia.");
    private WorkspaceOperation JpkDelete(JpkDefinitionsViewModel t) => DocumentOperation(t.DeleteLabel, "JpkDefinitionsDelete", () => Fire(() => ConfirmJpkDefinition(t.DeleteQuestion, t.Delete)),
        () => t.CanDelete && AdministrationPrompts != null, gap: true, hint: "Wzorów programu nie da się usunąć.");
    private WorkspaceOperation JpkExport(JpkDefinitionsViewModel t) => DocumentOperation("Zapisz definicję do pliku…", "JpkDefinitionsExport", () => Fire(t.Export), () => t.CanExport, gap: true,
        hint: "Plik z definicją, schematem i potrzebnymi polami własnymi — do wczytania w innej instalacji.");

    public WorkspaceOperation[] JpkDefinitionOperations => jpkDefinitions is not { } t ? [] : t switch
    {
        { IsUpload: true } => [
            DocumentOperation("Wybierz wzór…", "JpkDefinitionsPickMain", () => Fire(() => PickJpkSchema(t.PickSchema)), () => FilePicker != null, hint: "Główny plik XSD, np. JPK_PKPIR."),
            DocumentOperation("Dodaj schemat typów…", "JpkDefinitionsPickOther", () => Fire(() => PickJpkSchema(t.AddSchema)), () => FilePicker != null, hint: "Plik XSD, do którego odwołuje się wzór. Gdy któregoś zabraknie, program poda jego nazwę i adres."),
            DocumentOperation("Utwórz szkic", "JpkDefinitionsCreate", () => Fire(t.CreateFromSchema), () => t.CanCreate, gap: true),
            CloseOperation("JpkDefinitionsCancel", t.CancelForm, "Wróć do listy bez zapisywania")
        ],
        { IsFieldForm: true } => [
            DocumentOperation("Zapisz pole", "JpkDefinitionsSaveField", () => Fire(t.SaveNewField), () => true),
            CloseOperation("JpkDefinitionsCancel", t.CancelForm, "Wróć do listy bez zapisywania")
        ],
        { IsOwnFieldList: true } => [
            DocumentOperation("Dodaj pole…", "JpkDefinitionsAddField", t.StartField, () => true, hint: "Dana, której program nie zna — wartość wpisuje użytkownik."),
            DocumentOperation(t.ToggleFieldLabel, "JpkDefinitionsToggleField", () => Fire(t.ToggleField), () => t.CanToggleField, hint: "Ukryte pole znika z formularzy i tabel. Wpisane wartości zostają."),
            DocumentOperation("Odśwież", "JpkDefinitionsRefresh", () => Fire(t.Refresh), () => true, gap: true),
            ColumnsOperation(t.TableId, "JpkDefinitionsColumnsOperation", () => true),
            CloseOperation("JpkDefinitionsClose", CloseJpkDefinitions)
        ],
        { IsOpen: false } => [
            DocumentOperation("Pokaż definicję (Enter)", "JpkDefinitionsOpen", () => Fire(t.Open), () => t.HasChosen),
            JpkCopy(t),
            DocumentOperation("Wczytaj nowy wzór…", "JpkDefinitionsUpload", t.StartUpload, () => true, hint: "Schemat XSD ze strony MF: nowa wersja znanego pliku albo całkiem nowy plik."),
            DocumentOperation("Wczytaj definicję z pliku…", "JpkDefinitionsImport", () => Fire(() => ImportJpkDefinition(t)), () => FilePicker != null, hint: "Definicja zapisana w innej instalacji VATowca."),
            JpkExport(t), JpkDelete(t),
            DocumentOperation("Odśwież", "JpkDefinitionsRefresh", () => Fire(t.Refresh), () => true, gap: true),
            ColumnsOperation(t.TableId, "JpkDefinitionsColumnsOperation", () => true),
            CloseOperation("JpkDefinitionsClose", CloseJpkDefinitions)
        ],
        _ => [
            .. t.IsDraft ? new[] {
                DocumentOperation("Zatwierdź…", "JpkDefinitionsApprove", () => Fire(() => ConfirmJpkDefinition(t.ApproveQuestion, t.Approve)), () => t.CanApprove && AdministrationPrompts != null, hint: t.ApproveHint),
                DocumentOperation("Dodaj wiersz", "JpkDefinitionsAddRow", () => Fire(t.AddRow), () => t.CanEditRows, gap: true, hint: "Nowe sprawdzenie albo pozycja słowniczka. Wartości zmienia się w komórkach (F2)."),
                DocumentOperation("Usuń wiersz", "JpkDefinitionsDeleteRow", () => Fire(t.DeleteRow), () => t.CanEditRow) }
            : [JpkCopy(t)],
            DocumentOperation("Zrób próbny plik", "JpkDefinitionsTry", () => Fire(t.Try), () => t.IsTrial && t.CanTry, gap: true, hint: t.IsTrial ? t.TrialHint : "W części „Próbny plik” wybierz firmę i okres."),
            DocumentOperation("Pokaż próbny plik", "JpkDefinitionsShowTrial", () => Fire(() => ShowJpkTrial(t)), () => t.IsTrial && t.HasTrialFile && FileOpener != null,
                hint: "Zapisuje plik z przedrostkiem PROBA w Raporty\\JPK firmy i otwiera go. Do tabeli deklaracji nie trafia."),
            DocumentOperation("Nazwy i funkcje", "JpkDefinitionsHelp", t.ToggleHelp, () => true, gap: true, hint: "Dane, źródła wierszy i funkcje, których można użyć w formułach."),
            .. t.IsOwn ? new[] { JpkExport(t), JpkDelete(t) } : [],
            DocumentOperation("Odśwież", "JpkDefinitionsRefresh", () => Fire(t.Refresh), () => true, gap: true),
            ColumnsOperation(t.TableId, "JpkDefinitionsColumnsOperation", () => true),
            CloseOperation("JpkDefinitionsBack", () => Fire(t.Back), "Wróć do listy plików")
        ]
    };

    private async Task ConfirmJpkDefinition(string question, Func<Task> action)
    {
        if (AdministrationPrompts is { } prompts && question.Length > 0 && await prompts.Confirm(question)) await action();
    }

    private async Task<PickedFile?> PickJpkFile(string title, string type, string pattern)
    {
        if (FilePicker is not { } pick) return null;
        var result = await pick(new FilePickRequest(title, type, [pattern], JpkDefinitionsViewModel.MaxFileBytes, "Plik jest za duży (najwyżej 14 MB)."));
        if (result.Rejected is { } rejected) Report(rejected);
        return result.File;
    }

    private async Task PickJpkSchema(Action<PickedFile> accept)
    {
        if (await PickJpkFile("Wybierz schemat XSD", "Schemat XSD", "*.xsd") is { } file) accept(file);
    }

    private async Task ImportJpkDefinition(JpkDefinitionsViewModel t)
    {
        if (await PickJpkFile("Wczytaj definicję pliku JPK", "Definicja pliku JPK", "*.json") is { } file) await t.Import(file);
    }

    private Task ShowJpkTrial(JpkDefinitionsViewModel t) => Run(async () =>
    {
        if (FileOpener is not { } open || await t.SaveTrial() is not { } path) return;
        await open(path);
        Report("Próbny plik zapisano w " + path + ".");
    });
}
