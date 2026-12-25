using System.Runtime.CompilerServices;

namespace Vatowiec.Desktop.ViewModels;

// Wybór w polu ekranu odrzucony, bo trwa inna operacja. Pole pokazuje już nową wartość, a powiązanie Avalonii pomija powiadomienie
// o wartości, której nie uważa za zmienioną — samo powiadomienie zostawiało w polu wybór niezgodny z tabelą. Dlatego właściwość przez chwilę
// oddaje odrzuconą wartość i dopiero po zakończeniu zdarzenia pola wraca do obowiązującej. Ekran czyta dane według swojego pola prywatnego.
internal sealed class RefusedChoice(Func<bool>? refuse, Action<string> changed)
{
    private string? name;
    private object? refused;

    public T Shown<T>(T current, [CallerMemberName] string property = "") => name == property ? (T)refused! : current;

    public bool Refuses<T>(T wanted, [CallerMemberName] string property = "")
    {
        if (refuse?.Invoke() != true) return false;
        (name, refused) = (property, wanted);
        _ = LinkedDocumentViewModel.Later(() => { (name, refused) = (null, null); changed(property); });
        return true;
    }
}
