using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083: szablon obowiązujący w instalacji — własny (print.PrintTemplates) albo domyślny programu. Odczyt z bazy
// systemowej osobno od danych firmy (bez łączenia baz).
public static class PrintTemplateStore
{
    public static async Task<string> Content(SystemDbContext system, string code, CancellationToken ct)
    {
        var kind = PrintKinds.Find(code) ?? throw new PrintTemplateException("Nieznany rodzaj wydruku.");
        return await system.PrintTemplates.AsNoTracking().Where(x => x.Code == code).Select(x => x.Content).SingleOrDefaultAsync(ct)
            ?? kind.DefaultTemplate;
    }

    // Wydruk firmy: szablon instalacji i dane — wynik HTML.
    public static async Task<string> Render(SystemDbContext system, string code, PrintModel model, CancellationToken ct) =>
        await PrintEngine.Render(await Content(system, code, ct), await PrintFooter.Apply(system, model, ct), ct);
}
