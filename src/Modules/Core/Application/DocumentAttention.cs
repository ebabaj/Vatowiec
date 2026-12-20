namespace Vatowiec.Core.Application;

// ADR-055 §10: dokument z opisem w polu „Wymaga uwagi” — wpis zbiorczy do ewidencji go pomija, pojedynczy zatwierdza użytkownik.
public static class DocumentAttention
{
    public static string Blocking(string attention) =>
        $"Dokument wymaga uwagi: {attention.TrimEnd('.')}. Popraw dokument i usuń oznaczenie „Wymaga uwagi”.";
}
