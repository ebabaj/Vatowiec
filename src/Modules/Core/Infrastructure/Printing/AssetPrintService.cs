using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-087 §8: dane wydruków środków trwałych; nic nie zapisuje. Dane firmy — na dzień, którego dotyczy wydruk.
public sealed class AssetPrintService(CompanyDbContext db, AssetService assets, TimeProvider clock)
{
    public const string Register = "register", Equipment = "equipment", Year = "year", Plan = "plan", Statement = "statement", Acceptance = "acceptance", Disposal = "disposal";

    public async Task<(string Kind, PrintModel Model)> Build(string print, int? year, int? id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = PolishTime.Today(clock);
        Task<PrintCompany> Company(DateOnly? day) => KpirPrintService.Company(db, day ?? today, ct);
        int Required(int? value, string field, int from, int to) => value is { } x && x >= from && x <= to ? x
            : throw new VatEntryException(400, "validation_failed", field == "Year" ? "Podaj rok wydruku." : "Wybierz pozycję do wydruku.", new() { [field] = ["Brak wartości."] });
        int Id() => Required(id, "Id", 1, int.MaxValue);
        int Period() => Required(year, "Year", 2000, 9998);
        switch (print)
        {
            case Register: return (PrintKindCodes.AssetRegister, AssetPrintModel.Register(await Company(new(Period(), 12, 31)), Period(), await assets.ReadAll(ct), now));
            case Year: return (PrintKindCodes.AssetYear, AssetPrintModel.Year(await Company(new(Period(), 12, 31)), Period(), await assets.ReadAll(ct), now));
            case Equipment: return (PrintKindCodes.AssetEquipment, AssetPrintModel.Equipment(await Company(null), await assets.ReadAll(ct), TablePeriods.Of(today), now));
            case Plan: return (PrintKindCodes.AssetPlan, AssetPrintModel.Plan(await Company(null), await assets.Read(Id(), ct), TablePeriods.Of(today), now));
            case Statement:
                var statement = await assets.Statement(Id(), ct);
                return (PrintKindCodes.AssetStatement, AssetPrintModel.Statement(await Company(TablePeriods.Next(statement.Period).AddDays(-1)), statement, now));
            case Acceptance:
                var accepted = await assets.Read(Id(), ct);
                return (PrintKindCodes.AssetAcceptance, AssetPrintModel.Acceptance(await Company(accepted.Data.AcceptedOn), accepted, now));
            case Disposal:
                var disposed = await assets.Read(Id(), ct);
                var end = AssetCard.End(AssetCard.Active(disposed.Events))
                    ?? throw new VatEntryException(409, "asset_not_ended", "Środek jest nadal używany. Najpierw zapisz zdarzenie: sprzedaż, likwidację albo inne zakończenie używania.");
                return (PrintKindCodes.AssetDisposal, AssetPrintModel.Disposal(await Company(end.Date), disposed, now));
            default: throw new VatEntryException(404, "print_not_found", "Nie ma takiego wydruku.");
        }
    }
}
