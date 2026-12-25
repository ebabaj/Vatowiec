using System.Security.Cryptography;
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

    public static async Task<string> Save(string companyName, string fileName, string contentBase64, string? formCode = null)
    {
        var content = Convert.FromBase64String(contentBase64);
        return await SaveBeside(Path.Combine(ReportFolders.EnsureFor(companyName, formCode), DeclarationFileNames.Safe(fileName, DeclarationFileNames.Xml, "JPK")), content);
    }

    // Plik o tej nazwie i innej treści (np. dwóch firm o takiej samej nazwie albo zmieniony przez użytkownika) zostaje: nowy dostaje
    // kolejny numer „(2)”, „(3)”. Zwraca ścieżkę pliku o podanej treści.
    public static async Task<string> SaveBeside(string path, byte[] content)
    {
        var sha = Convert.ToHexString(SHA256.HashData(content));
        foreach (var target in Names(path))
        {
            if (File.Exists(target)) { if (Hash(target) == sha) return target; continue; }
            FileStream file;
            // Nazwę zajmuje samo utworzenie pliku, więc dwa okna programu nie zapiszą do tego samego.
            try { file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(target)) { if (Hash(target) == sha) return target; continue; }
            try { await using (file) await file.WriteAsync(content); }
            catch { File.Delete(target); throw; } // Niepełny plik (np. brak miejsca) nie zostaje pod nazwą deklaracji.
            return target;
        }
        throw new InvalidOperationException();
    }

    // Plik na dysku o treści deklaracji (SHA-256) — pod tą nazwą albo z numerem; null — nie ma go albo nie wiadomo, czy to ta treść.
    public static string? Existing(string path, string? sha256)
    {
        if (sha256 is null) return null;
        return Names(path).TakeWhile(File.Exists).FirstOrDefault(x => string.Equals(Hash(x), sha256, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> Names(string path)
    {
        yield return path;
        for (var n = 2; ; n++) yield return Path.Combine(Path.GetDirectoryName(path)!, $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}");
    }

    // null — pliku nie da się odczytać (np. otwarty na wyłączność), więc nie wiadomo, czy to ta treść.
    private static string? Hash(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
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
