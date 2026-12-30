using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-100: składa dane firmy dla kalendarza terminów (oblicza TaxCalendar) i zapisuje oznaczenia „zrobione”.
public sealed class TaxCalendarService(CompanyDbContext db, SystemDbContext system, CompanyFileStorage files, TimeProvider clock, TaxRuleBook book, JpkDefinitionBook definitions, IBankAccountValidator accounts)
{
    private const string MarkKind = "DeadlineMark";
    private static readonly string[] EuFields = ["K_12", "K_21", "K_23"], EuMarkers = ["TT_D", "TT_WNT"];

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    public async Task<TaxCalendarResponse> Read(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (from < TaxCalendarLimits.First || to < from || to.DayNumber - from.DayNumber > TaxCalendarLimits.MaxDays)
            throw Error(400, "validation_failed", $"Podaj zakres dat od {TaxCalendarLimits.First:dd.MM.yyyy}, najwyżej {TaxCalendarLimits.MaxDays} dni.");
        var today = PolishTime.Today(clock);
        var store = new TaxItemStore(db, clock);
        // Zeznanie za rok składa się do 30 kwietnia, więc okresy sięgają do początku poprzedniego roku.
        var (first, last) = ((from.Year - 1) * 100 + 1, to.Year * 100 + to.Month);
        var settings = (await db.TaxYearSettings.AsNoTracking().ToListAsync(ct)).Select(x => new TaxCalendarSetting(x.Period, x.IncomeTaxForm, x.AdvancePayments, x.VatStatus)).ToArray();
        var profile = await db.CompanyProfiles.AsNoTracking().Select(x => new { x.JpkVatForm, x.VatTaxOfficeCode, x.IncomeTaxOfficeCode }).SingleAsync(ct);
        var owners = await store.Owners(ct);
        var years = await db.LumpSumYears.AsNoTracking().Select(x => new { x.ContactId, x.Year, x.Mode }).ToListAsync(ct);
        var changed = await new JpkVatFileService(db, files, clock, definitions).ChangedSinceSent(TablePeriods.Of(from.AddMonths(-2)), last, ct);
        var declarations = await db.Declarations.AsNoTracking().Where(x => x.Period >= first && x.Period <= last && !x.IsOnDemand)
            .Select(x => new { x.Id, x.FormCode, Period = x.Period!.Value, x.Status, x.TaxDue, x.TaxId }).ToListAsync(ct);
        // Wysłany plik ma pierwszeństwo przed nowszym, ale tylko wytworzonym.
        var newest = declarations.GroupBy(x => (x.FormCode, x.Period, Taxpayer: TaxReturnForms.IsKnown(x.FormCode) ? x.TaxId : null)).Select(g =>
        {
            var sent = g.Where(x => JpkVatFileService.Submitted.Contains(x.Status)).OrderByDescending(x => x.Id).ToArray();
            var row = sent.FirstOrDefault() ?? g.Where(x => x.Status == DeclarationStatus.Created).OrderByDescending(x => x.Id).FirstOrDefault();
            // Korekta samej ewidencji nie ma kwoty; obowiązuje kwota wcześniejszego pliku z deklaracją.
            return row is null ? null : new TaxCalendarFile(g.Key.FormCode, g.Key.Period, sent.Length > 0,
                row.TaxDue ?? (g.Key.Taxpayer is null ? sent.FirstOrDefault(x => x.TaxDue is not null)?.TaxDue : null), changed.Contains(g.Key.Period), g.Key.Taxpayer);
        }).OfType<TaxCalendarFile>().ToArray();
        var eu = await db.VatRegisterEntries.AsNoTracking().Where(x => x.Period >= first && x.Period <= last && x.Register == VatRegisterKind.Sale && x.ExportToJpk
                && (db.VatRegisterAmounts.Any(a => a.EntryId == x.Id && EuFields.Contains(a.Field)) || db.VatRegisterMarkers.Any(m => m.EntryId == x.Id && EuMarkers.Contains(m.Code))))
            .Select(x => x.Period).Distinct().ToArrayAsync(ct);
        var contributions = await db.SocialContributions.AsNoTracking().Where(x => x.Period >= first && x.Period <= last)
            .Select(x => new TaxCalendarContribution(x.Period, x.ContactId, x.Amount)).ToArrayAsync(ct);
        var inventories = await db.KpirInventories.AsNoTracking().Select(x => x.Date).ToArrayAsync(ct);
        var marks = await db.DeadlineMarks.AsNoTracking().Where(x => x.Period >= first && x.Period <= last).Select(x => new TaxCalendarMark(x.Kind, x.Period, x.ContactId, x.ActorName)).ToArrayAsync(ct);
        // ADR-101: rachunek i odbiorca przelewu podatkowego.
        var company = await db.Contractors.AsNoTracking().Where(x => x.Id == 0).Select(x => new { x.TaxId, x.LegalFormId }).SingleOrDefaultAsync(ct);
        string?[] codes = [profile.VatTaxOfficeCode, profile.IncomeTaxOfficeCode, .. owners.Select(x => x.TaxOfficeCode)];
        var offices = await system.TaxOffices.AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, x => x.Name, ct);
        string? Office(string? code) => code is null ? null : offices.GetValueOrDefault(code);
        TaxPayer Payer(string? taxId, string? office) => TaxPayments.Owner(taxId, company?.TaxId, company?.LegalFormId == LegalForm.NaturalPersonId, owners.Length,
            Office(office ?? profile.IncomeTaxOfficeCode), accounts);
        var source = new TaxCalendarSource(today, settings, profile.JpkVatForm?.ToString(),
            [.. owners.Select(x => new TaxCalendarOwner(x.ContactId, x.Name, x.Terms, years.Where(y => y.ContactId == x.ContactId).ToDictionary(y => (int)y.Year, y => y.Mode),
                Payer(x.TaxId, x.TaxOfficeCode)))],
            await Advances(settings, owners, from, to, today, ct), newest, eu, contributions, inventories, marks,
            TaxPayments.Company(company?.TaxId, Office(profile.VatTaxOfficeCode), accounts), Payer(null, null));
        var (deadlines, remarks) = TaxCalendar.Build(source, book, from, to);
        return new(from, to, await TaxNotificationService.Attach(db, deadlines, clock.GetUtcNow(), ct), remarks, await db.SmsSettings.AsNoTracking().AnyAsync(x => x.IsEnabled, ct));
    }

    // Kwoty liczą te same usługi co ekrany zaliczek i ryczałtu; termin wpłaty przypada najpóźniej dwa miesiące po okresie.
    private async Task<TaxCalendarAdvance[]> Advances(TaxCalendarSetting[] settings, IncomeTaxOwner[] owners, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
    {
        List<TaxCalendarAdvance> result = [];
        for (var year = from.AddMonths(-2).Year; year <= Math.Min(to.Year, today.Year); year++)
        {
            var forms = Enumerable.Range(1, 12).Select(x => TaxYearSettingRules.EffectiveFor(settings, s => s.FromPeriod, year * 100 + x)?.Form).OfType<string>().Distinct().ToArray();
            foreach (var owner in owners)
            {
                if (forms.Any(IncomeTaxForms.KeepsKpir))
                    result.AddRange((await new IncomeTaxService(db, clock, book).Year(year, owner.ContactId, null, ct)).Periods.Select(x => x.Values)
                        .Select(x => new TaxCalendarAdvance(owner.ContactId, x.Period, false, x.ToPay, x.Paid, x.MaySkipPayment, x.Blocking.FirstOrDefault())));
                if (forms.Contains(IncomeTaxForms.LumpSum))
                    result.AddRange((await new LumpSumService(db, clock, book).Year(year, owner.ContactId, ct)).Periods.Select(x => x.Values)
                        .Select(x => new TaxCalendarAdvance(owner.ContactId, x.Period, true, x.ToPay, x.Paid, false, x.Blocking.FirstOrDefault())));
            }
        }
        return [.. result];
    }

    public async Task Mark(TaxDeadlineMarkRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || !TaxDeadlineKinds.All.Contains(request.Kind) || !TablePeriods.ValidMonth(request.Period))
            throw Error(400, "validation_failed", "Podaj rodzaj terminu i okres.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "TaxCalendar", ct);
        var row = await db.DeadlineMarks.SingleOrDefaultAsync(x => x.Kind == request.Kind && x.Period == request.Period && x.ContactId == request.ContactId, ct);
        if (request.Done == row is not null) return;
        if (request.Done)
        {
            if (request.ContactId is { } id && !await db.ContractorContacts.AnyAsync(x => x.Id == id && x.ContractorId == 0, ct))
                throw Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");
            row = new DeadlineMark { Kind = request.Kind!, Period = request.Period, ContactId = request.ContactId, ActorId = actor.Id, ActorIssuerId = actor.Issuer, ActorName = actor.Name, MarkedAtUtc = clock.GetUtcNow() };
            db.DeadlineMarks.Add(row);
            await db.SaveChangesAsync(ct);
        }
        else db.DeadlineMarks.Remove(row!);
        var state = JsonSerializer.Serialize(new { row!.Kind, row.Period, row.ContactId, row.ActorName, row.MarkedAtUtc });
        new TaxItemStore(db, clock).Audit(MarkKind, row.Id, actor, request.Done ? null : state, request.Done ? state : null);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
