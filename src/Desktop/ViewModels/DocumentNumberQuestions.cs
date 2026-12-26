using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-092 §11.24: pytania zapisu, który może zostawić lukę w numeracji — trzy odpowiedzi: zostaw lukę, przenumeruj następne, anuluj.
public static class DocumentNumberQuestions
{
    public const string Leave = "Zostaw lukę", Renumber = "Przenumeruj następne";
    private static readonly string Break = Environment.NewLine + Environment.NewLine;
    private const int Shown = 15;

    /// <summary>Wynik zapisu; <c>null</c> — użytkownik zrezygnował i nic nie zapisano. choose zwraca numer wybranej odpowiedzi albo null.</summary>
    public static async Task<T?> Ask<T>(Func<DocumentAgreement?, Task<T>> save, Func<string, Task<bool>>? confirm, Func<string, string[], Task<int?>>? choose) where T : class
    {
        DocumentAgreement? agreement = null;
        while (true)
        {
            try { return await save(agreement); }
            catch (ApiException question) when (question is { StatusCode: 409, Confirmation: { } asked })
            {
                if (confirm is null || await Answer(asked.Questions, confirm, choose) is not { } renumber) return null;
                agreement = new(asked.Token, renumber);
            }
        }
    }

    private static async Task<string[]?> Answer(DocumentQuestion[] questions, Func<string, Task<bool>> confirm, Func<string, string[], Task<int?>>? choose)
    {
        var plain = questions.Where(x => x.Code != DocumentQuestion.NumberGap).Select(x => x.Message).ToArray();
        if (plain.Length > 0 && !await confirm(string.Join(Break, plain))) return null;
        List<string> renumber = [];
        foreach (var gap in questions.Where(x => x.Code == DocumentQuestion.NumberGap))
        {
            if (gap is not { Field: { } field, Renumber: { Length: > 0 } changes } || choose is null)
            {
                if (!await confirm(gap.Message + Break + "Zostawić lukę? Program ją zapamięta i zaproponuje wolny numer przy następnym dokumencie tej serii.")) return null;
                continue;
            }
            switch (await choose(gap.Message + Break + $"„{Leave}” — program zapamięta wolny numer i zaproponuje go przy następnym dokumencie tej serii." + Environment.NewLine +
                $"„{Renumber}” — najpierw zobaczysz listę zmian.", [Leave, Renumber]))
            {
                case 0: break;
                case 1:
                    var list = string.Join(Environment.NewLine, changes.Take(Shown).Select(x => $"{x.From} → {x.To}")) + (changes.Length > Shown ? $"{Environment.NewLine}… i {changes.Length - Shown} kolejnych" : "");
                    if (!await confirm($"Zmienią się numery dokumentów ({changes.Length}), także we wpisach ewidencji:{Environment.NewLine}{list}" +
                        (field == DocumentFields.Number ? Break + "Program nie wie, czy te faktury wydano już klientom. Wydana faktura ma u klienta dotychczasowy numer." : "") + Break + "Przenumerować?")) return null;
                    renumber.Add(field);
                    break;
                default: return null;
            }
        }
        return [.. renumber];
    }

    public static string Offer(DocumentFreeNumber free) => $"Wolny jest {(free.Field == DocumentFields.Number ? "numer" : "numer ewidencyjny")} {free.Free}. Użyć go zamiast {free.Current}?" +
        (free.Note is { Length: > 0 } note ? Break + note : "");
    public static DocumentFieldsRequest Take(DocumentFreeNumber free) => new(Guid.NewGuid(), [new(free.Field, free.Free, free.Current)]);
}
