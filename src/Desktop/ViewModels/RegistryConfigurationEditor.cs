using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed class RegistryConfigurationEditor(RegistryConfigurationResponse value) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Source => value.Source;
    public string Name => Source switch { "GUS" => "GUS BIR1.2", "MF" => "MF — wykaz VAT i WL2", "JPK" => "Bramka JPK MF — wysyłka deklaracji", _ => "VIES" };
    // ADR-076: PRODUKCJA bramki JPK oznacza składanie deklaracji w urzędzie skarbowym, nie zapytanie do rejestru.
    public string ProductionConfirmText => Source == "JPK"
        ? "Świadomie zatwierdzam PRODUKCJĘ. Zlecone wysyłki trafią do bramki produkcyjnej MF — deklaracje zostaną złożone w urzędzie skarbowym."
        : "Świadomie zatwierdzam PRODUKCJĘ. Kolejne zapytania tej usługi będą kierowane do rzeczywistego rejestru.";
    public bool IsMf => Source == "MF";
    public bool IsGus => Source == "GUS";
    private int selectedEnvironment = value.Environment == "Production" ? 1 : 0;
    private bool confirmProduction;
    public int SelectedEnvironment { get => selectedEnvironment; set { selectedEnvironment = value; confirmProduction = false; Changed(); Changed(nameof(IsProduction)); Changed(nameof(ConfirmProduction)); } }
    public bool IsProduction => selectedEnvironment == 1;
    public bool ConfirmProduction { get => confirmProduction; set { confirmProduction = value; Changed(); } }
    private string testUrl = value.TestUrl, productionUrl = value.ProductionUrl;
    private string? testWl2Url = value.TestWl2Url, productionWl2Url = value.ProductionWl2Url;
    public string TestUrl { get => testUrl; set { testUrl = value ?? ""; Changed(); } }
    public string ProductionUrl { get => productionUrl; set { productionUrl = value ?? ""; Changed(); } }
    public string? TestWl2Url { get => testWl2Url; set { testWl2Url = value; Changed(); } }
    public string? ProductionWl2Url { get => productionWl2Url; set { productionWl2Url = value; Changed(); } }
    public bool IsDirty => IsProduction != (value.Environment == "Production") || testUrl != value.TestUrl || productionUrl != value.ProductionUrl ||
        (testWl2Url ?? "") != (value.TestWl2Url ?? "") || (productionWl2Url ?? "") != (value.ProductionWl2Url ?? "");
    public RegistryConfigurationRequest Request() => new(IsProduction ? "Production" : "Test", TestUrl, ProductionUrl,
        IsMf ? TestWl2Url : null, IsMf ? ProductionWl2Url : null, value.RowVersion, ConfirmProduction);
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
