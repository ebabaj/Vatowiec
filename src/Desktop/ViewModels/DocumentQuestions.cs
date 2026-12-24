using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.3–4.4: zapis dokumentu z pytaniami serwera. Gdy skutek zmieni się między pytaniem i odpowiedzią, serwer pyta ponownie.
public static class DocumentQuestions
{
    public const string Declined = "Nic nie zmieniono — zmiana ewidencji wysłanego miesiąca wymaga zgody.";

    // Zapis zbiorczy: to samo pytanie (np. o ten sam miesiąc) pada raz, a odpowiedź obowiązuje do końca zapisu.
    public static Func<string, Task<bool>>? Once(Func<string, Task<bool>>? confirm)
    {
        if (confirm is null) return null;
        var answers = new Dictionary<string, bool>();
        return async text => answers.TryGetValue(text, out var known) ? known : answers[text] = await confirm(text);
    }

    /// <summary>Wynik zapisu; <c>null</c> — użytkownik nie zgodził się na skutki i nic nie zapisano.</summary>
    public static async Task<T?> Ask<T>(Func<string?, Task<T>> save, Func<string, Task<bool>>? confirm) where T : class
    {
        string? agreement = null;
        while (true)
        {
            try { return await save(agreement); }
            catch (ApiException question) when (question is { StatusCode: 409, Confirmation: { } asked })
            {
                if (confirm is null || !await confirm(string.Join(Environment.NewLine + Environment.NewLine, asked.Questions.Select(x => x.Message)))) return null;
                agreement = asked.Token;
            }
        }
    }
}
