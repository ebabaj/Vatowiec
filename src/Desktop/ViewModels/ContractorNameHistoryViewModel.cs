using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-050: zakładka „Historia nazwy” w karcie kontrahenta. Zmiana nazwy to nowy wpis z datą
// „obowiązuje od”; poprawka literówki to edycja wpisu. Przed zapisem, który zmienia nazwę strony
// na zapisanych dokumentach, pokazujemy ich listę i wymagamy potwierdzenia.
public sealed class ContractorNameHistoryViewModel(IVatowiecApiClient api, Guid companyId, int contractorId, bool canEdit,
    Func<Func<Task>, Task> run, Action<string> report, Func<Task> contractorChanged) : INotifyPropertyChanged
{
    private ContractorNameItem[] items = [];
    private ContractorNameItem? selected;
    private int? editingId;
    private bool isEditing;
    private string editName = "", startName = "";
    private DateTime? editDate, startDate;
    private string? editRowVersion;
    private Guid operationId = Guid.NewGuid();
    private ContractorNameImpactResponse? impact;
    private bool confirmDocuments;

    public event PropertyChangedEventHandler? PropertyChanged;
    public int ContractorId { get; } = contractorId;
    public bool CanEdit { get; } = canEdit;
    public ContractorNameItem[] Items => items;
    public ContractorNameItem? Selected { get => selected; set { selected = value; Changed(); Changed(nameof(CanStartEdit)); } }
    public bool IsEditing => isEditing;
    public bool IsBrowsing => !isEditing;
    public bool CanStartNew => CanEdit && !isEditing;
    public bool CanStartEdit => CanEdit && !isEditing && selected is not null;
    public string EditTitle => editingId is null ? "Nowa nazwa — zmiana od wskazanej daty" : "Poprawka wpisu (np. literówki)";
    public string EditName { get => editName; set { editName = value; ResetImpact(); Changed(); } }
    public DateTime? EditDate { get => editDate; set { editDate = value; ResetImpact(); Changed(); } }
    public ContractorNameImpactDocument[] ImpactDocuments => impact?.Documents ?? [];
    public bool HasImpact => impact is { Count: > 0 };
    public string ImpactSummary => impact is null ? "" : impact.Count == 0
        ? "Zmiana nie dotyczy zapisanych dokumentów."
        : $"Zmieni się nazwa strony na {impact.Count} zapisanych dokumentach" + (impact.Count > impact.Documents.Length ? $" (pokazano {impact.Documents.Length})." : ".");
    public bool ConfirmDocuments { get => confirmDocuments; set { confirmDocuments = value; Changed(); } }
    public bool IsDirty => isEditing && (editName != startName || editDate != startDate);
    public string Summary => items.Length == 0 ? "Brak wpisów." : $"Wpisów: {items.Length}. Nazwa na dzień dokumentu to wpis z największą datą „obowiązuje od”, nie późniejszą od daty dokumentu.";

    public Task Load() => run(Read);

    private async Task Read()
    {
        items = await api.ContractorNames(companyId, ContractorId);
        selected = null;
        ChangedAll();
    }

    public void StartNew()
    {
        if (!CanStartNew) return;
        var current = items.FirstOrDefault(x => x.IsCurrent);
        Begin(null, current?.Name ?? "", DateTime.Today, null);
    }

    public void StartEdit()
    {
        if (!CanStartEdit) return;
        Begin(selected!.Id, selected.Name, selected.ValidFrom.ToDateTime(TimeOnly.MinValue), selected.RowVersion);
    }

    private void Begin(int? id, string name, DateTime date, string? rowVersion)
    {
        editingId = id; editRowVersion = rowVersion; operationId = Guid.NewGuid();
        editName = startName = name; editDate = startDate = date;
        isEditing = true; impact = null; confirmDocuments = false;
        ChangedAll();
    }

    public void Cancel()
    {
        isEditing = false; editingId = null; impact = null; confirmDocuments = false;
        ChangedAll();
    }

    // Pierwsze „Zapisz” pokazuje dokumenty, których dotyczy zmiana; zapis następuje dopiero po
    // potwierdzeniu. Zmiana daty albo nazwy po podglądzie wymaga nowego podglądu.
    public Task Save() => run(async () =>
    {
        if (!CanEdit || !isEditing) return;
        if (editDate is null) throw new ArgumentException("Podaj datę „obowiązuje od”.");
        var date = DateOnly.FromDateTime(editDate.Value.Date);
        var errors = ContractorNameValidation.Validate(date, editName);
        if (errors.Count != 0) throw new ArgumentException(string.Join(Environment.NewLine, errors.Values.SelectMany(x => x)));
        if (impact is null)
        {
            impact = await api.ContractorNameImpact(companyId, ContractorId, new ContractorNameImpactRequest(editingId, date, editName.Trim()));
            ChangedAll();
            if (impact.Count > 0)
            {
                report($"{ImpactSummary} Sprawdź listę, zaznacz potwierdzenie i zapisz ponownie.");
                return;
            }
        }
        else if (impact.Count > 0 && !confirmDocuments)
        {
            report("Zaznacz potwierdzenie zmiany nazwy na pokazanych dokumentach.");
            return;
        }
        var saved = await api.SaveContractorName(companyId, ContractorId, editingId, new ContractorNameWriteRequest(date, editName.Trim(),
            editingId is null ? null : editRowVersion, editingId is null ? operationId : null, impact.Count > 0 && confirmDocuments));
        isEditing = false; editingId = null; impact = null; confirmDocuments = false;
        await Read();
        await contractorChanged();
        report($"Zapisano nazwę „{saved.Name}” obowiązującą {saved.ValidFromText}.");
    });

    private void ResetImpact()
    {
        if (impact is null && !confirmDocuments) return;
        impact = null; confirmDocuments = false;
        Changed(nameof(ImpactDocuments)); Changed(nameof(HasImpact)); Changed(nameof(ImpactSummary)); Changed(nameof(ConfirmDocuments));
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => PropertyChanged?.Invoke(this, new(string.Empty));
}
