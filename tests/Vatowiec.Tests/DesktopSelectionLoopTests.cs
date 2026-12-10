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
        var raised = 0;
        model.PropertyChanged += (_, _) => raised++;

        model.SelectedLegalForm = ContractorDictionaryItemResponse.None;
        model.SelectedContactPosition = ContractorDictionaryItemResponse.None;
        model.SelectedLegalForm = model.SelectedLegalForm;
        model.SelectedContactPosition = model.SelectedContactPosition;

        Assert.Equal(0, raised);
    }
}
