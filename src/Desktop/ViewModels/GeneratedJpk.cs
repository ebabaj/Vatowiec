using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wspólne kroki ekranów, które wytwarzają pliki JPK (ADR-075, ADR-088): oczekiwanie na bazę plików roku, zapis w Raporty\JPK,
// ścieżka w tabeli deklaracji i usunięcie z dysku zastąpionych, niewysłanych plików.
public static class GeneratedJpk
{
    // Baza plików roku powstaje w usłudze Operations — ponawiamy to samo żądanie (ten sam klucz operacji).
    public static async Task<T> Pending<T>(Func<Task<T>> call, Action<string> report)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await call(); }
            catch (ApiException error) when (error.Code == "file_store_pending" && attempt < DeclarationsViewModel.PendingAttempts)
            {
                report(error.Message);
                await Task.Delay(DeclarationsViewModel.PendingDelay);
            }
        }
    }

    public static async Task<string> Save(string companyName, string fileName, string contentBase64)
    {
        var path = Path.Combine(ReportFolders.EnsureJpk(companyName), DeclarationFileNames.Safe(fileName, DeclarationFileNames.Xml, "JPK"));
        var content = Convert.FromBase64String(contentBase64);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content)) await File.WriteAllBytesAsync(path, content);
        return path;
    }

    public static async Task WritePath(IVatowiecApiClient api, Guid companyId, DeclarationResponse declaration, string path, Action<string> report)
    {
        try { await api.WriteDeclarationField(companyId, declaration.Id, new DeclarationFieldRequest(DeclarationFields.FilePath, path, declaration.FilePath)); }
        catch (ApiException error) { report($"Plik zapisano, ale nie wpisano ścieżki do tabeli deklaracji: {error.Message}"); }
    }

    // candidates — niewysłane deklaracje sprzed zapisu; z dysku znikają tylko pliki tych, których już nie ma w tabeli.
    public static async Task<string> RemoveReplaced(IVatowiecApiClient api, Guid companyId, string companyName, DeclarationResponse[] candidates)
    {
        if (candidates.Length == 0) return "";
        var remaining = (await api.Declarations(companyId)).Select(x => x.Id).ToHashSet();
        return string.Concat(candidates.Where(x => !remaining.Contains(x.Id))
            .Select(x => DeclarationsViewModel.FilesText(DeclarationsViewModel.RemoveLocalFiles(x, companyName))));
    }
}
