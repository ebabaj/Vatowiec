using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-105 §10: ustawienia SMS-ów jednej firmy — włącznik, nadawca, szablony, nazwy i zapis należności oraz własne zmienne. Jedyne miejsce ich odczytu i zapisu.
public sealed class SmsSettingsStore(CompanyDbContext db)
{
    public sealed record State(bool IsEnabled, string? SenderName, string? RowVersion, string DateFormat, SmsItem[] Items, SmsTemplate[] Templates, int DaysBefore, TimeOnly SendTime)
    {
        // Szablon do użycia: wskazany, a bez wskazania domyślny firmy albo programu. null — wskazanego już nie ma.
        public SmsTemplate? Template(int? id) => id is null ? Templates.FirstOrDefault(x => x.IsDefault) ?? Program : id == 0 ? Program : Templates.FirstOrDefault(x => x.Id == id);
        private static SmsTemplate Program => new(0, SmsTemplates.ProgramName, SmsTemplates.Program);
        public SmsTemplate[] Choices => [Program with { IsDefault = !Templates.Any(x => x.IsDefault) }, .. Templates];
    }

    public async Task<State> Read(CancellationToken ct)
    {
        var row = await db.SmsSettings.AsNoTracking().SingleOrDefaultAsync(ct);
        var saved = await db.SmsItems.AsNoTracking().OrderBy(x => x.Position).ThenBy(x => x.Code).ToListAsync(ct);
        static SmsItem Item(SmsItemSetting x) => new(x.Code, x.Name, x.Type, x.Thousands, x.Decimals, x.DecimalSeparator);
        return new(row?.IsEnabled == true, row?.SenderName, row is null ? null : Convert.ToBase64String(row.RowVersion), row?.DateFormat ?? SmsDates.Default,
            [.. SmsItems.BuiltIn.Select(x => saved.FirstOrDefault(s => s.Code == x.Code) is { } own ? Item(own) : x), .. saved.Where(x => !SmsItems.IsBuiltIn(x.Code)).Select(Item)],
            [.. await db.SmsTemplates.AsNoTracking().OrderBy(x => x.Name).Select(x => new SmsTemplate(x.Id, x.Name, x.Content, x.IsDefault)).ToListAsync(ct)], row?.DaysBefore ?? SmsSchedule.DefaultDays, row?.SendTime ?? SmsSchedule.DefaultTime);
    }

    // Zapis całości pod blokadą; null w polu żądania zostawia je bez zmian.
    public async Task Save(SaveSmsCompanyRequest value, string? sender, string company, VatEntryActor actor, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, "SmsSettings", ct);
        var before = await Read(ct);
        if (value.RowVersion != before.RowVersion) throw new VatEntryException(409, "configuration_stale", "Ustawienia SMS zmieniły się. Odśwież stan przed ponownym zapisem.");
        var after = before with
        {
            IsEnabled = value.IsEnabled,
            SenderName = sender,
            DateFormat = value.DateFormat ?? before.DateFormat,
            DaysBefore = value.DaysBefore ?? before.DaysBefore,
            SendTime = value.SendTime is { } time ? new(time.Hour, time.Minute) : before.SendTime,
            Items = value.Items is { } items ? [.. items.Select(x => x with { Name = x.Name?.Trim() ?? "" })] : before.Items,
            Templates = value.Templates is { } templates ? [.. templates.Select(x => x with { Name = x.Name?.Trim() ?? "", Content = (x.Content ?? "").ReplaceLineEndings("\n") })] : before.Templates
        };
        if (await Problem(before, after, company) is { } problem) throw new VatEntryException(400, "sms_settings_invalid", problem);

