using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-081 §2.3: DOKUMENTY → Składki ZUS. Operacje ekranu są w kolumnie po prawej (MainViewModel.SocialContributionOperations);
// tu zostają tylko przyciski panelu dodawania jednej składki.
public partial class SocialContributionsView : UserControl
{
    public SocialContributionsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void AddClick(object? s, RoutedEventArgs e) => Run(() => Model.SocialContributions?.Add() ?? Task.CompletedTask);
    private void CancelClick(object? s, RoutedEventArgs e) => Model.SocialContributions?.CancelAdding();
}
