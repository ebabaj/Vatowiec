using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §4.3–4.4: zapis dokumentu z pytaniami serwera. Gdy skutek zmieni się między pytaniem i odpowiedzią, serwer pyta ponownie.
public static class DocumentQuestions
{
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