        var row = await db.SmsSettings.SingleOrDefaultAsync(ct);
        if (row is null) db.SmsSettings.Add(row = new SmsSettings());
        (row.IsEnabled, row.SenderName, row.DateFormat, row.ChangedAtUtc, row.DaysBefore, row.SendTime) = (after.IsEnabled, after.SenderName, after.DateFormat, now, (byte)after.DaysBefore, after.SendTime);
        if (value.Items is not null)
        {
            var saved = await db.SmsItems.ToDictionaryAsync(x => x.Code, ct);
            db.SmsItems.RemoveRange(saved.Values.Where(x => after.Items.All(i => i.Code != x.Code)));
            foreach (var (item, position) in after.Items.Select((x, i) => (x, i)))
            {
                if (!saved.TryGetValue(item.Code, out var target)) db.SmsItems.Add(target = new SmsItemSetting { Code = item.Code });
                (target.Position, target.Name, target.Type, target.Thousands, target.Decimals, target.DecimalSeparator) = (position, item.Name, item.Type, item.Thousands, (byte)item.Decimals, item.DecimalSeparator);
            }
        }
        if (value.Templates is not null)
        {
            var saved = await db.SmsTemplates.ToDictionaryAsync(x => x.Id, ct);
            db.SmsTemplates.RemoveRange(saved.Values.Where(x => after.Templates.All(t => t.Id != x.Id)));
            // Nazwa i wybór domyślnego są niepowtarzalne, więc najpierw zwalniamy je u dotychczasowych (zamiana nazw dwóch szablonów w jednym zapisie).
            foreach (var x in saved.Values) if (after.Templates.FirstOrDefault(t => t.Id == x.Id) is { } wanted && (wanted.Name != x.Name || wanted.IsDefault != x.IsDefault)) (x.Name, x.IsDefault) = (Guid.NewGuid().ToString("N"), false);
            await db.SaveChangesAsync(ct);
            foreach (var x in after.Templates)
            {
                if (!saved.TryGetValue(x.Id, out var target)) db.SmsTemplates.Add(target = new SmsTemplateSetting());
                (target.Name, target.Content, target.IsDefault) = (x.Name, x.Content, x.IsDefault);
            }
        }
        await db.SaveChangesAsync(ct);
        if (Snapshot(before) is var old && Snapshot(after) is var current && old != current) db.CompanyProfileChanges.Add(new CompanyProfileChange(actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, old, current));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static async Task<string?> Problem(State before, State after, string company)
    {
        if (!SmsDates.All.Contains(after.DateFormat)) return "Nieznany zapis daty.";
        if (after.DaysBefore is < 0 or > SmsSchedule.MaxDays) return $"Liczba dni roboczych przed terminem: od 0 do {SmsSchedule.MaxDays}.";
        if (after.Items.Select(SmsItems.Problem).FirstOrDefault(x => x is not null) is { } item) return item;
        if (after.Items.DistinctBy(x => x.Code).Count() != after.Items.Length || after.Items.DistinctBy(x => x.Name.ToUpperInvariant()).Count() != after.Items.Length) return "Nazwy należności i zmiennych nie mogą się powtarzać.";
        if (after.Items.Count(x => !SmsItems.IsBuiltIn(x.Code)) > SmsItems.MaxOwn) return $"Można mieć najwyżej {SmsItems.MaxOwn} własnych zmiennych.";
        if (after.Templates.Length > SmsTemplates.MaxCount) return $"Można mieć najwyżej {SmsTemplates.MaxCount} szablonów.";
        if (after.Templates.Count(x => x.IsDefault) > 1) return "Domyślny może być tylko jeden szablon.";
        if (after.Templates.Any(x => x.Name.Length is 0 or > SmsTemplates.MaxName)) return $"Nazwa szablonu ma od 1 do {SmsTemplates.MaxName} znaków.";
        if (after.Templates.Select(x => x.Name).Append(SmsTemplates.ProgramName).GroupBy(x => x.ToUpperInvariant()).FirstOrDefault(x => x.Count() > 1) is { } same) return $"Nazwa szablonu „{same.First()}” się powtarza.";
        if (after.Templates.Where(x => x.Id != 0) is var known && known.Any(x => before.Templates.All(b => b.Id != x.Id)) || known.DistinctBy(x => x.Id).Count() != known.Count()) return "Nie ma już tego szablonu. Odśwież ustawienia.";
        foreach (var x in after.Templates)
            if ((await SmsTemplateEngine.Test(x.Content, company, after.Items, after.DateFormat)).Problem is { } problem) return $"Szablon „{x.Name}”: {problem}";
        return null;
    }

    private static string Snapshot(State x) => JsonSerializer.Serialize(new
    {
        SmsEnabled = x.IsEnabled,
        SmsSender = x.SenderName,
        SmsDateFormat = x.DateFormat,
        SmsDaysBefore = x.DaysBefore,
        SmsSendTime = x.SendTime,
        SmsItems = x.Items,
        SmsTemplates = x.Templates.Select(t => new { t.Name, t.Content, t.IsDefault }).OrderBy(t => t.Name, StringComparer.Ordinal)
    });
}
