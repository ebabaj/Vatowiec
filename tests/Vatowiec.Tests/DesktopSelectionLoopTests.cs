using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    // 2026-12-10: program kończył się przepełnieniem stosu zaraz po otwarciu okna logowania. ChangedAll odświeża
    // listy wyboru tworzone przy każdym odczycie, ComboBox ponownie zapisuje zaznaczenie, a setter wołał znów
    // ChangedAll. Zapis tej samej wartości (albo bez otwartej karty) nie może niczego odświeżać.
    [Fact]
    public void DictionarySelection_WithoutChange_DoesNotRefreshAllBindings()
    {
        using var model = new MainViewModel(_ => new FakeApi()) { UserName = "operator" };
        Assert.Null(model.Card); // bez otwartej karty listy wyboru nie istnieją

        var refreshed = 0;
        var host = new ScreenHost(run => run(), _ => { }, () => refreshed++, () => false, () => false, _ => { });
        var card = new ContractorCardViewModel(new FakeApi(), A, host, new ContractorCardMemory(), new ContractorCardAccess(
            () => true, _ => false, new TableAccess(() => [], () => []), new TableAccess(() => [], () => []), _ => Task.CompletedTask, _ => Task.CompletedTask,
            _ => { }, () => { }, () => { }, () => { }, () => { }));
        var raised = 0;
        card.PropertyChanged += (_, _) => raised++;

        card.SelectedLegalForm = ContractorDictionaryItemResponse.None;
        card.SelectedContactPosition = ContractorDictionaryItemResponse.None;
        card.SelectedLegalForm = card.SelectedLegalForm;
        card.SelectedContactPosition = card.SelectedContactPosition;

        Assert.Equal(0, raised);
        Assert.Equal(0, refreshed);
    }
}
