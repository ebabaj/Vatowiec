using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-092 §3.2: szczegóły dokumentu pod listą; logika w DocumentDetailsViewModel, zapis komórek — DocumentDetailsViewModel.Write.
public partial class DocumentDetailsView : UserControl
{
    private DocumentDetailsViewModel? details;

    public DocumentDetailsView()
    {
        InitializeComponent();
        DetailLineTable.RowMenu = LineMenu;
        DataContextChanged += (_, _) =>
        {
            if (details is not null) details.Leaving -= FinishEditing;
            details = DataContext as DocumentDetailsViewModel;
            if (details is not null) details.Leaving += FinishEditing;
        };
    }

    public const string SaveAsProductLabel = "Zapisz w kartotece towarów i usług";

    // ADR-092 §11.26: prawy przycisk na pozycji. Klawisz menu i nagłówek nadal otwierają „Kolumny” (ConfigurableTable).
    private MenuItem[] LineMenu(object value)
    {
        if (details is not { } screen || value is not DocumentDetailRow row) return [];
        var save = new MenuItem { Header = SaveAsProductLabel, IsEnabled = screen.CanSaveAsProduct(row) };
        AutomationProperties.SetAutomationId(save, "SaveDetailLineAsProduct");
        save.Click += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.DataContext is not MainViewModel model) return;
            model.Trail.Action(ReportTrail.Button(SaveAsProductLabel)!);
            UiActions.Run(() => screen.SaveAsProduct(row), model.ReportUnexpectedError);
        };
        return [save];
    }

    // Wartość wpisana w komórce zapisuje się także po kliknięciu innego dokumentu na liście.
    private void FinishEditing()
    {
        foreach (var cells in this.GetVisualDescendants().OfType<TableCells>().Where(x => x.Editor is not null).ToArray()) cells.Leave();
    }
}
