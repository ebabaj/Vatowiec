using Avalonia.Controls;

namespace Vatowiec.Desktop;

// ADR-092 §3.2: szczegóły dokumentu pod listą; logika w DocumentDetailsViewModel, zapis komórek — DocumentsViewModel.WriteDetail.
public partial class DocumentDetailsView : UserControl
{
    public DocumentDetailsView() => InitializeComponent();
}
