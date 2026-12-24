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
        DataContextChanged += (_, _) =>
        {
            if (details is not null) details.Leaving -= FinishEditing;
            details = DataContext as DocumentDetailsViewModel;
            if (details is not null) details.Leaving += FinishEditing;
        };
    }

    // Wartość wpisana w komórce zapisuje się także po kliknięciu innego dokumentu na liście.
    private void FinishEditing()
    {
        foreach (var cells in this.GetVisualDescendants().OfType<TableCells>().Where(x => x.Editor is not null).ToArray()) cells.Leave();
    }
}
