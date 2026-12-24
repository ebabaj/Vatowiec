using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-092 §11.18: prosty formularz dokumentu; logika w DocumentEditor.
public partial class SimpleDocumentView : UserControl
{
    public SimpleDocumentView() => InitializeComponent();

    private void AddLineClick(object? sender, RoutedEventArgs e) => (DataContext as DocumentEditor)?.AddLine();
    private void RemoveLineClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LineRow row) (DataContext as DocumentEditor)?.RemoveLine(row);
    }
}
