using Avalonia.Controls;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-079 §10: okna administracyjne (potwierdzenie, hasło tymczasowe) z właścicielem — oknem programu.
internal sealed class WindowAdministrationPrompts(Window owner) : IAdministrationPrompts
{
    public Task<bool> Confirm(string text) => AdministrationDialogs.Confirm(owner, text);
    public Task<int?> Choose(string text, string[] answers) => AdministrationDialogs.Choose(owner, text, answers);

    public async Task<TemporaryPasswordChoice?> ChooseTemporaryPassword(string action, string description) =>
        await AdministrationDialogs.ChooseTemporaryPassword(owner, action, description) is { } choice ? new TemporaryPasswordChoice(choice.Password) : null;

    public Task ShowTemporaryPassword(string login, string password, bool generated) => AdministrationDialogs.TemporaryPassword(owner, login, password, generated);
}
